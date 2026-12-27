// <copyright file="SetupWizardService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Default <see cref="ISetupWizardService"/> backed by unified host settings, plug-in stores,
/// mail settings, and <see cref="HnmoPlayerStateRowStoreRegistry"/> (<c>host.setupChecklist</c>),
/// with optional adapter seams for <c>u4-brand-host</c>, Hub account link (Item 3), and Classic 0.97d.
/// </summary>
public sealed class SetupWizardService : ISetupWizardService
{
    internal const string ChecklistFeature = "host.setupChecklist";
    internal const string ChecklistScope = "default";
    internal const string SharedChecklistFileName = "host-setup-checklist.json";

    private readonly IServiceProvider _services;
    private readonly ILogger<SetupWizardService> _logger;
    private readonly IHnmoPlayerStateRowBackend? _checklistBackendOverride;
    private readonly string? _sharedChecklistPathOverride;

    /// <summary>Initializes a new instance of the <see cref="SetupWizardService"/> class.</summary>
    /// <param name="services">The application service provider.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="checklistBackendOverride">Optional isolated row backend for unit tests.</param>
    /// <param name="sharedChecklistPath">Optional path of the checklist shared by the seasons, for unit tests.</param>
    public SetupWizardService(
        IServiceProvider services,
        ILogger<SetupWizardService>? logger = null,
        IHnmoPlayerStateRowBackend? checklistBackendOverride = null,
        string? sharedChecklistPath = null)
    {
        this._services = services ?? throw new ArgumentNullException(nameof(services));
        this._logger = logger ?? NullLogger<SetupWizardService>.Instance;
        this._checklistBackendOverride = checklistBackendOverride;
        this._sharedChecklistPathOverride = sharedChecklistPath;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The setup is the computer's, not a season's: every season's panel shows the same checklist. Each season has a
    /// database of its own, so the shared one is a file beside the host settings. A season's own checklist from before
    /// that file is taken over once. The mark for that is saved together with what was taken over: when two seasons write
    /// at the same moment, the one whose write is lost has no mark either and is taken over again at its next load.
    /// </remarks>
    public SetupWizardChecklistState LoadChecklist()
    {
        var own = this.LoadOwnChecklist();
        if (this.ResolveSharedChecklistPath() is not { } path)
        {
            return own ?? new SetupWizardChecklistState();
        }

        var shared = this.ReadSharedChecklist(path, out var usable);
        if (!usable)
        {
            // The other seasons' progress is in that file: it is not replaced by this season's older copy.
            return own ?? new SetupWizardChecklistState();
        }

        var season = HnmoSeasonInstance.Current;
        if (own is not { HasProgress: true } || shared?.TakenOverSeasons.Contains(season) is true)
        {
            return shared ?? own ?? new SetupWizardChecklistState();
        }

        var state = shared is null ? own : TakeOver(shared, own);
        this.SaveChecklist(state);
        return state;
    }

    private static SetupWizardChecklistState TakeOver(SetupWizardChecklistState shared, SetupWizardChecklistState own)
    {
        shared.GameName |= own.GameName;
        shared.WebAddress |= own.WebAddress;
        shared.Seasons |= own.Seasons;
        shared.Payments |= own.Payments;
        shared.Email |= own.Email;
        shared.Safety |= own.Safety;
        shared.WizardCompleted |= own.WizardCompleted;
        shared.WizardDismissed = !shared.WizardCompleted && (shared.WizardDismissed || own.WizardDismissed);
        shared.PendingFirstRunAutoOpen &= !shared.WizardCompleted;
        shared.ClassicSelected |= own.ClassicSelected;
        shared.PlayerGoogleConfigured |= own.PlayerGoogleConfigured;
        shared.PlayerGoogleSkipped &= own.PlayerGoogleSkipped;
        shared.CompletedAtUtc ??= own.CompletedAtUtc;
        shared.DismissedAtUtc ??= own.DismissedAtUtc;
        shared.CurrentStep = Math.Max(shared.CurrentStep, own.CurrentStep);
        shared.DismissedHints.UnionWith(own.DismissedHints);
        return shared;
    }

    private string? ResolveSharedChecklistPath()
    {
        if (this._sharedChecklistPathOverride is not null || this._checklistBackendOverride is not null)
        {
            return this._sharedChecklistPathOverride;
        }

        var settingsPath = this._services.GetService<IHostSettingsService>()?.SettingsFilePath;
        return string.IsNullOrWhiteSpace(settingsPath) || Path.GetDirectoryName(Path.GetFullPath(settingsPath)) is not { } folder || !Directory.Exists(folder)
            ? null
            : Path.Combine(folder, SharedChecklistFileName);
    }

    /// <summary>Reads the shared checklist.</summary>
    /// <param name="path">The file.</param>
    /// <param name="usable">False when there is a file, but it is damaged or stays held by another program.</param>
    /// <returns>The checklist, or null when there is none or it isn't usable.</returns>
    private SetupWizardChecklistState? ReadSharedChecklist(string path, out bool usable)
    {
        usable = true;
        try
        {
            var state = RetryWhileHeld(() => File.Exists(path) ? JsonSerializer.Deserialize<SetupWizardChecklistState>(File.ReadAllText(path)) ?? throw new JsonException("The file is empty.") : null);
            if (state is not null)
            {
                state.CurrentStep = Math.Clamp(state.CurrentStep, 1, 5);
                state.TakenOverSeasons ??= [];
            }

            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            this._logger.LogWarning(ex, "Couldn't read the shared finish-setup checklist.");
            usable = false;
            return null;
        }
    }

    private void WriteSharedChecklist(string path, SetupWizardChecklistState state)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            if (this.ReadSharedChecklist(path, out var usable) is null && !usable)
            {
                // A damaged file is kept for a look at it; one that is only held can't be moved, and nothing is written.
                RetryWhileHeld(() =>
                {
                    File.Move(path, path + ".damaged", overwrite: true);
                    return true;
                });
            }

            File.WriteAllText(temporary, JsonSerializer.Serialize(state));
            RetryWhileHeld(() =>
            {
                File.Move(temporary, path, overwrite: true);
                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "Couldn't save the shared finish-setup checklist.");
            try
            {
                File.Delete(temporary);
            }
            catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
            {
                // It is only a leftover.
            }
        }
    }

    /// <summary>Another season's panel or a virus scanner can hold the file for a moment.</summary>
    private static T RetryWhileHeld<T>(Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (attempt < 6 && ex is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(50);
            }
        }
    }

    private SetupWizardChecklistState? LoadOwnChecklist()
    {
        try
        {
            var backend = this.ResolveChecklistBackend();
            var row = backend.LoadAll(ChecklistFeature)
                .FirstOrDefault(r => string.Equals(r.ScopeId, ChecklistScope, StringComparison.Ordinal));
            if (row is not null)
            {
                var parsed = JsonSerializer.Deserialize<SetupWizardChecklistState>(row.PayloadJson);
                if (parsed is not null)
                {
                    parsed.CurrentStep = Math.Clamp(parsed.CurrentStep, 1, 5);
                    return parsed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Couldn't load the finish-setup wizard checklist state.");
        }

        return null;
    }

    /// <inheritdoc />
    public void SaveChecklist(SetupWizardChecklistState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.CurrentStep = Math.Clamp(state.CurrentStep, 1, 5);
        if (this.ResolveSharedChecklistPath() is { } path)
        {
            state.TakenOverSeasons.Add(HnmoSeasonInstance.Current);
            this.WriteSharedChecklist(path, state);
        }

        try
        {
            var backend = this.ResolveChecklistBackend();
            var row = new HnmoFeatureRow(
                ChecklistFeature,
                ChecklistScope,
                JsonSerializer.Serialize(state),
                DateTime.UtcNow,
                null);
            backend.UpsertBatch([row], []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Couldn't save the finish-setup wizard checklist state.");
        }
    }

    /// <inheritdoc />
    public async Task<SetupWizardSnapshot> LoadAsync(bool isHostComputer, CancellationToken cancellationToken = default)
    {
        var checklist = this.LoadChecklist();
        var hubLink = await this.RefreshHubLinkStatusAsync(cancellationToken).ConfigureAwait(false);
        var seasons = await this.LoadSeasonsAsync(checklist, hubLink, isHostComputer, cancellationToken).ConfigureAwait(false);
        var brand = await this.LoadBrandAsync(cancellationToken).ConfigureAwait(false);
        var networkAndMail = this.LoadNetworkAndMail(isHostComputer);
        var playerGoogle = await this.LoadPlayerGoogleAsync(cancellationToken).ConfigureAwait(false);
        var safety = await this.LoadSafetyAsync(cancellationToken).ConfigureAwait(false);
        ApplyConfiguredChecklistHints(checklist, brand, networkAndMail);

        return new SetupWizardSnapshot
        {
            Checklist = checklist,
            HubLink = hubLink,
            Seasons = seasons,
            Brand = brand,
            NetworkAndMail = networkAndMail,
            PlayerGoogle = playerGoogle,
            Safety = safety,
            IsHostComputer = isHostComputer,
        };
    }

    /// <summary>Loads the checklist enriched (read-only) with already-configured brand, public address, and SMTP state.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The effective checklist state.</returns>
    internal async Task<SetupWizardChecklistState> LoadEffectiveChecklistAsync(CancellationToken cancellationToken = default)
    {
        var checklist = this.LoadChecklist();
        var brand = await this.LoadBrandAsync(cancellationToken).ConfigureAwait(false);
        var networkAndMail = this.LoadNetworkAndMail(isHostComputer: true);
        ApplyConfiguredChecklistHints(checklist, brand, networkAndMail);
        return checklist;
    }

    /// <summary>
    /// Credits already-configured brand name, non-local public address, and enabled SMTP settings
    /// toward the effective 0–5 checklist count without overwriting saved flags, overriding items
    /// explicitly unchecked by an administrator, or falsely marking seasons, Hub linking, or safety review complete.
    /// </summary>
    /// <param name="checklist">The checklist instance to update in memory.</param>
    /// <param name="brand">Loaded brand draft.</param>
    /// <param name="networkAndMail">Loaded network and email draft.</param>
    internal static void ApplyConfiguredChecklistHints(
        SetupWizardChecklistState checklist,
        SetupWizardBrandDraft brand,
        SetupWizardNetworkAndMailDraft networkAndMail)
    {
        var brandName = (brand.Name ?? string.Empty).Trim();
        if (!checklist.DismissedHints.Contains("gameName")
            && brandName.Length > 0
            && !brandName.Equals(HostBrandSettings.DefaultName, StringComparison.OrdinalIgnoreCase))
        {
            checklist.GameName = true;
        }

        var publicAddress = (networkAndMail.PublicAddress ?? string.Empty).Trim();
        if (!checklist.DismissedHints.Contains("webAddress")
            && publicAddress.Length > 0
            && !IsLocalOrUnspecifiedAddress(publicAddress))
        {
            checklist.WebAddress = true;
        }

        if (!checklist.DismissedHints.Contains("email")
            && networkAndMail.SmtpEnabled
            && !string.IsNullOrWhiteSpace(networkAndMail.SmtpHost)
            && !string.IsNullOrWhiteSpace(networkAndMail.SmtpFrom))
        {
            checklist.Email = true;
        }
    }

    /// <summary>Updates the explicit hint dismissal set when an administrator toggles a hintable checklist item.</summary>
    /// <param name="state">The checklist state to mutate.</param>
    /// <param name="key">The checklist key.</param>
    /// <param name="value">The new checked value.</param>
    internal static void UpdateDismissedHint(SetupWizardChecklistState state, string key, bool value)
    {
        if (value)
        {
            state.DismissedHints.Remove(key);
        }
        else
        {
            state.DismissedHints.Add(key);
        }
    }

    private static bool IsLocalOrUnspecifiedAddress(string address)
    {
        var trimmed = address.Trim();
        if (trimmed.Length == 0 || trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var unbracketed = trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2
            ? trimmed[1..^1]
            : trimmed;

        if (IPAddress.TryParse(unbracketed, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            return IPAddress.IsLoopback(ip)
                || ip.Equals(IPAddress.Any)
                || ip.Equals(IPAddress.IPv6Any);
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveStep1BrandAsync(
        SetupWizardBrandDraft draft,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var featureGate = this._services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        if (!featureGate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return [HostBrandResolver.DescribeWhiteLabelLock(featureGate, isVi).Message];
        }

        IReadOnlyList<string> validationErrors;
        if (this._services.GetService<ISetupWizardBrandAdapter>() is { } adapter)
        {
            validationErrors = await adapter.SaveAsync(draft, isVi, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            validationErrors = await this.SaveDefaultBrandAsync(draft, isVi, cancellationToken).ConfigureAwait(false);
        }

        if (validationErrors.Count == 0)
        {
            var state = this.LoadChecklist();
            state.GameName = true;
            state.DismissedHints.Remove("gameName");
            state.CurrentStep = Math.Max(state.CurrentStep, 2);
            this.SaveChecklist(state);
        }

        return validationErrors;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveStep2NetworkAndMailAsync(
        SetupWizardNetworkAndMailDraft draft,
        bool isHostComputer,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var validationErrors = new List<string>();

        var publicAddress = (draft.PublicAddress ?? string.Empty).Trim();
        var gameAddress = (draft.GameAddress ?? string.Empty).Trim();
        if (isHostComputer)
        {
            if (string.IsNullOrWhiteSpace(publicAddress) || publicAddress.Any(char.IsWhiteSpace) || publicAddress.Any(char.IsControl))
            {
                validationErrors.Add(L(
                    isVi,
                    "Enter a valid public domain or IP address (for example play.example.com or localhost).",
                    "Hãy nhập tên miền hoặc địa chỉ IP công khai hợp lệ (ví dụ play.example.com hoặc localhost)."));
            }

            if (draft.WebPort is < 1 or > 65535)
            {
                validationErrors.Add(L(
                    isVi,
                    "Web port must be between 1 and 65535.",
                    "Cổng web phải từ 1 đến 65535."));
            }

            if (!HostSettingsValidator.IsValidGameAddress(gameAddress))
            {
                validationErrors.Add(L(
                    isVi,
                    "Game address must be empty, \"public\", a DNS name, or an IPv4 address.",
                    "Địa chỉ game phải để trống, \"public\", một tên miền hoặc địa chỉ IPv4."));
            }
        }

        if (draft.SmtpEnabled)
        {
            SetupWizardSmtpProviders.ApplyPreset(draft);
        }

        var smtpHost = (draft.SmtpHost ?? string.Empty).Trim();
        var smtpFrom = (draft.SmtpFrom ?? string.Empty).Trim();
        var smtpUser = (draft.SmtpUserName ?? string.Empty).Trim();
        if (draft.SmtpEnabled && draft.SmtpProvider is SetupWizardSmtpProviders.Gmail or SetupWizardSmtpProviders.Outlook)
        {
            smtpUser = smtpFrom;
            draft.SmtpUserName = smtpUser;
        }

        if (draft.SmtpPort is < 1 or > 65535)
        {
            validationErrors.Add(L(
                isVi,
                "SMTP port must be between 1 and 65535.",
                "Cổng SMTP phải từ 1 đến 65535."));
        }

        if (draft.SmtpEnabled)
        {
            if (string.IsNullOrWhiteSpace(smtpHost) || smtpHost.Length > 253 || Uri.CheckHostName(smtpHost) == UriHostNameType.Unknown)
            {
                validationErrors.Add(L(
                    isVi,
                    "Enter a valid SMTP server host name before enabling outbound email.",
                    "Hãy nhập tên máy chủ SMTP hợp lệ trước khi bật gửi email."));
            }

            if (string.IsNullOrWhiteSpace(smtpFrom) || !WebsiteMailSettingsStore.IsAddress(smtpFrom))
            {
                validationErrors.Add(L(
                    isVi,
                    "Enter a valid sender email address before enabling outbound email.",
                    "Hãy nhập địa chỉ email người gửi hợp lệ trước khi bật gửi email."));
            }
        }

        if (validationErrors.Count > 0)
        {
            return validationErrors;
        }

        if (isHostComputer && this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            var settings = settingsService.Load();
            var initialPorts = new HashSet<int>
            {
                settings.WebPort,
                settings.AdminPort,
                settings.ConnectServerPort,
                settings.DatabasePort,
            };

            settings.PublicAddress = publicAddress;
            settings.WebPort = draft.WebPort;
            settings.GameAddress = gameAddress;

            var hostErrors = settingsService.Validate(settings, initialPorts);
            if (hostErrors.Count > 0)
            {
                return hostErrors;
            }

            await settingsService.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
        }

        if (this._services.GetService<WebsiteMailSettingsStore>() is { } mailStore)
        {
            var existingMail = mailStore.Read();
            if (draft.SmtpEnabled
                || existingMail.Enabled
                || !string.IsNullOrWhiteSpace(draft.SmtpPassword)
                || !string.IsNullOrWhiteSpace(smtpFrom))
            {
                try
                {
                    var nextMail = new WebsiteMailSettings
                    {
                        Enabled = draft.SmtpEnabled,
                        Host = smtpHost,
                        Port = draft.SmtpPort,
                        From = smtpFrom,
                        UserName = smtpUser,
                    };
                    mailStore.Save(nextMail, draft.SmtpPassword);
                    draft.SmtpPassword = string.Empty;
                    draft.SmtpHasSavedPassword = mailStore.Read().HasPassword;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or CryptographicException)
                {
                    draft.SmtpPassword = string.Empty;
                    this._logger.LogWarning(ex, "Couldn't save outbound SMTP settings from wizard.");
                    validationErrors.Add(L(
                        isVi,
                        "Could not save SMTP settings. Check host, port, sender email, and disk permissions.",
                        "Không thể lưu cài đặt SMTP. Hãy kiểm tra máy chủ, cổng, email gửi và quyền ghi tệp."));
                    return validationErrors;
                }
            }
            else
            {
                draft.SmtpPassword = string.Empty;
            }
        }
        else
        {
            draft.SmtpPassword = string.Empty;
        }

        var checklist = this.LoadChecklist();
        if (isHostComputer && !string.IsNullOrWhiteSpace(publicAddress))
        {
            checklist.WebAddress = true;
            checklist.DismissedHints.Remove("webAddress");
        }

        if (draft.SmtpEnabled)
        {
            checklist.Email = true;
            checklist.DismissedHints.Remove("email");
        }

        checklist.CurrentStep = Math.Max(checklist.CurrentStep, 3);
        this.SaveChecklist(checklist);
        return [];
    }

    /// <inheritdoc />
    public async Task<SetupWizardAddressCheckResult> CheckAddressReachabilityAsync(
        SetupWizardNetworkAndMailDraft network,
        SetupWizardSeasonsDraft seasons,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(seasons);

        var target = (network.PublicAddress ?? string.Empty).Trim();
        var webPort = network.WebPort is >= 1 and <= 65535 ? network.WebPort : 8080;
        var baseConnectPort = 44406;
        if (this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            try
            {
                var host = settingsService.Load();
                if (host.ConnectServerPort is >= 1 and <= 65535)
                {
                    baseConnectPort = host.ConnectServerPort;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Fall back to default ConnectServer port.
            }
        }

        var seasonPorts = new List<(string SeasonKey, string Label, int Port)>();
        if (seasons.SeasonSixEnabled)
        {
            seasonPorts.Add((HnmoSeasonInstance.SeasonSix, "Season 6.3", baseConnectPort));
        }

        if (seasons.SeasonNineEnabled)
        {
            seasonPorts.Add((HnmoSeasonInstance.SeasonNine, "Season 9", baseConnectPort + HnmoSeasonInstance.SeasonNinePortOffset));
        }

        if (seasons.ArenaEnabled)
        {
            seasonPorts.Add((HnmoSeasonInstance.Arena, "Arena", baseConnectPort + HnmoSeasonInstance.ArenaPortOffset));
        }

        if (seasons.ClassicEnabled)
        {
            seasonPorts.Add((HnmoSeasonInstance.Classic, "Classic 0.97d", baseConnectPort + HnmoSeasonInstance.ClassicPortOffset));
        }

        if (this._services.GetService<ISetupWizardReachabilityProber>() is { } prober)
        {
            return await prober.CheckAsync(target, webPort, seasonPorts, isVi, cancellationToken).ConfigureAwait(false);
        }

        if (this._services.GetService<IDomainTunnelService>() is { } domainTunnel)
        {
            var savedSettings = this._services.GetService<IHostSettingsService>()?.Load();
            var internet = await domainTunnel.CheckInternetAsync(
                savedSettings?.PublicDomainUrl,
                target,
                network.GameAddress,
                cancellationToken).ConfigureAwait(false);
            if (internet.HubReachable && internet.Checks.Count > 0)
            {
                var webCheck = internet.Checks.FirstOrDefault(c => c.Key is "httpsRoot" or "web");
                var webOk = webCheck is null
                    ? internet.AllPassed
                    : string.Equals(webCheck.Status, "pass", StringComparison.OrdinalIgnoreCase);
                var mappedPorts = seasonPorts
                    .Select(sp =>
                    {
                        var match = internet.Checks.FirstOrDefault(c => c.Port == sp.Port);
                        var open = match is not null
                            ? string.Equals(match.Status, "pass", StringComparison.OrdinalIgnoreCase)
                            : internet.AllPassed;
                        var msgEn = match?.DetailEn ?? (open ? $"Port {sp.Port} is open from Internet." : $"Port {sp.Port} is unreachable from Internet.");
                        var msgVi = match?.DetailVi ?? (open ? $"Cổng {sp.Port} mở từ Internet." : $"Cổng {sp.Port} chưa kết nối được từ Internet.");
                        return new SetupWizardPortCheckResult(sp.SeasonKey, sp.Label, sp.Port, open, msgEn, msgVi);
                    })
                    .ToList();
                var displayTarget = !string.IsNullOrWhiteSpace(target)
                    ? target
                    : (!string.IsNullOrWhiteSpace(internet.ObservedIp) ? internet.ObservedIp : "public");
                return new SetupWizardAddressCheckResult(
                    displayTarget,
                    webOk,
                    webPort,
                    Blocked: false,
                    internet.SummaryEn,
                    internet.SummaryVi,
                    mappedPorts);
            }
        }

        if (string.Equals(target, "public", StringComparison.OrdinalIgnoreCase)
            || string.Equals(network.GameAddress?.Trim(), "public", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(target))
        {
            target = "localhost";
        }

        return await ProbeReachabilitySafelyAsync(target, webPort, seasonPorts, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SetupWizardSmtpTestResult> TestStep2SmtpAsync(
        string recipientEmail,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        var recipient = (recipientEmail ?? string.Empty).Trim();
        if (!WebsiteMailSettingsStore.IsAddress(recipient))
        {
            return new SetupWizardSmtpTestResult(
                false,
                L(false, "Enter a valid recipient email address for the SMTP test.", "Hãy nhập địa chỉ email người nhận hợp lệ để thử gửi SMTP."),
                L(true, "Enter a valid recipient email address for the SMTP test.", "Hãy nhập địa chỉ email người nhận hợp lệ để thử gửi SMTP."));
        }

        var mailStore = this._services.GetService<WebsiteMailSettingsStore>();
        var current = mailStore?.Read();
        if (current is { Enabled: false })
        {
            return new SetupWizardSmtpTestResult(
                false,
                L(false, "Save Step 3 with outbound email (SMTP) enabled before sending a test.", "Hãy lưu Bước 3 với chế độ gửi email (SMTP) đang bật trước khi gửi thử."),
                L(true, "Save Step 3 with outbound email (SMTP) enabled before sending a test.", "Hãy lưu Bước 3 với chế độ gửi email (SMTP) đang bật trước khi gửi thử."));
        }

        var mailSender = this._services.GetService<IWebsiteConfirmationMail>();
        if (mailSender is null)
        {
            return new SetupWizardSmtpTestResult(
                false,
                L(false, "Outbound mail sender is unavailable in this host environment.", "Dịch vụ gửi email hiện không khả dụng trong môi trường máy chủ này."),
                L(true, "Outbound mail sender is unavailable in this host environment.", "Dịch vụ gửi email hiện không khả dụng trong môi trường máy chủ này."));
        }

        try
        {
            await mailSender.SendAsync(recipient, "HNMO-TEST", isVi ? "vi" : "en", cancellationToken).ConfigureAwait(false);
            return new SetupWizardSmtpTestResult(
                true,
                L(false, $"Test email sent to {recipient}.", $"Đã gửi email thử nghiệm tới {recipient}."),
                L(true, $"Test email sent to {recipient}.", $"Đã gửi email thử nghiệm tới {recipient}."));
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or IOException or OperationCanceledException)
        {
            this._logger.LogWarning(ex, "Wizard SMTP test send failed.");
            return new SetupWizardSmtpTestResult(
                false,
                L(false, "Could not deliver the test email. Check your SMTP host, port, TLS, and credentials.", "Không gửi được email thử. Hãy kiểm tra máy chủ SMTP, cổng, TLS và thông tin đăng nhập."),
                L(true, "Could not deliver the test email. Check your SMTP host, port, TLS, and credentials.", "Không gửi được email thử. Hãy kiểm tra máy chủ SMTP, cổng, TLS và thông tin đăng nhập."));
        }
    }

    /// <inheritdoc />
    public async Task<SetupWizardHubLinkStatus> RefreshHubLinkStatusAsync(CancellationToken cancellationToken = default)
    {
        if (this._services.GetService<ISetupWizardHubLinkAdapter>() is { } adapter)
        {
            return await adapter.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }

        var state = DeveloperHub.ReadState();
        var reason = string.IsNullOrWhiteSpace(DeveloperHub.Url) ? "hub-off" : "awaiting-hub-link-adapter";
        _ = state;
        return new SetupWizardHubLinkStatus(
            IsLinked: false,
            MaskedEmail: null,
            AccountId: null,
            AuthMethods: [],
            LinkedAtUtc: null,
            Reason: reason,
            IsServiceWired: false);
    }

    /// <inheritdoc />
    public Task<SetupWizardHubLinkStartResult> StartHubLinkAsync(CancellationToken cancellationToken = default)
    {
        if (this._services.GetService<ISetupWizardHubLinkAdapter>() is { } adapter)
        {
            return adapter.StartLinkAsync(cancellationToken);
        }

        return Task.FromResult(new SetupWizardHubLinkStartResult(
            Started: false,
            SessionId: null,
            StartUrl: null,
            RetryAfterSeconds: 0,
            ErrorEn: L(false, "Hub account linking activates once the host launcher link service is connected.", "Liên kết tài khoản Hub sẽ hoạt động khi dịch vụ liên kết của launcher máy chủ được kết nối."),
            ErrorVi: L(true, "Hub account linking activates once the host launcher link service is connected.", "Liên kết tài khoản Hub sẽ hoạt động khi dịch vụ liên kết của launcher máy chủ được kết nối.")));
    }

    /// <inheritdoc />
    public Task<SetupWizardHubLinkPollResult> PollHubLinkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (this._services.GetService<ISetupWizardHubLinkAdapter>() is { } adapter)
        {
            return adapter.PollLinkAsync(sessionId, cancellationToken);
        }

        return Task.FromResult(new SetupWizardHubLinkPollResult(
            Status: "error",
            RetryAfterSeconds: 0,
            LinkStatus: null,
            ErrorEn: L(false, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh máy chủ này."),
            ErrorVi: L(true, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh máy chủ này.")));
    }

    /// <inheritdoc />
    public Task<SetupWizardHubLinkUnlinkResult> UnlinkHubLinkAsync(CancellationToken cancellationToken = default)
    {
        if (this._services.GetService<ISetupWizardHubLinkAdapter>() is { } adapter)
        {
            return adapter.UnlinkAsync(cancellationToken);
        }

        return Task.FromResult(new SetupWizardHubLinkUnlinkResult(
            Ok: false,
            ErrorEn: L(false, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh máy chủ này."),
            ErrorVi: L(true, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh máy chủ này.")));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveStep3SeasonsAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardHubLinkStatus hubLink,
        bool isHostComputer,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(hubLink);

        if (!isHostComputer)
        {
            return
            [
                L(
                    isVi,
                    "Active seasons can only be changed directly on the host computer.",
                    "Chỉ có thể thay đổi các mùa giải đang chạy trực tiếp trên máy chủ."),
            ];
        }

        if (draft.SeasonNineEnabled && !draft.SeasonNineDataAvailable)
        {
            return
            [
                L(
                    isVi,
                    "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.",
                    "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9."),
            ];
        }

        if (draft.ActiveSeasonCount == 0)
        {
            return
            [
                L(
                    isVi,
                    "Enable at least one playable season (Season 6.3, Season 9, or Classic).",
                    "Hãy bật ít nhất một season (Season 6.3, Season 9 hoặc Classic)."),
            ];
        }

        if (draft.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(
            draft.SeasonSixEnabled,
            draft.SeasonNineEnabled && draft.SeasonNineDataAvailable,
            draft.ClassicEnabled))
        {
            return
            [
                L(
                    isVi,
                    "Arena needs one other season on: Season 6.3, Season 9 or Classic.",
                    "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."),
            ];
        }

        var checklist = this.LoadChecklist();
        IReadOnlyList<string> validationErrors;
        if (this._services.GetService<ISetupWizardSeasonsAdapter>() is { } adapter)
        {
            validationErrors = await adapter.SaveAsync(draft, checklist, isVi, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (!hubLink.IsLinked && !draft.GrandfatheredMultiSeason && draft.ActiveSeasonCount > SeasonAdmissionRules.UnlinkedMaxSeasons)
            {
                return
                [
                    L(
                        isVi,
                        SeasonAdmissionRules.HubLinkRequiredMessageEn,
                        SeasonAdmissionRules.HubLinkRequiredMessageVi),
                ];
            }

            validationErrors = await this.SaveDefaultSeasonsAsync(draft, checklist, isVi, cancellationToken).ConfigureAwait(false);
        }

        if (validationErrors.Count == 0)
        {
            checklist.Seasons = true;
            checklist.ClassicSelected = draft.ClassicEnabled;
            checklist.CurrentStep = Math.Max(checklist.CurrentStep, 1);
            this.SaveChecklist(checklist);
        }

        return validationErrors;
    }

    /// <inheritdoc />
    public SetupWizardPlayerGoogleOAuthEndpoints ComputePlayerGoogleOAuthEndpoints(string? publicAddress, int webPort)
    {
        var rawAddress = string.IsNullOrWhiteSpace(publicAddress) ? "localhost" : publicAddress.Trim();
        if (rawAddress is "0.0.0.0" or "::")
        {
            rawAddress = "localhost";
        }

        var port = webPort is >= 1 and <= 65535 ? webPort : 8080;
        var host = rawAddress.Contains(':', StringComparison.Ordinal) && !rawAddress.StartsWith('[')
            ? $"[{rawAddress}]"
            : rawAddress;

        var isLoopback = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("127.", StringComparison.Ordinal)
            || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);

        var origins = new List<string>();
        void AddOrigin(string value)
        {
            if (!origins.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                origins.Add(value);
            }
        }

        if (isLoopback)
        {
            AddOrigin($"{Uri.UriSchemeHttp}://{host}{(port == 80 ? string.Empty : $":{port}")}");
            if (!host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                AddOrigin($"{Uri.UriSchemeHttp}://localhost{(port == 80 ? string.Empty : $":{port}")}");
            }
        }
        else
        {
            AddOrigin($"{Uri.UriSchemeHttps}://{host}");
            if (port != 443)
            {
                AddOrigin($"{Uri.UriSchemeHttp}://{host}{(port == 80 ? string.Empty : $":{port}")}");
            }
        }

        var redirects = new List<string>();
        foreach (var origin in origins)
        {
            redirects.Add($"{origin}/account.html");
            redirects.Add($"{origin}/portal/google");
            redirects.Add($"{origin}/portal/google-ticket");
        }

        return new SetupWizardPlayerGoogleOAuthEndpoints(origins[0], origins, redirects);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SaveStep3PlayerGoogleAsync(
        SetupWizardPlayerGoogleDraft draft,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var clientId = (draft.ClientId ?? string.Empty).Trim();
        var validationErrors = new List<string>();
        if (draft.Enabled)
        {
            if (ValidatePlayerGoogleClientId(clientId, isVi) is { } clientError)
            {
                validationErrors.Add(clientError);
                return validationErrors;
            }
        }
        else
        {
            // Explicit Skip / disabled mode stores an empty GoogleClientId so the website hides
            // Google sign-in and never falls back to HNMO Hub's OAuth client.
            clientId = string.Empty;
        }

        draft.ClientId = clientId;
        if (this._services.GetService<IPersistenceContextProvider>() is { } persistence)
        {
            try
            {
                var (exists, existingActive, saved) = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(
                    persistence,
                    typeof(WebsitePlugIn),
                    cancellationToken).ConfigureAwait(false);
                var next = saved ?? new WebsiteConfiguration();
                var unchanged = exists && string.Equals(next.GoogleClientId ?? string.Empty, clientId, StringComparison.Ordinal);
                next.GoogleClientId = clientId;

                // A save loads the whole game configuration twice: seconds, for nothing when the setting is the same.
                var savedOk = unchanged || await this.SavePlugInAsync(
                    persistence,
                    typeof(WebsitePlugIn),
                    next,
                    isActive: exists ? existingActive : true,
                    rowExists: exists,
                    setActiveIfChanged: false,
                    cancellationToken).ConfigureAwait(false);
                if (!savedOk)
                {
                    validationErrors.Add(L(
                        isVi,
                        "Could not save player Google sign-up settings right now.",
                        "Không thể lưu cài đặt đăng ký Google của người chơi lúc này."));
                    return validationErrors;
                }
            }
            catch (AdminOperationException ex)
            {
                validationErrors.Add(ex.Message);
                return validationErrors;
            }
        }

        var checklist = this.LoadChecklist();
        checklist.PlayerGoogleSkipped = !draft.Enabled;
        checklist.PlayerGoogleConfigured = draft.Enabled && !string.IsNullOrEmpty(clientId);
        checklist.CurrentStep = Math.Max(checklist.CurrentStep, 4);
        this.SaveChecklist(checklist);
        return validationErrors;
    }

    /// <inheritdoc />
    public async Task<SetupWizardPlayerGoogleTestResult> TestStep3PlayerGoogleAsync(
        SetupWizardPlayerGoogleDraft draft,
        SetupWizardNetworkAndMailDraft network,
        bool isVi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(network);

        if (this._services.GetService<ISetupWizardPlayerGoogleTester>() is { } customTester)
        {
            return await customTester.TestAsync(draft, network, isVi, cancellationToken).ConfigureAwait(false);
        }

        var clientId = (draft.ClientId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return new SetupWizardPlayerGoogleTestResult(
                false,
                L(false, "Enter your own Google Cloud OAuth Client ID first. HNMO Hub's sign-in is never shared with players or used as a fallback.", "Hãy nhập Google Cloud OAuth Client ID của riêng bạn trước. Tài khoản HNMO Hub không bao giờ được dùng chung hay làm dự phòng cho người chơi."),
                L(true, "Enter your own Google Cloud OAuth Client ID first. HNMO Hub's sign-in is never shared with players or used as a fallback.", "Hãy nhập Google Cloud OAuth Client ID của riêng bạn trước. Tài khoản HNMO Hub không bao giờ được dùng chung hay làm dự phòng cho người chơi."));
        }

        if (ValidatePlayerGoogleClientId(clientId, false) is { } enError
            && ValidatePlayerGoogleClientId(clientId, true) is { } viError)
        {
            return new SetupWizardPlayerGoogleTestResult(false, enError, viError);
        }

        var port = network.WebPort is >= 1 and <= 65535 ? network.WebPort : 8080;
        var portalState = await this.TryProbeLocalPortalGoogleClientIdAsync(port, cancellationToken).ConfigureAwait(false);
        if (portalState is { Reached: true, PublishedClientId: var publishedId })
        {
            if (string.Equals(publishedId, clientId, StringComparison.Ordinal))
            {
                return new SetupWizardPlayerGoogleTestResult(
                    true,
                    L(false, "Verified: your own Google Client ID is active on this server's Website (/website/settings, /portal/google & /portal/google-ticket).", "Đã xác minh: Google Client ID của bạn đang hoạt động trên Website của máy chủ (/website/settings, /portal/google & /portal/google-ticket)."),
                    L(true, "Verified: your own Google Client ID is active on this server's Website (/website/settings, /portal/google & /portal/google-ticket).", "Đã xác minh: Google Client ID của bạn đang hoạt động trên Website của máy chủ (/website/settings, /portal/google & /portal/google-ticket)."));
            }

            return new SetupWizardPlayerGoogleTestResult(
                true,
                L(false, "Client ID format is valid. Save Step 4 so the running Website (/portal/google & /portal/google-ticket) refreshes within 30 seconds.", "Định dạng Client ID hợp lệ. Hãy lưu Bước 4 để Website (/portal/google & /portal/google-ticket) tự cập nhật trong vòng 30 giây."),
                L(true, "Client ID format is valid. Save Step 4 so the running Website (/portal/google & /portal/google-ticket) refreshes within 30 seconds.", "Định dạng Client ID hợp lệ. Hãy lưu Bước 4 để Website (/portal/google & /portal/google-ticket) tự cập nhật trong vòng 30 giây."));
        }

        return new SetupWizardPlayerGoogleTestResult(
            true,
            L(false, "Client ID format is valid and isolated to your Google Cloud project (/portal/google & /portal/google-ticket will use it once the Website is running).", "Định dạng Client ID hợp lệ và dùng riêng cho dự án Google Cloud của bạn (/portal/google & /portal/google-ticket sẽ dùng ID này khi Website chạy)."),
            L(true, "Client ID format is valid and isolated to your Google Cloud project (/portal/google & /portal/google-ticket will use it once the Website is running).", "Định dạng Client ID hợp lệ và dùng riêng cho dự án Google Cloud của bạn (/portal/google & /portal/google-ticket sẽ dùng ID này khi Website chạy)."));
    }

    /// <inheritdoc />
    public SetupWizardChecklistState SaveStep5Safety(bool reviewed = true)
    {
        var state = this.LoadChecklist();
        state.Safety = reviewed;
        state.CurrentStep = 5;
        this.SaveChecklist(state);
        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState SetCurrentStep(int step)
    {
        var state = this.LoadChecklist();
        state.CurrentStep = Math.Clamp(step, 1, 5);
        this.SaveChecklist(state);
        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState CompleteWizard(bool syncAllCompletedSteps = false)
    {
        // Never force-check skipped checklist items (especially Safety); preserve only completed state.
        _ = syncAllCompletedSteps;
        var state = this.LoadChecklist();
        state.WizardCompleted = true;
        state.WizardDismissed = false;
        state.PendingFirstRunAutoOpen = false;
        state.CurrentStep = 5;
        state.CompletedAtUtc ??= DateTime.UtcNow;
        this.SaveChecklist(state);
        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState DismissWizard()
    {
        var state = this.LoadChecklist();
        state.WizardDismissed = true;
        state.PendingFirstRunAutoOpen = false;
        state.DismissedAtUtc = DateTime.UtcNow;
        this.SaveChecklist(state);
        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState ResumeWizard()
    {
        var state = this.LoadChecklist();
        state.WizardDismissed = false;
        state.CurrentStep = Math.Clamp(state.CurrentStep, 1, 5);
        this.SaveChecklist(state);
        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState MarkFirstRunAutoOpenPending()
    {
        var state = this.LoadChecklist();
        if (!state.WizardCompleted && !state.WizardDismissed)
        {
            state.PendingFirstRunAutoOpen = true;
            this.SaveChecklist(state);
        }

        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState ConsumeFirstRunAutoOpen()
    {
        var state = this.LoadChecklist();
        if (state.PendingFirstRunAutoOpen)
        {
            state.PendingFirstRunAutoOpen = false;
            this.SaveChecklist(state);
        }

        return state;
    }

    /// <inheritdoc />
    public SetupWizardChecklistState ToggleChecklistItem(string key, bool value)
    {
        var state = this.LoadChecklist();
        switch (key)
        {
            case "gameName":
                state.GameName = value;
                UpdateDismissedHint(state, "gameName", value);
                break;
            case "webAddress":
                state.WebAddress = value;
                UpdateDismissedHint(state, "webAddress", value);
                break;
            case "seasons":
                state.Seasons = value;
                break;
            case "payments":
                state.Payments = value;
                break;
            case "email":
                state.Email = value;
                UpdateDismissedHint(state, "email", value);
                break;
            case "safety":
                state.Safety = value;
                break;
        }

        this.SaveChecklist(state);
        return state;
    }

    private static string L(bool isVi, string en, string vi) => isVi ? vi : en;

    private static bool IsDisallowedBrandText(string value, bool disallowBackslash) =>
        value.Any(c => char.IsControl(c) || c == '<' || c == '>' || (disallowBackslash && c == '\\'));

    private static string? ValidatePlayerGoogleClientId(string clientId, bool isVi)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return L(
                isVi,
                "Enter your own Google Cloud OAuth Client ID, or keep this optional step skipped. HNMO Hub's Google client is never used as a fallback for players.",
                "Hãy nhập Google Cloud OAuth Client ID của riêng bạn hoặc giữ chế độ bỏ qua. Hệ thống không bao giờ dùng tài khoản Google của HNMO Hub làm dự phòng cho người chơi.");
        }

        if (clientId.Length > 200
            || clientId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '\\'))
        {
            return L(
                isVi,
                "Google Client ID must be up to 200 characters with no spaces or angle brackets.",
                "Google Client ID tối đa 200 ký tự và không chứa khoảng trắng hay dấu ngoặc nhọn.");
        }

        if (clientId.StartsWith("GOCSPX-", StringComparison.OrdinalIgnoreCase))
        {
            return L(
                isVi,
                "That looks like a Google Client Secret (GOCSPX-...). Paste the public Web Client ID ending in .apps.googleusercontent.com instead.",
                "Giá trị này giống Client Secret (GOCSPX-...). Hãy dán Web Client ID công khai kết thúc bằng .apps.googleusercontent.com.");
        }

        const string suffix = ".apps.googleusercontent.com";
        if (!clientId.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            || clientId.Length <= suffix.Length + 4)
        {
            return L(
                isVi,
                "Enter a Google Web Application OAuth Client ID ending in .apps.googleusercontent.com.",
                "Hãy nhập Google OAuth Client ID (loại Web application) kết thúc bằng .apps.googleusercontent.com.");
        }

        return null;
    }

    private static async Task<SetupWizardAddressCheckResult> ProbeReachabilitySafelyAsync(
        string publicAddress,
        int webPort,
        IReadOnlyList<(string SeasonKey, string Label, int Port)> seasonPorts,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(publicAddress)
            || publicAddress.Length > 253
            || publicAddress.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '?' or '#' or '@')
            || Uri.CheckHostName(publicAddress) == UriHostNameType.Unknown)
        {
            return new SetupWizardAddressCheckResult(
                publicAddress,
                WebsiteReachable: false,
                WebsitePort: webPort,
                Blocked: true,
                SummaryEn: "Enter a valid domain name or IP address (without http:// or paths) before checking.",
                SummaryVi: "Hãy nhập tên miền hoặc địa chỉ IP hợp lệ (không kèm http:// hoặc đường dẫn) trước khi kiểm tra.",
                SeasonPorts: []);
        }

        IPAddress? targetIp = null;
        if (publicAddress.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            targetIp = IPAddress.Loopback;
        }
        else if (IPAddress.TryParse(publicAddress, out var parsedIp))
        {
            var normalized = parsedIp.IsIPv4MappedToIPv6 ? parsedIp.MapToIPv4() : parsedIp;
            if (IPAddress.IsLoopback(normalized))
            {
                targetIp = IPAddress.Loopback;
            }
            else if (IsAllowedPublicIp(normalized))
            {
                targetIp = normalized;
            }
            else
            {
                return new SetupWizardAddressCheckResult(
                    publicAddress,
                    WebsiteReachable: false,
                    WebsitePort: webPort,
                    Blocked: true,
                    SummaryEn: "For security, only localhost or a public IP/domain can be probed (private, link-local, and metadata addresses are blocked).",
                    SummaryVi: "Vì lý do bảo mật, chỉ kiểm tra localhost hoặc IP/tên miền công khai (chặn địa chỉ nội bộ, link-local và metadata).",
                    SeasonPorts: []);
            }
        }
        else
        {
            try
            {
                using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                dnsCts.CancelAfter(TimeSpan.FromSeconds(2));
                var resolved = await Dns.GetHostAddressesAsync(publicAddress, dnsCts.Token).ConfigureAwait(false);
                if (resolved.Length == 0)
                {
                    return new SetupWizardAddressCheckResult(
                        publicAddress,
                        WebsiteReachable: false,
                        WebsitePort: webPort,
                        Blocked: false,
                        SummaryEn: $"Could not resolve DNS for {publicAddress}.",
                        SummaryVi: $"Không thể phân giải DNS cho {publicAddress}.",
                        SeasonPorts: []);
                }

                foreach (var address in resolved)
                {
                    var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
                    if (!IsAllowedPublicIp(normalized))
                    {
                        return new SetupWizardAddressCheckResult(
                            publicAddress,
                            WebsiteReachable: false,
                            WebsitePort: webPort,
                            Blocked: true,
                            SummaryEn: "Blocked: hostname resolves to a private, loopback, link-local, or reserved address.",
                            SummaryVi: "Bị chặn: tên miền trỏ tới địa chỉ nội bộ, loopback, link-local hoặc dành riêng.",
                            SeasonPorts: []);
                    }
                }

                targetIp = resolved[0].IsIPv4MappedToIPv6 ? resolved[0].MapToIPv4() : resolved[0];
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
            {
                return new SetupWizardAddressCheckResult(
                    publicAddress,
                    WebsiteReachable: false,
                    WebsitePort: webPort,
                    Blocked: false,
                    SummaryEn: $"DNS lookup timed out or failed for {publicAddress}.",
                    SummaryVi: $"Tra cứu DNS thất bại hoặc quá thời gian cho {publicAddress}.",
                    SeasonPorts: []);
            }
        }

        var ipLiteral = targetIp.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{targetIp}]" : targetIp.ToString();
        var websiteReachable = false;
        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Uri.UriSchemeHttp}://{ipLiteral}:{webPort}/");
            request.Headers.Host = publicAddress;
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            websiteReachable = (int)response.StatusCode is >= 100 and < 500;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            websiteReachable = false;
        }

        var portResults = new List<SetupWizardPortCheckResult>(seasonPorts.Count);
        foreach (var (seasonKey, label, port) in seasonPorts)
        {
            var isOpen = await ProbeTcpPortAsync(targetIp, port, cancellationToken).ConfigureAwait(false);
            portResults.Add(new SetupWizardPortCheckResult(
                seasonKey,
                label,
                port,
                isOpen,
                isOpen ? $"Port {port} is open." : $"Port {port} is closed or unreachable.",
                isOpen ? $"Cổng {port} đang mở." : $"Cổng {port} đang đóng hoặc không thể kết nối."));
        }

        var allPortsOpen = portResults.All(p => p.IsOpen);
        var summaryEn = websiteReachable && allPortsOpen
            ? $"Website (:{webPort}) and all {portResults.Count} enabled season port(s) are reachable on {publicAddress}."
            : !websiteReachable
                ? $"Website (:{webPort}) did not answer on {publicAddress}. Check firewall/port forwarding."
                : "Website responded, but one or more enabled season game ports appear closed.";
        var summaryVi = websiteReachable && allPortsOpen
            ? $"Website (:{webPort}) và cả {portResults.Count} cổng mùa giải đang bật đều kết nối được trên {publicAddress}."
            : !websiteReachable
                ? $"Website (:{webPort}) không phản hồi trên {publicAddress}. Hãy kiểm tra tường lửa/mở cổng."
                : "Website đã phản hồi nhưng một hoặc nhiều cổng game của mùa giải đang bật bị đóng.";

        return new SetupWizardAddressCheckResult(
            publicAddress,
            websiteReachable,
            webPort,
            Blocked: false,
            summaryEn,
            summaryVi,
            portResults);
    }

    private static async Task<bool> ProbeTcpPortAsync(IPAddress targetIp, int port, CancellationToken cancellationToken)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
            using var client = new TcpClient(targetIp.AddressFamily);
            await client.ConnectAsync(targetIp, port, timeoutCts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }
    }

    private static bool IsAllowedPublicIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            if (b[0] is 0 or 10 or 127 || b[0] >= 224)
            {
                return false;
            }

            if (b[0] == 100 && b[1] is >= 64 and <= 127)
            {
                return false;
            }

            if (b[0] == 169 && b[1] == 254)
            {
                return false;
            }

            if (b[0] == 172 && b[1] is >= 16 and <= 31)
            {
                return false;
            }

            if (b[0] == 192 && b[1] == 168)
            {
                return false;
            }

            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6Teredo)
            {
                return false;
            }

            var b = address.GetAddressBytes();
            return (b[0] & 0xFE) != 0xFC;
        }

        return false;
    }

    private async Task<SetupWizardSafetyStatus> LoadSafetyAsync(CancellationToken cancellationToken)
    {
        BackupInfo? newestBackup = null;
        if (this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            try
            {
                var saveDir = Path.GetDirectoryName(Path.GetFullPath(settingsService.SettingsFilePath)) ?? ".";
                newestBackup = ControlOperations.ListBackups(saveDir).FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                this._logger.LogWarning(ex, "Couldn't inspect host backups for setup wizard safety summary.");
            }
        }

        var twoFactorEnabled = false;
        var hasAdminContext = false;
        if (this._services.GetService<AuthenticationStateProvider>() is { } authProvider
            && this._services.GetService<IAdminUserRepository>() is { } adminUsers)
        {
            try
            {
                var authState = await authProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
                var loginName = authState.User.Identity?.Name;
                if (!string.IsNullOrWhiteSpace(loginName))
                {
                    var user = await adminUsers.GetByNormalizedLoginNameAsync(
                        loginName.Trim().ToUpperInvariant(),
                        cancellationToken).ConfigureAwait(false);
                    if (user is not null)
                    {
                        hasAdminContext = true;
                        twoFactorEnabled = user.IsTwoFactorEnabled;
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                this._logger.LogWarning(ex, "Couldn't inspect admin 2FA status for setup wizard safety summary.");
            }
        }

        return new SetupWizardSafetyStatus(
            HasBackup: newestBackup is not null,
            LastBackupFileName: newestBackup?.FileName,
            LastBackupCreatedSydney: newestBackup?.CreatedSydney,
            LastBackupSizeBytes: newestBackup?.SizeBytes ?? 0,
            TwoFactorEnabled: twoFactorEnabled,
            HasAdminContext: hasAdminContext);
    }

    private IHnmoPlayerStateRowBackend ResolveChecklistBackend()
    {
        if (this._checklistBackendOverride is not null)
        {
            this._checklistBackendOverride.EnsureSchema();
            return this._checklistBackendOverride;
        }

        var resolved = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName);
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(resolved);
        backend.EnsureSchema();
        return backend;
    }

    private async Task<SetupWizardBrandDraft> LoadBrandAsync(CancellationToken cancellationToken)
    {
        var featureGate = this._services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        if (!featureGate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return new SetupWizardBrandDraft();
        }

        if (this._services.GetService<ISetupWizardBrandAdapter>() is { } adapter)
        {
            return await adapter.LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        var draft = new SetupWizardBrandDraft();
        if (this._services.GetService<IPersistenceContextProvider>() is { } persistence)
        {
            try
            {
                var (_, _, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
                    persistence,
                    typeof(GameNamePlugIn),
                    cancellationToken).ConfigureAwait(false);
                if (saved is not null)
                {
                    draft.Name = saved.Name ?? string.Empty;
                    draft.ShortDescription = saved.ShortDescription ?? string.Empty;
                    draft.HasLogo = !string.IsNullOrWhiteSpace(saved.LogoUrl);
                    draft.AdminLogoUrl = saved.LogoUrl;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or JsonException)
            {
                this._logger.LogWarning(ex, "Couldn't load GameNameConfiguration for setup wizard.");
            }
        }

        return draft;
    }

    private async Task<IReadOnlyList<string>> SaveDefaultBrandAsync(
        SetupWizardBrandDraft draft,
        bool isVi,
        CancellationToken cancellationToken)
    {
        var name = (draft.Name ?? string.Empty).Trim();
        var description = (draft.ShortDescription ?? string.Empty).Trim();
        var validationErrors = new List<string>();

        if (name.Length is < 1 or > 60 || IsDisallowedBrandText(name, disallowBackslash: true))
        {
            validationErrors.Add(L(
                isVi,
                "Server name must be 1–60 characters without <, > or \\.",
                "Tên máy chủ phải từ 1–60 ký tự và không chứa <, > hoặc \\."));
        }

        if (description.Length > 200 || IsDisallowedBrandText(description, disallowBackslash: false))
        {
            validationErrors.Add(L(
                isVi,
                "Short description must be up to 200 plain-text characters without < or >.",
                "Mô tả ngắn tối đa 200 ký tự văn bản thuần và không chứa < hoặc >."));
        }

        if (validationErrors.Count > 0)
        {
            return validationErrors;
        }

        draft.Name = name;
        draft.ShortDescription = description;

        if (this._services.GetService<IPersistenceContextProvider>() is not { } persistence)
        {
            return validationErrors;
        }

        try
        {
            var (exists, _, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
                persistence,
                typeof(GameNamePlugIn),
                cancellationToken).ConfigureAwait(false);
            var next = saved ?? new GameNameConfiguration();
            next.Name = name;
            next.ShortDescription = description;

            var savedOk = await this.SavePlugInAsync(
                persistence,
                typeof(GameNamePlugIn),
                next,
                isActive: true,
                rowExists: exists,
                setActiveIfChanged: true,
                cancellationToken).ConfigureAwait(false);
            if (savedOk)
            {
                AdminHostBranding.Invalidate();
            }
            else
            {
                validationErrors.Add(L(
                    isVi,
                    "Brand settings could not be saved right now.",
                    "Không thể lưu cài đặt thương hiệu lúc này."));
            }
        }
        catch (AdminOperationException ex)
        {
            validationErrors.Add(ex.Message);
        }

        return validationErrors;
    }

    private SetupWizardNetworkAndMailDraft LoadNetworkAndMail(bool isHostComputer)
    {
        var draft = new SetupWizardNetworkAndMailDraft
        {
            IsHostComputer = isHostComputer,
        };

        if (this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            try
            {
                var host = settingsService.Load();
                draft.PublicAddress = host.PublicAddress;
                draft.WebPort = host.WebPort;
                draft.GameAddress = host.GameAddress;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                this._logger.LogWarning(ex, "Couldn't load HostSettings for setup wizard.");
            }
        }

        if (this._services.GetService<WebsiteMailSettingsStore>() is { } mailStore)
        {
            try
            {
                var mail = mailStore.Read();
                draft.SmtpEnabled = mail.Enabled;
                draft.SmtpHost = mail.Host;
                draft.SmtpPort = mail.Port;
                draft.SmtpFrom = mail.From;
                draft.SmtpUserName = mail.UserName;
                draft.SmtpProvider = SetupWizardSmtpProviders.InferFromHost(mail.Host);
                draft.SmtpPassword = string.Empty;
                draft.SmtpHasSavedPassword = mail.HasPassword;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                this._logger.LogWarning(ex, "Couldn't load SMTP mail settings for setup wizard.");
            }
        }

        return draft;
    }

    private Task<SetupWizardSeasonsDraft> LoadSeasonsAsync(
        SetupWizardChecklistState checklist,
        SetupWizardHubLinkStatus hubLink,
        bool isHostComputer,
        CancellationToken cancellationToken)
    {
        if (this._services.GetService<ISetupWizardSeasonsAdapter>() is { } adapter)
        {
            return adapter.LoadAsync(checklist, hubLink, isHostComputer, cancellationToken);
        }

        var draft = new SetupWizardSeasonsDraft
        {
            IsHostComputer = isHostComputer,
            HubLinked = hubLink.IsLinked,
            SeasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0",
            SupportsSeasonSixToggle = true,
            SeasonSixEnabled = true,
            ClassicEnabled = checklist.ClassicSelected,
        };

        if (this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            try
            {
                var host = settingsService.Load();
                draft.SeasonSixEnabled = host.SeasonSixEnabled;
                draft.SeasonNineEnabled = host.SeasonNineEnabled;
                draft.ArenaEnabled = host.ArenaEnabled;
                draft.ClassicEnabled = host.ClassicEnabled;
                draft.GrandfatheredMultiSeason = host.GrandfatheredMultiSeason;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                this._logger.LogWarning(ex, "Couldn't load HostSettings for setup wizard seasons.");
            }
        }

        return Task.FromResult(draft);
    }

    /// <summary>Builds the set of host ports already bound by the running instance so unrelated saves don't reject them.</summary>
    /// <param name="settings">Loaded host settings.</param>
    /// <returns>The bound port set.</returns>
    internal static HashSet<int> BuildAlreadyBoundPorts(HostSettings settings)
    {
        var bound = new HashSet<int>
        {
            settings.WebPort,
            settings.AdminPort,
            settings.ConnectServerPort,
            settings.DatabasePort,
        };
        if (settings.ManagementControlPort > 0)
        {
            bound.Add(settings.ManagementControlPort);
        }

        return bound;
    }

    /// <summary>
    /// Appends localized guidance pointing administrators to <c>/host-settings</c> when a hidden host setting
    /// (for example a custom <see cref="HostSettings.PostgresPath"/>) blocks Step 1 season selection.
    /// </summary>
    /// <param name="hostErrors">Validation errors returned by <see cref="IHostSettingsService.Validate"/>.</param>
    /// <param name="isVi"><c>true</c> for Vietnamese, <c>false</c> for English.</param>
    /// <returns>The error list with Step 1 navigation guidance appended.</returns>
    internal static IReadOnlyList<string> EnrichStep1HostValidationErrors(IReadOnlyList<string> hostErrors, bool isVi)
    {
        if (hostErrors.Count == 0)
        {
            return hostErrors;
        }

        var result = new List<string>(hostErrors.Count + 1);
        result.AddRange(hostErrors);
        result.Add(L(
            isVi,
            "Open Server settings (/host-settings) to review hidden host paths or ports blocking Step 1.",
            "Mở Cài đặt máy chủ (/host-settings) để kiểm tra đường dẫn hoặc cổng máy chủ đang chặn Bước 1."));
        return result;
    }

    private async Task<IReadOnlyList<string>> SaveDefaultSeasonsAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardChecklistState checklist,
        bool isVi,
        CancellationToken cancellationToken)
    {
        if (!draft.SupportsSeasonSixToggle && !draft.SeasonSixEnabled)
        {
            return
            [
                L(
                    isVi,
                    "Season 6.3 remains enabled as the primary realm on this build.",
                    "Season 6.3 luôn được bật làm cụm chính trên bản dựng này."),
            ];
        }

        if (this._services.GetService<IHostSettingsService>() is { } settingsService)
        {
            var settings = settingsService.Load();
            var previousSnapshot = settings.CloneAdmissionSnapshot();
            var bound = BuildAlreadyBoundPorts(settings);
            settings.SeasonSixEnabled = draft.SeasonSixEnabled;
            settings.SeasonNineEnabled = draft.SeasonNineEnabled;
            settings.ArenaEnabled = draft.ArenaEnabled;
            settings.ClassicEnabled = draft.ClassicEnabled;
            var hostErrors = settingsService.Validate(settings, bound);
            if (hostErrors.Count > 0)
            {
                settings.SeasonSixEnabled = previousSnapshot.SeasonSixEnabled;
                settings.SeasonNineEnabled = previousSnapshot.SeasonNineEnabled;
                settings.ArenaEnabled = previousSnapshot.ArenaEnabled;
                settings.ClassicEnabled = previousSnapshot.ClassicEnabled;
                return EnrichStep1HostValidationErrors(hostErrors, isVi);
            }

            await settingsService.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
            await this.TrySyncLauncherSeasonsAsync(cancellationToken).ConfigureAwait(false);
        }

        checklist.ClassicSelected = draft.ClassicEnabled;
        return [];
    }

    private async Task<SetupWizardPlayerGoogleDraft> LoadPlayerGoogleAsync(CancellationToken cancellationToken)
    {
        var draft = new SetupWizardPlayerGoogleDraft();
        if (this._services.GetService<IPersistenceContextProvider>() is not { } persistence)
        {
            return draft;
        }

        try
        {
            var (_, _, saved) = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(
                persistence,
                typeof(WebsitePlugIn),
                cancellationToken).ConfigureAwait(false);
            if (saved is not null && !string.IsNullOrWhiteSpace(saved.GoogleClientId))
            {
                draft.Enabled = true;
                draft.ClientId = saved.GoogleClientId.Trim();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or JsonException)
        {
            this._logger.LogWarning(ex, "Couldn't load WebsiteConfiguration GoogleClientId for setup wizard.");
        }

        return draft;
    }

    private async Task<(bool Reached, string? PublishedClientId)> TryProbeLocalPortalGoogleClientIdAsync(
        int webPort,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(750));
            using var http = new HttpClient();
            using var response = await http.GetAsync(
                $"{Uri.UriSchemeHttp}://127.0.0.1:{webPort}/website/settings",
                timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (false, null);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            var id = doc.RootElement.TryGetProperty("googleClientId", out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()?.Trim()
                : null;
            return (true, string.IsNullOrWhiteSpace(id) ? null : id);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return (false, null);
        }
    }

    private async Task TrySyncLauncherSeasonsAsync(CancellationToken cancellationToken)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                $"{Uri.UriSchemeHttp}://127.0.0.1:{launcherPort}/api/control/seasons/sync");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            _ = resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Launcher may not be running in isolated tests.
        }
    }

    private async Task<bool> SavePlugInAsync<TConfig>(
        IPersistenceContextProvider persistence,
        Type pluginType,
        TConfig config,
        bool isActive,
        bool rowExists,
        bool setActiveIfChanged,
        CancellationToken cancellationToken)
        where TConfig : class
    {
        var pluginId = pluginType.GUID;
        var hostMode = this._services.GetService<AdminWriteSettings>()?.HostMode
            ?? (HnmoHostModeParser.TryParse(Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName), out var envMode) ? envMode : HnmoHostMode.AllInOne);
        SharedPlugInSettingsAccess.EnsureWriteAllowed(pluginId, hostMode);

        var holder = new PlugInConfiguration();
        holder.SetConfiguration(config, null);
        var json = holder.CustomConfiguration ?? "{}";

        var pluginOps = this._services.GetService<PluginWriteOperations>();
        var configurations = this._services.GetService<IDataSource<GameConfiguration>>();
        if ((!rowExists || pluginOps is null) && configurations is not null
            && (pluginOps is null || !HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled()))
        {
            var gameConfigId = (await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).GetId();
            using var context = persistence.CreateNewContext();
            var gameConfig = await context.GetByIdAsync<GameConfiguration>(gameConfigId, cancellationToken).ConfigureAwait(false);
            if (gameConfig is not null)
            {
                var existing = gameConfig.PlugInConfigurations.FirstOrDefault(p => p.TypeId == pluginId);
                if (existing is null)
                {
                    var created = context.CreateNew<PlugInConfiguration>();
                    created.TypeId = pluginId;
                    created.IsActive = isActive;
                    created.CustomConfiguration = json;
                    gameConfig.PlugInConfigurations.Add(created);
                }
                else
                {
                    existing.IsActive = isActive;
                    existing.CustomConfiguration = json;
                }

                if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
                await configurations.InvalidateAsync().ConfigureAwait(false);
                try
                {
                    await SharedPlugInSettingsAccess.UpsertIfSharedAsync(pluginId, isActive, json, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._services.GetService<ILogger<SetupWizardService>>()?.LogCritical(
                        ex,
                        "RECONCILIATION REQUIRED — SetupWizardService committed local PlugInConfiguration for {PluginId} but failed upserting shared setting.",
                        pluginId);
                    throw;
                }

                return true;
            }
        }

        if (pluginOps is not null)
        {
            var preview = await pluginOps.ReplaceFromPanelAsync(pluginId, config, json, false, null, cancellationToken).ConfigureAwait(false);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await pluginOps.ReplaceFromPanelAsync(pluginId, config, json, true, token, cancellationToken).ConfigureAwait(false);
            }

            if (setActiveIfChanged || !rowExists)
            {
                var (_, currentActive, _) = await PlugInSettings.ReadStoredAsync<TConfig>(persistence, pluginType, cancellationToken).ConfigureAwait(false);
                if (currentActive != isActive)
                {
                    var activePreview = await pluginOps.SetActiveAsync(pluginId, isActive, false, null, cancellationToken).ConfigureAwait(false);
                    if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                    {
                        await pluginOps.SetActiveAsync(pluginId, isActive, true, activeToken, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            return true;
        }

        return false;
    }
}
