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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Worlds;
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
        var mutexName = @"Local\HNMO_SetupChecklist_" + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..16];
        using var mutex = new Mutex(false, mutexName);
        var acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                var existing = this.ReadSharedChecklist(path, out var usable);
                if (existing is null && !usable)
                {
                    // A damaged file is kept for a look at it; one that is only held can't be moved, and nothing is written.
                    RetryWhileHeld(() =>
                    {
                        File.Move(path, path + ".damaged", overwrite: true);
                        return true;
                    });
                }

                var toWrite = state.Clone();
                if (existing is not null
                    && !string.IsNullOrEmpty(toWrite.PendingDifficultyPresetId)
                    && string.Equals(existing.PendingDifficultyPresetId, toWrite.PendingDifficultyPresetId, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var s in existing.DifficultyAppliedSeasons)
                    {
                        toWrite.DifficultyAppliedSeasons.Add(s);
                    }

                    foreach (var (k, v) in existing.DifficultySkippedReasons)
                    {
                        toWrite.DifficultySkippedReasons.TryAdd(k, v);
                    }
                }

                var serialized = SerializeStatePreservingPresetFields(path, toWrite);
                File.WriteAllText(temporary, serialized);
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
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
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

        var existingBrand = await this.LoadBrandAsync(cancellationToken).ConfigureAwait(false);
        var nameErrors = ValidateCustomServerName(draft.Name, isVi, existingBrand.Name);
        if (nameErrors.Count > 0)
        {
            return nameErrors;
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
                    "Hãy nhập tên server SMTP hợp lệ trước khi bật gửi email."));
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
                        "Không thể lưu cài đặt SMTP. Hãy kiểm tra server, cổng, email gửi và quyền ghi tệp."));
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
                L(false, "Outbound mail sender is unavailable in this host environment.", "Dịch vụ gửi email hiện không khả dụng trong môi trường server này."),
                L(true, "Outbound mail sender is unavailable in this host environment.", "Dịch vụ gửi email hiện không khả dụng trong môi trường server này."));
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
                L(false, "Could not deliver the test email. Check your SMTP host, port, TLS, and credentials.", "Không gửi được email thử. Hãy kiểm tra server SMTP, cổng, TLS và thông tin đăng nhập."),
                L(true, "Could not deliver the test email. Check your SMTP host, port, TLS, and credentials.", "Không gửi được email thử. Hãy kiểm tra server SMTP, cổng, TLS và thông tin đăng nhập."));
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
            ErrorEn: L(false, "Hub account linking activates once the host launcher link service is connected.", "Liên kết tài khoản Hub sẽ hoạt động khi dịch vụ liên kết của launcher server được kết nối."),
            ErrorVi: L(true, "Hub account linking activates once the host launcher link service is connected.", "Liên kết tài khoản Hub sẽ hoạt động khi dịch vụ liên kết của launcher server được kết nối.")));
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
            ErrorEn: L(false, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh server này."),
            ErrorVi: L(true, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh server này.")));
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
            ErrorEn: L(false, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh server này."),
            ErrorVi: L(true, "Hub account linking is not active in this host context.", "Liên kết tài khoản Hub chưa hoạt động trong ngữ cảnh server này.")));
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
                    "Chỉ có thể thay đổi các season đang chạy trực tiếp trên máy."),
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
                    L(false, "Verified: your own Google Client ID is active on this server's Website (/website/settings, /portal/google & /portal/google-ticket).", "Đã xác minh: Google Client ID của bạn đang hoạt động trên Website của server (/website/settings, /portal/google & /portal/google-ticket)."),
                    L(true, "Verified: your own Google Client ID is active on this server's Website (/website/settings, /portal/google & /portal/google-ticket).", "Đã xác minh: Google Client ID của bạn đang hoạt động trên Website của server (/website/settings, /portal/google & /portal/google-ticket)."));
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
            ? $"Website (:{webPort}) và cả {portResults.Count} cổng season đang bật đều kết nối được trên {publicAddress}."
            : !websiteReachable
                ? $"Website (:{webPort}) không phản hồi trên {publicAddress}. Hãy kiểm tra tường lửa/mở cổng."
                : "Website đã phản hồi nhưng một hoặc nhiều cổng game của season đang bật bị đóng.";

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
        var name = AdminHostBranding.StripControlAndBidiChars(draft.Name ?? string.Empty).Trim();
        var description = (draft.ShortDescription ?? string.Empty).Trim();
        var existingBrand = await this.LoadBrandAsync(cancellationToken).ConfigureAwait(false);
        var validationErrors = new List<string>(ValidateCustomServerName(name, isVi, existingBrand.Name));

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
            "Mở Cài đặt server (/host-settings) để kiểm tra đường dẫn hoặc cổng server đang chặn Bước 1."));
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
                    "Season 6.3 remains enabled as the primary season on this build.",
                    "Season 6.3 luôn được bật làm season chính trên bản dựng này."),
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

    /// <summary>Minimum allowed custom server name length.</summary>
    public const int MinCustomServerNameLength = HostBrandSettings.MinCustomNameLength;

    /// <summary>Maximum allowed custom server name length.</summary>
    public const int MaxCustomServerNameLength = HostBrandSettings.MaxCustomNameLength;

    private static readonly string[] PresetChecklistJsonKeys =
    [
        "authMode",
        "presetId",
        "shopPreset",
        "serverName",
        "defaultSeason",
        "autoPlayEnabled",
    ];

    /// <summary>
    /// Validates a custom server name for the setup wizard using the unified host server-name rule
    /// (3–40 characters, refuses default placeholders <c>"HenryN Mu Online"</c> and <c>"HNMO"</c>,
    /// and disallows control/HTML characters).
    /// </summary>
    /// <param name="rawName">The candidate server name.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when valid.</returns>
    public static IReadOnlyList<string> ValidateCustomServerName(string? rawName, bool isVi) =>
        ValidateCustomServerName(rawName, isVi, existingSavedName: null);

    /// <summary>
    /// Validates a custom server name for the setup wizard using the unified host server-name rule,
    /// allowing an existing saved name longer than 40 characters to remain valid.
    /// </summary>
    /// <param name="rawName">The candidate server name.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="existingSavedName">Optional existing saved server name.</param>
    /// <returns>Validation errors, or empty when valid.</returns>
    public static IReadOnlyList<string> ValidateCustomServerName(string? rawName, bool isVi, string? existingSavedName)
    {
        var stripped = AdminHostBranding.StripControlAndBidiChars(rawName ?? string.Empty);
        return HostSettingsValidator.ValidateServerName(
            stripped,
            isVi,
            out _,
            out _,
            out var errorMessage,
            out _,
            existingSavedName)
            ? []
            : [errorMessage];
    }

    /// <summary>
    /// Loads the persisted preset/streamline fields (<c>authMode</c>, <c>presetId</c>,
    /// <c>shopPreset</c>, <c>serverName</c>, <c>defaultSeason</c>, <c>autoPlayEnabled</c>)
    /// from <c>host-setup-checklist.json</c>, enforcing Classic AutoPlay lock if applicable.
    /// </summary>
    /// <returns>A clean <see cref="SetupWizardPresetDraft"/> representing the persisted state.</returns>
    public SetupWizardPresetDraft LoadPresetChecklist()
    {
        var draft = SetupWizardPresetDraft.CreateDefault();
        if (this.ResolveSharedChecklistPath() is not { } path || !File.Exists(path))
        {
            return draft;
        }

        try
        {
            var node = RetryWhileHeld(() => JsonNode.Parse(File.ReadAllText(path))) as JsonObject;
            if (node is null)
            {
                return draft;
            }

            if (node["authMode"]?.GetValue<string>() is { Length: > 0 } authMode)
            {
                draft.AuthMode = authMode.Trim();
            }

            if (node["presetId"]?.GetValue<string>() is { Length: > 0 } presetId
                && SetupWizardDifficultyPresets.TryGetSettings(presetId, out _))
            {
                SetupWizardDifficultyPresets.ApplyTo(draft, presetId);
            }

            if (node["shopPreset"]?.GetValue<string>() is { Length: > 0 } shopPreset
                && SetupWizardShopPresets.TryGetSettings(shopPreset, out _))
            {
                SetupWizardShopPresets.ApplyTo(draft, shopPreset);
            }

            if (node["serverName"]?.GetValue<string>() is { } serverName)
            {
                draft.ServerName = AdminHostBranding.StripControlAndBidiChars(serverName).Trim();
            }

            if (node["defaultSeason"]?.GetValue<string>() is { Length: > 0 } defaultSeason
                && HnmoSeasonInstance.TryParse(defaultSeason, out var canonicalSeason))
            {
                draft.DefaultSeason = canonicalSeason;
            }

            var requestedAutoPlay = node["autoPlayEnabled"]?.GetValue<bool>() ?? draft.AutoPlayEnabled;
            var policy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy(draft.DefaultSeason, requestedAutoPlay);
            draft.DefaultSeason = policy.SeasonKey;
            draft.AutoPlayEnabled = policy.AutoPlayEnabled;
            draft.AutoPlayLockedOff = policy.AutoPlayLockedOff;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Couldn't read preset fields from host-setup-checklist.json.");
        }

        return draft;
    }

    /// <summary>
    /// Validates and atomically persists <paramref name="draft"/> (<c>authMode</c>, <c>presetId</c>,
    /// <c>shopPreset</c>, <c>serverName</c>, <c>defaultSeason</c>, <c>autoPlayEnabled</c>) into
    /// <c>host-setup-checklist.json</c> using temp-file write + replace/move.
    /// </summary>
    /// <param name="draft">The preset draft to validate and persist.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    public IReadOnlyList<string> SavePresetChecklist(SetupWizardPresetDraft draft, bool isVi = false)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var errors = new List<string>();
        errors.AddRange(ValidateCustomServerName(draft.ServerName, isVi));

        var season = HnmoSeasonInstance.TryParse(draft.DefaultSeason, out var canonicalSeason)
            ? canonicalSeason
            : string.Empty;
        if (string.IsNullOrEmpty(season))
        {
            errors.Add(L(
                isVi,
                "Select a valid default season (s6, s9, arena, or classic).",
                "Hãy chọn một season mặc định hợp lệ (s6, s9, arena hoặc classic)."));
        }
        else
        {
            errors.AddRange(SetupWizardSeasonsAdapter.ValidateAutoPlaySelection(season, draft.AutoPlayEnabled, isVi));
        }

        if (!SetupWizardDifficultyPresets.TryGetSettings(draft.PresetId, out _))
        {
            errors.Add(L(
                isVi,
                "Select a valid difficulty preset (easy, medium, or hard).",
                "Hãy chọn một gói độ khó hợp lệ (easy, medium hoặc hard)."));
        }

        if (!SetupWizardShopPresets.TryGetSettings(draft.ShopPreset, out _))
        {
            errors.Add(L(
                isVi,
                "Select a valid shop preset (original_plus0, balanced_shop, or custom).",
                "Hãy chọn một gói cửa hàng hợp lệ (original_plus0, balanced_shop hoặc custom)."));
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        draft.ServerName = AdminHostBranding.StripControlAndBidiChars(draft.ServerName).Trim();
        draft.AuthMode = string.IsNullOrWhiteSpace(draft.AuthMode) ? "local" : draft.AuthMode.Trim();
        SetupWizardDifficultyPresets.ApplyTo(draft, draft.PresetId);
        SetupWizardShopPresets.ApplyTo(draft, draft.ShopPreset);

        var policy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy(season, draft.AutoPlayEnabled);
        draft.DefaultSeason = policy.SeasonKey;
        draft.AutoPlayEnabled = policy.AutoPlayEnabled;
        draft.AutoPlayLockedOff = policy.AutoPlayLockedOff;

        var checklist = this.LoadChecklist();
        checklist.GameName = true;
        checklist.Seasons = true;
        checklist.ClassicSelected = SetupWizardSeasonsAdapter.IsClassicSeason(draft.DefaultSeason);
        checklist.DismissedHints.Remove("gameName");
        this.SaveChecklist(checklist);

        if (this.ResolveSharedChecklistPath() is { } path)
        {
            this.WriteSharedPresetFields(path, checklist, draft);
        }

        return [];
    }

    /// <inheritdoc />
    public (string DifficultyPresetId, string ShopPresetId, string DefaultSeason) LoadInitialChoices()
        => (string.Empty, string.Empty, string.Empty);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ApplyPendingDifficultyForCurrentSeasonAsync(CancellationToken cancellationToken = default)
    {
        var checklist = this.LoadChecklist();
        if (string.IsNullOrWhiteSpace(checklist.PendingDifficultyPresetId))
        {
            return [];
        }

        var currentSeason = HnmoSeasonInstance.Current;
        if (checklist.DifficultyAppliedSeasons.Contains(currentSeason))
        {
            return [];
        }

        var preset = ConfigHelperPresetService.ProgressionPresets
            .FirstOrDefault(p => string.Equals(p.Id, checklist.PendingDifficultyPresetId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (preset is null)
        {
            return [];
        }

        if (this._services.GetService<IPersistenceContextProvider>() is not { } persistence)
        {
            return [];
        }

        var pluginOps = this._services.GetService<PluginWriteOperations>();
        using var context = persistence.CreateNewContext();
        var gameConfig = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        var errors = await this.ApplyDifficultyToCurrentSeasonCoreAsync(
            preset,
            SetupWizardSeasonsAdapter.IsClassicSeason(currentSeason),
            isVi: false,
            persistence,
            pluginOps,
            context,
            gameConfig,
            explicitFullModeChoice: false,
            cancellationToken).ConfigureAwait(false);
        if (errors.Count == 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return errors;
    }

    private async Task<List<string>> ApplyDifficultyToCurrentSeasonCoreAsync(
        ConfigHelperPresetService.ProgressionPresetDefinition progressionPreset,
        bool isClassic,
        bool isVi,
        IPersistenceContextProvider persistence,
        PluginWriteOperations? pluginOps,
        IContext context,
        GameConfiguration? gameConfig,
        bool explicitFullModeChoice,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var difficultyChecklist = this.LoadChecklist();
        var currentSeason = HnmoSeasonInstance.Current;
        var hasPlayers = explicitFullModeChoice
            ? false
            : await HasRealPlayersAsync(persistence, gameConfig, cancellationToken).ConfigureAwait(false);

        var (_, rateActive, rateSaved) = await PlugInSettings.ReadStoredAsync<RateTuningConfiguration>(
            persistence,
            typeof(RateTuningPlugIn),
            cancellationToken).ConfigureAwait(false);
        var rateConfig = rateSaved ?? new RateTuningConfiguration();

        var (_, resetActive, resetSaved) = await PlugInSettings.ReadStoredAsync<ResetOptionsConfiguration>(
            persistence,
            typeof(ResetOptionsPlugIn),
            cancellationToken).ConfigureAwait(false);
        var resetConfig = resetSaved ?? new ResetOptionsConfiguration();

        var alreadyApplied = !explicitFullModeChoice && difficultyChecklist.DifficultyAppliedSeasons.Contains(currentSeason);
        var hostChanged = !explicitFullModeChoice
            && ((gameConfig is not null && Math.Abs(gameConfig.ExperienceRate - 1.0f) > 0.001f)
                || (rateSaved is { Enabled: true }));

        if (!alreadyApplied)
        {
            if (hasPlayers || hostChanged)
            {
                difficultyChecklist.DifficultySkippedReasons[currentSeason] = hasPlayers ? "players" : "hostChanged";
            }
            else
            {
                var progState = new ConfigHelperPresetService.ProgressionState
                {
                    GameConfiguration = gameConfig,
                    RateTuning = rateConfig,
                    ResetOptions = resetConfig,
                };
                var progResult = ConfigHelperPresetService.ApplyProgressionTuning(progState, progressionPreset.Options, isClassic, isVi);
                if (!progResult.Success)
                {
                    errors.Add(progResult.ErrorMessage ?? L(isVi, "Failed to apply difficulty preset.", "Không áp dụng được gói độ khó."));
                    return errors;
                }

                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                if (pluginOps is not null)
                {
                    await PlugInSettingsEdit.Of(typeof(RateTuningPlugIn), rateSaved, rateActive)
                        .SaveAsync(persistence, pluginOps, rateConfig, rateActive).ConfigureAwait(false);
                    await PlugInSettingsEdit.Of(typeof(ResetOptionsPlugIn), resetSaved, resetActive)
                        .SaveAsync(persistence, pluginOps, resetConfig, resetActive).ConfigureAwait(false);
                }

                difficultyChecklist.DifficultySkippedReasons.Remove(currentSeason);
            }
        }

        if (!explicitFullModeChoice)
        {
            difficultyChecklist.PendingDifficultyPresetId = progressionPreset.Id;
        }

        difficultyChecklist.DifficultyAppliedSeasons.Add(currentSeason);
        this.SaveChecklist(difficultyChecklist);
        return errors;
    }

    /// <inheritdoc />
    public async Task<bool> HasRealPlayersInCurrentSeasonAsync(CancellationToken cancellationToken = default)
    {
        if (this._services.GetService<IPersistenceContextProvider>() is not { } persistence)
        {
            return false;
        }

        using var context = persistence.CreateNewContext();
        var gameConfig = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        return await HasRealPlayersAsync(persistence, gameConfig, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> HasRealPlayersAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration? gameConfig,
        CancellationToken cancellationToken)
    {
        if (gameConfig is not null)
        {
            using var playerContext = persistence.CreateNewPlayerContext(gameConfig);
            return await playerContext.HasRealCharactersAsync(cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ApplyInitialChoicesAsync(
        string difficultyPresetId,
        string shopPresetId,
        string defaultSeason,
        bool isVi,
        bool explicitFullModeChoice = false,
        CancellationToken cancellationToken = default)
    {
        var hasDifficulty = !string.IsNullOrWhiteSpace(difficultyPresetId);
        var hasShop = !string.IsNullOrWhiteSpace(shopPresetId);
        var hasSeason = !string.IsNullOrWhiteSpace(defaultSeason);
        if (!hasDifficulty && !hasShop && !hasSeason)
        {
            return [];
        }

        var errors = new List<string>();
        ConfigHelperPresetService.ProgressionPresetDefinition? progressionPreset = null;
        if (hasDifficulty)
        {
            progressionPreset = ConfigHelperPresetService.ProgressionPresets
                .FirstOrDefault(p => string.Equals(p.Id, difficultyPresetId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (progressionPreset is null)
            {
                errors.Add(L(
                    isVi,
                    "Select a valid difficulty preset.",
                    "Hãy chọn một gói độ khó hợp lệ."));
            }
        }

        ConfigHelperPresetService.ShopVipPresetDefinition? shopPreset = null;
        if (hasShop)
        {
            shopPreset = ConfigHelperPresetService.ShopVipPresets
                .FirstOrDefault(p => string.Equals(p.Id, shopPresetId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (shopPreset is null)
            {
                errors.Add(L(
                    isVi,
                    "Select a valid shop preset.",
                    "Hãy chọn một gói cửa hàng hợp lệ."));
            }
        }

        var canonicalSeason = string.Empty;
        if (hasSeason && !HnmoSeasonInstance.TryParse(defaultSeason, out canonicalSeason))
        {
            errors.Add(L(
                isVi,
                "Select a valid default season (s6, s9, classic, or arena).",
                "Hãy chọn một season mặc định hợp lệ (s6, s9, classic hoặc arena)."));
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        var isClassic = hasSeason
            ? SetupWizardSeasonsAdapter.IsClassicSeason(canonicalSeason)
            : HnmoSeasonInstance.IsClassic;

        if ((progressionPreset is not null || shopPreset is not null)
            && this._services.GetService<IPersistenceContextProvider>() is { } persistence)
        {
            var pluginOps = this._services.GetService<PluginWriteOperations>();
            using var context = persistence.CreateNewContext();
            var gameConfig = (await context.GetAsync<GameConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault();

            if (progressionPreset is not null)
            {
                var difficultyErrors = await this.ApplyDifficultyToCurrentSeasonCoreAsync(
                    progressionPreset,
                    isClassic,
                    isVi,
                    persistence,
                    pluginOps,
                    context,
                    gameConfig,
                    explicitFullModeChoice,
                    cancellationToken).ConfigureAwait(false);
                if (difficultyErrors.Count > 0)
                {
                    errors.AddRange(difficultyErrors);
                    return errors;
                }
            }

            if (shopPreset is not null)
            {
                var (_, vipActive, vipSaved) = await PlugInSettings.ReadStoredAsync<VipConfiguration>(
                    persistence,
                    typeof(VipPlugIn),
                    cancellationToken).ConfigureAwait(false);
                var vipConfig = vipSaved ?? new VipConfiguration();

                var shopState = new ConfigHelperPresetService.ShopVipState
                {
                    CashShopConfiguration = gameConfig?.CashShopConfiguration,
                    VipConfiguration = vipConfig,
                };
                var shopResult = ConfigHelperPresetService.ApplyShopVipTuning(shopState, shopPreset.Options, isVi);
                if (!shopResult.Success)
                {
                    errors.Add(shopResult.ErrorMessage ?? L(isVi, "Failed to apply shop preset.", "Không áp dụng được gói cửa hàng."));
                    return errors;
                }

                if (pluginOps is not null)
                {
                    await PlugInSettingsEdit.Of(typeof(VipPlugIn), vipSaved, vipActive)
                        .SaveAsync(persistence, pluginOps, vipConfig, vipActive).ConfigureAwait(false);
                }
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (hasSeason && this._services.GetService<WorldRegistryService>() is { } worldRegistry)
        {
            if (worldRegistry.GetWorlds().Count == 0)
            {
                worldRegistry.EnsureDefaultWorld([]);
            }

            var worlds = worldRegistry.GetWorlds();
            var defaultWorld = worlds.FirstOrDefault(w => w.IsDefault)
                ?? worlds.FirstOrDefault(w => string.Equals(w.WorldId, "main", StringComparison.OrdinalIgnoreCase))
                ?? worlds[0];
            defaultWorld.Season = MapToWorldSeason(canonicalSeason);
            worldRegistry.UpsertWorld(defaultWorld);
        }

        var checklist = this.LoadChecklist();
        if (hasSeason)
        {
            checklist.ClassicSelected = isClassic;
            this.SaveChecklist(checklist);
        }

        if (this.ResolveSharedChecklistPath() is { } path)
        {
            var draft = this.LoadPresetChecklist();
            if (hasSeason)
            {
                draft.DefaultSeason = canonicalSeason;
            }

            this.WriteSharedPresetFields(path, checklist, draft, progressionPreset?.Id, shopPreset?.Id);
        }

        return [];
    }

    private static WorldSeason MapToWorldSeason(string canonicalSeason) => canonicalSeason switch
    {
        HnmoSeasonInstance.SeasonNine => WorldSeason.Season9,
        HnmoSeasonInstance.Arena => WorldSeason.Arena,
        HnmoSeasonInstance.Classic => WorldSeason.Classic,
        _ => WorldSeason.Season6,
    };

    /// <summary>
    /// Creates an isolated <see cref="SetupWizardPresetSession"/> backed by the current
    /// persisted state so preset edits, undo baseline snapshots, and Back/draft cancellation
    /// never mutate <c>host-setup-checklist.json</c> until <see cref="SetupWizardPresetSession.Save"/> succeeds.
    /// </summary>
    /// <returns>A new isolated preset session.</returns>
    public SetupWizardPresetSession CreatePresetSession() => new(this, this.LoadPresetChecklist());

    private void WriteSharedPresetFields(
        string path,
        SetupWizardChecklistState checklist,
        SetupWizardPresetDraft draft,
        string? progressionPresetId = null,
        string? shopVipPresetId = null)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            JsonObject root;
            if (File.Exists(path))
            {
                root = RetryWhileHeld(() => JsonNode.Parse(File.ReadAllText(path))) as JsonObject
                    ?? (JsonObject)JsonSerializer.SerializeToNode(checklist)!;
            }
            else
            {
                root = (JsonObject)JsonSerializer.SerializeToNode(checklist)!;
            }

            root["authMode"] = draft.AuthMode;
            root["presetId"] = draft.PresetId;
            root["shopPreset"] = draft.ShopPreset;
            root["serverName"] = draft.ServerName;
            root["defaultSeason"] = draft.DefaultSeason;
            root["autoPlayEnabled"] = draft.AutoPlayEnabled;
            if (!string.IsNullOrWhiteSpace(progressionPresetId))
            {
                root["progressionPresetId"] = progressionPresetId;
            }

            if (!string.IsNullOrWhiteSpace(shopVipPresetId))
            {
                root["shopVipPresetId"] = shopVipPresetId;
            }

            File.WriteAllText(temporary, root.ToJsonString());
            RetryWhileHeld(() =>
            {
                File.Move(temporary, path, overwrite: true);
                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            this._logger.LogWarning(ex, "Couldn't save preset fields to host-setup-checklist.json.");
            try
            {
                File.Delete(temporary);
            }
            catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
            {
                // Leftover temp file cleanup best-effort.
            }
        }
    }

    private static string SerializeStatePreservingPresetFields(string path, SetupWizardChecklistState state)
    {
        var stateNode = JsonSerializer.SerializeToNode(state) as JsonObject;
        if (stateNode is null || !File.Exists(path))
        {
            return JsonSerializer.Serialize(state);
        }

        try
        {
            if (RetryWhileHeld(() => JsonNode.Parse(File.ReadAllText(path))) is JsonObject existing)
            {
                foreach (var key in PresetChecklistJsonKeys)
                {
                    if (existing.TryGetPropertyValue(key, out var value) && value is not null)
                    {
                        stateNode[key] = value.DeepClone();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // If existing file is unreadable/damaged, WriteSharedChecklist handles backup and fresh write.
        }

        return stateNode.ToJsonString();
    }
}

/// <summary>Deterministic gameplay rate and starting settings for a difficulty preset.</summary>
/// <param name="PresetId">Canonical preset identifier (<c>easy</c>, <c>medium</c>, or <c>hard</c>).</param>
/// <param name="ExperienceMultiplier">Experience rate multiplier.</param>
/// <param name="DropRateMultiplier">Item drop rate multiplier.</param>
/// <param name="ZenDropMultiplier">Zen drop multiplier.</param>
/// <param name="ResetLevel">Required reset level.</param>
/// <param name="StartingCoins">Starting coins granted to new accounts.</param>
public sealed record SetupWizardDifficultySettings(
    string PresetId,
    double ExperienceMultiplier,
    double DropRateMultiplier,
    double ZenDropMultiplier,
    int ResetLevel,
    int StartingCoins);

/// <summary>1-click difficulty presets (<c>easy</c>, <c>medium</c>, <c>hard</c>).</summary>
public static class SetupWizardDifficultyPresets
{
    /// <summary>Easy / fast-progression preset.</summary>
    public const string Easy = "easy";

    /// <summary>Balanced medium progression preset.</summary>
    public const string Medium = "medium";

    /// <summary>Hard / low-rate classic progression preset.</summary>
    public const string Hard = "hard";

    private static readonly Dictionary<string, SetupWizardDifficultySettings> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        [Easy] = new(Easy, ExperienceMultiplier: 50.0, DropRateMultiplier: 3.0, ZenDropMultiplier: 3.0, ResetLevel: 300, StartingCoins: 5000),
        [Medium] = new(Medium, ExperienceMultiplier: 15.0, DropRateMultiplier: 1.5, ZenDropMultiplier: 1.5, ResetLevel: 350, StartingCoins: 1000),
        [Hard] = new(Hard, ExperienceMultiplier: 3.0, DropRateMultiplier: 1.0, ZenDropMultiplier: 1.0, ResetLevel: 400, StartingCoins: 0),
    };

    /// <summary>Gets all supported difficulty preset identifiers.</summary>
    public static IReadOnlyList<string> All { get; } = [Easy, Medium, Hard];

    /// <summary>Looks up deterministic settings for <paramref name="presetId"/>.</summary>
    /// <param name="presetId">The difficulty preset identifier.</param>
    /// <param name="settings">When this method returns <see langword="true"/>, the matching settings.</param>
    /// <returns><see langword="true"/> when <paramref name="presetId"/> is recognized; otherwise <see langword="false"/>.</returns>
    public static bool TryGetSettings(string? presetId, out SetupWizardDifficultySettings settings)
    {
        if (!string.IsNullOrWhiteSpace(presetId) && Catalog.TryGetValue(presetId.Trim(), out var found))
        {
            settings = found;
            return true;
        }

        settings = null!;
        return false;
    }

    /// <summary>Applies <paramref name="presetId"/> deterministically to <paramref name="draft"/>.</summary>
    /// <param name="draft">The draft to update.</param>
    /// <param name="presetId">The difficulty preset identifier.</param>
    /// <returns><see langword="true"/> if applied; <see langword="false"/> if <paramref name="presetId"/> is unknown.</returns>
    public static bool ApplyTo(SetupWizardPresetDraft draft, string? presetId)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!TryGetSettings(presetId, out var settings))
        {
            return false;
        }

        draft.PresetId = settings.PresetId;
        draft.ExperienceMultiplier = settings.ExperienceMultiplier;
        draft.DropRateMultiplier = settings.DropRateMultiplier;
        draft.ZenDropMultiplier = settings.ZenDropMultiplier;
        draft.ResetLevel = settings.ResetLevel;
        draft.StartingCoins = settings.StartingCoins;
        return true;
    }
}

/// <summary>Deterministic NPC shop settings for a shop preset.</summary>
/// <param name="ShopPresetId">Canonical shop preset identifier (<c>original_plus0</c>, <c>balanced_shop</c>, or <c>custom</c>).</param>
/// <param name="MaxShopItemLevel">Maximum item upgrade level sold in NPC shops.</param>
/// <param name="ExcellentItemsInShops">Whether excellent items appear in NPC shops.</param>
/// <param name="StarterBoxesInShops">Whether starter boxes appear in NPC shops.</param>
/// <param name="JewelsInShops">Whether jewels appear in NPC shops.</param>
/// <param name="ShopPriceMultiplier">NPC shop Zen price multiplier.</param>
public sealed record SetupWizardShopSettings(
    string ShopPresetId,
    int MaxShopItemLevel,
    bool ExcellentItemsInShops,
    bool StarterBoxesInShops,
    bool JewelsInShops,
    double ShopPriceMultiplier);

/// <summary>1-click NPC shop presets (<c>original_plus0</c>, <c>balanced_shop</c>, <c>custom</c>).</summary>
public static class SetupWizardShopPresets
{
    /// <summary>Original +0 gear only shop preset.</summary>
    public const string OriginalPlus0 = "original_plus0";

    /// <summary>Balanced starter shop preset.</summary>
    public const string BalancedShop = "balanced_shop";

    /// <summary>Custom shop configuration preset.</summary>
    public const string Custom = "custom";

    private static readonly Dictionary<string, SetupWizardShopSettings> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        [OriginalPlus0] = new(OriginalPlus0, MaxShopItemLevel: 0, ExcellentItemsInShops: false, StarterBoxesInShops: false, JewelsInShops: false, ShopPriceMultiplier: 1.0),
        [BalancedShop] = new(BalancedShop, MaxShopItemLevel: 3, ExcellentItemsInShops: false, StarterBoxesInShops: true, JewelsInShops: false, ShopPriceMultiplier: 1.0),
        [Custom] = new(Custom, MaxShopItemLevel: 4, ExcellentItemsInShops: false, StarterBoxesInShops: true, JewelsInShops: true, ShopPriceMultiplier: 1.0),
    };

    /// <summary>Gets all supported shop preset identifiers.</summary>
    public static IReadOnlyList<string> All { get; } = [OriginalPlus0, BalancedShop, Custom];

    /// <summary>Looks up deterministic settings for <paramref name="shopPresetId"/>.</summary>
    /// <param name="shopPresetId">The shop preset identifier.</param>
    /// <param name="settings">When this method returns <see langword="true"/>, the matching settings.</param>
    /// <returns><see langword="true"/> when <paramref name="shopPresetId"/> is recognized; otherwise <see langword="false"/>.</returns>
    public static bool TryGetSettings(string? shopPresetId, out SetupWizardShopSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(shopPresetId) && Catalog.TryGetValue(shopPresetId.Trim(), out var found))
        {
            settings = found;
            return true;
        }

        settings = null!;
        return false;
    }

    /// <summary>Applies <paramref name="shopPresetId"/> deterministically to <paramref name="draft"/>.</summary>
    /// <param name="draft">The draft to update.</param>
    /// <param name="shopPresetId">The shop preset identifier.</param>
    /// <returns><see langword="true"/> if applied; <see langword="false"/> if <paramref name="shopPresetId"/> is unknown.</returns>
    public static bool ApplyTo(SetupWizardPresetDraft draft, string? shopPresetId)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!TryGetSettings(shopPresetId, out var settings))
        {
            return false;
        }

        draft.ShopPreset = settings.ShopPresetId;
        draft.MaxShopItemLevel = settings.MaxShopItemLevel;
        draft.ExcellentItemsInShops = settings.ExcellentItemsInShops;
        draft.StarterBoxesInShops = settings.StarterBoxesInShops;
        draft.JewelsInShops = settings.JewelsInShops;
        draft.ShopPriceMultiplier = settings.ShopPriceMultiplier;
        return true;
    }
}

/// <summary>Isolated draft state for the setup wizard preset/season/config flow.</summary>
public sealed class SetupWizardPresetDraft
{
    /// <summary>Gets or sets the authentication mode (<c>local</c> or <c>hub</c>).</summary>
    public string AuthMode { get; set; } = "local";

    /// <summary>Gets or sets the selected difficulty preset identifier.</summary>
    public string PresetId { get; set; } = SetupWizardDifficultyPresets.Medium;

    /// <summary>Gets or sets the selected shop preset identifier.</summary>
    public string ShopPreset { get; set; } = SetupWizardShopPresets.OriginalPlus0;

    /// <summary>Gets or sets the custom server name.</summary>
    public string ServerName { get; set; } = string.Empty;

    /// <summary>Gets or sets the default season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public string DefaultSeason { get; set; } = HnmoSeasonInstance.SeasonSix;

    /// <summary>Gets or sets a value indicating whether AutoPlay is enabled.</summary>
    public bool AutoPlayEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether AutoPlay is locked OFF (true for <c>classic</c>).</summary>
    public bool AutoPlayLockedOff { get; set; }

    /// <summary>Gets or sets the experience rate multiplier.</summary>
    public double ExperienceMultiplier { get; set; } = 15.0;

    /// <summary>Gets or sets the item drop rate multiplier.</summary>
    public double DropRateMultiplier { get; set; } = 1.5;

    /// <summary>Gets or sets the Zen drop multiplier.</summary>
    public double ZenDropMultiplier { get; set; } = 1.5;

    /// <summary>Gets or sets the required reset level.</summary>
    public int ResetLevel { get; set; } = 350;

    /// <summary>Gets or sets the starting coins.</summary>
    public int StartingCoins { get; set; } = 1000;

    /// <summary>Gets or sets the maximum item level sold in NPC shops.</summary>
    public int MaxShopItemLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether excellent items are sold in NPC shops.</summary>
    public bool ExcellentItemsInShops { get; set; }

    /// <summary>Gets or sets a value indicating whether starter boxes are sold in NPC shops.</summary>
    public bool StarterBoxesInShops { get; set; }

    /// <summary>Gets or sets a value indicating whether jewels are sold in NPC shops.</summary>
    public bool JewelsInShops { get; set; }

    /// <summary>Gets or sets the NPC shop price multiplier.</summary>
    public double ShopPriceMultiplier { get; set; } = 1.0;

    /// <summary>Creates a default preset draft with <c>medium</c> difficulty and <c>original_plus0</c> shop.</summary>
    /// <returns>A new default <see cref="SetupWizardPresetDraft"/>.</returns>
    public static SetupWizardPresetDraft CreateDefault()
    {
        var draft = new SetupWizardPresetDraft();
        SetupWizardDifficultyPresets.ApplyTo(draft, SetupWizardDifficultyPresets.Medium);
        SetupWizardShopPresets.ApplyTo(draft, SetupWizardShopPresets.OriginalPlus0);
        return draft;
    }

    /// <summary>Creates an independent deep copy of this draft.</summary>
    /// <returns>A cloned <see cref="SetupWizardPresetDraft"/>.</returns>
    public SetupWizardPresetDraft Clone() => new()
    {
        AuthMode = this.AuthMode,
        PresetId = this.PresetId,
        ShopPreset = this.ShopPreset,
        ServerName = this.ServerName,
        DefaultSeason = this.DefaultSeason,
        AutoPlayEnabled = this.AutoPlayEnabled,
        AutoPlayLockedOff = this.AutoPlayLockedOff,
        ExperienceMultiplier = this.ExperienceMultiplier,
        DropRateMultiplier = this.DropRateMultiplier,
        ZenDropMultiplier = this.ZenDropMultiplier,
        ResetLevel = this.ResetLevel,
        StartingCoins = this.StartingCoins,
        MaxShopItemLevel = this.MaxShopItemLevel,
        ExcellentItemsInShops = this.ExcellentItemsInShops,
        StarterBoxesInShops = this.StarterBoxesInShops,
        JewelsInShops = this.JewelsInShops,
        ShopPriceMultiplier = this.ShopPriceMultiplier,
    };
}

/// <summary>
/// Manages an isolated setup wizard preset draft, undo baseline snapshot, and Back/revert
/// behavior without mutating persisted <c>host-setup-checklist.json</c> until <see cref="Save"/> succeeds.
/// </summary>
public sealed class SetupWizardPresetSession
{
    private readonly SetupWizardService _service;
    private SetupWizardPresetDraft _persistedBaseline;
    private SetupWizardPresetDraft? _undoBaseline;

    internal SetupWizardPresetSession(SetupWizardService service, SetupWizardPresetDraft initialPersisted)
    {
        this._service = service ?? throw new ArgumentNullException(nameof(service));
        this._persistedBaseline = (initialPersisted ?? throw new ArgumentNullException(nameof(initialPersisted))).Clone();
        this.Draft = this._persistedBaseline.Clone();
    }

    /// <summary>Gets the editable working draft (isolated from persisted state until <see cref="Save"/>).</summary>
    public SetupWizardPresetDraft Draft { get; private set; }

    /// <summary>Gets a clone of the last persisted baseline.</summary>
    public SetupWizardPresetDraft PersistedBaseline => this._persistedBaseline.Clone();

    /// <summary>Gets a value indicating whether an undo baseline snapshot is available.</summary>
    public bool CanUndo => this._undoBaseline is not null;

    /// <summary>Captures a baseline snapshot and applies a 1-click difficulty preset to <see cref="Draft"/>.</summary>
    /// <param name="presetId">The difficulty preset (<c>easy</c>, <c>medium</c>, or <c>hard</c>).</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when applied.</returns>
    public IReadOnlyList<string> ApplyDifficultyPreset(string presetId, bool isVi = false)
    {
        if (!SetupWizardDifficultyPresets.TryGetSettings(presetId, out _))
        {
            return
            [
                isVi
                    ? "Gói độ khó không hợp lệ (chỉ hỗ trợ easy, medium hoặc hard)."
                    : "Invalid difficulty preset (supported: easy, medium, hard).",
            ];
        }

        this._undoBaseline = this.Draft.Clone();
        SetupWizardDifficultyPresets.ApplyTo(this.Draft, presetId);
        return [];
    }

    /// <summary>Captures a baseline snapshot and applies a 1-click shop preset to <see cref="Draft"/>.</summary>
    /// <param name="shopPresetId">The shop preset (<c>original_plus0</c>, <c>balanced_shop</c>, or <c>custom</c>).</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when applied.</returns>
    public IReadOnlyList<string> ApplyShopPreset(string shopPresetId, bool isVi = false)
    {
        if (!SetupWizardShopPresets.TryGetSettings(shopPresetId, out _))
        {
            return
            [
                isVi
                    ? "Gói cửa hàng không hợp lệ (chỉ hỗ trợ original_plus0, balanced_shop hoặc custom)."
                    : "Invalid shop preset (supported: original_plus0, balanced_shop, custom).",
            ];
        }

        this._undoBaseline = this.Draft.Clone();
        SetupWizardShopPresets.ApplyTo(this.Draft, shopPresetId);
        return [];
    }

    /// <summary>Captures a baseline snapshot and applies both difficulty and shop presets atomically to <see cref="Draft"/>.</summary>
    /// <param name="difficultyPresetId">The difficulty preset identifier.</param>
    /// <param name="shopPresetId">The shop preset identifier.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when applied.</returns>
    public IReadOnlyList<string> ApplyPresets(string difficultyPresetId, string shopPresetId, bool isVi = false)
    {
        var errors = new List<string>();
        if (!SetupWizardDifficultyPresets.TryGetSettings(difficultyPresetId, out _))
        {
            errors.Add(isVi
                ? "Gói độ khó không hợp lệ (chỉ hỗ trợ easy, medium hoặc hard)."
                : "Invalid difficulty preset (supported: easy, medium, hard).");
        }

        if (!SetupWizardShopPresets.TryGetSettings(shopPresetId, out _))
        {
            errors.Add(isVi
                ? "Gói cửa hàng không hợp lệ (chỉ hỗ trợ original_plus0, balanced_shop hoặc custom)."
                : "Invalid shop preset (supported: original_plus0, balanced_shop, custom).");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        this._undoBaseline = this.Draft.Clone();
        SetupWizardDifficultyPresets.ApplyTo(this.Draft, difficultyPresetId);
        SetupWizardShopPresets.ApplyTo(this.Draft, shopPresetId);
        return [];
    }

    /// <summary>Restores <see cref="Draft"/> from the baseline snapshot captured before the last preset apply.</summary>
    /// <returns><see langword="true"/> when a baseline snapshot was restored; otherwise <see langword="false"/>.</returns>
    public bool UndoLastPresetApply()
    {
        if (this._undoBaseline is null)
        {
            return false;
        }

        this.Draft = this._undoBaseline.Clone();
        this._undoBaseline = null;
        return true;
    }

    /// <summary>Reverts all uncommitted draft changes back to <see cref="PersistedBaseline"/> (for Back/Cancel).</summary>
    public void RevertDraft()
    {
        this.Draft = this._persistedBaseline.Clone();
        this._undoBaseline = null;
    }

    /// <summary>
    /// Updates <see cref="Draft"/>'s selected season and enforces the Classic AutoPlay=OFF lock.
    /// Does not mutate persisted state.
    /// </summary>
    /// <param name="seasonKey">The season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="requestedAutoPlay">Optional requested AutoPlay flag.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors (e.g. attempting to enable AutoPlay on Classic), or empty when valid.</returns>
    public IReadOnlyList<string> SelectSeason(string seasonKey, bool? requestedAutoPlay = null, bool isVi = false)
    {
        if (!HnmoSeasonInstance.TryParse(seasonKey, out var canonical))
        {
            return
            [
                isVi
                    ? "Season không hợp lệ (chỉ hỗ trợ s6, s9, arena hoặc classic)."
                    : "Invalid season key (supported: s6, s9, arena, classic).",
            ];
        }

        var desiredAutoPlay = requestedAutoPlay ?? this.Draft.AutoPlayEnabled;
        var errors = SetupWizardSeasonsAdapter.ValidateAutoPlaySelection(canonical, desiredAutoPlay, isVi);
        var policy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy(canonical, desiredAutoPlay);

        this.Draft.DefaultSeason = policy.SeasonKey;
        this.Draft.AutoPlayEnabled = policy.AutoPlayEnabled;
        this.Draft.AutoPlayLockedOff = policy.AutoPlayLockedOff;
        return errors;
    }

    /// <summary>
    /// Validates <see cref="Draft"/> and persists it to <c>host-setup-checklist.json</c>.
    /// When validation fails, persisted state remains untouched.
    /// </summary>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    public IReadOnlyList<string> Save(bool isVi = false)
    {
        var errors = this._service.SavePresetChecklist(this.Draft, isVi);
        if (errors.Count == 0)
        {
            this._persistedBaseline = this.Draft.Clone();
            this._undoBaseline = null;
        }

        return errors;
    }
}
