// <copyright file="SeasonsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified Admin Panel page for inspecting and enabling Season 6.3, Season 9, and Arena.
/// </summary>
public partial class SeasonsPage : IDisposable
{
    private sealed record RealmLiveStatus(string Season, string State, int? ElapsedSeconds, bool FirstStartNote, string? DownReason, string? LastError);

    private HostSettings? _settings;
    private HostSettings? _initialSettingsSnapshot;
    private IReadOnlyList<SeasonPanel> _panels = [];
    private Dictionary<string, RealmLiveStatus> _realmStatuses = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _errors = [];
    private string? _statusMessage;
    private bool _initialSeasonSix;
    private bool _initialSeasonNine;
    private bool _initialArena;
    private bool _initialClassic;
    private bool _needsRestart;
    private bool _confirmRestart;
    private bool _arenaAutoDisabledNotice;
    private CancellationTokenSource? _pollCts;
    private string _currentPanel = HnmoSeasonInstance.Current;
    private HnmoHostMode _hostMode = HnmoHostMode.AllInOne;
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = default!;

    [Inject]
    private IServerRestartService RestartService { get; set; } = default!;

    [Inject]
    private IHttpContextAccessor HttpContextAccessor { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    private bool IsHostComputer { get; set; }

    private bool SeasonNineDataAvailable { get; set; } = true;

    private bool IsSharedHostPanel => this._hostMode == HnmoHostMode.Shared;

    private bool IsStandaloneRealmPanel => this._hostMode == HnmoHostMode.Realm;

    private string SharedHostSeasonsUrl
    {
        get
        {
            var settings = this._settings ?? new HostSettings();
            var effectiveSettings = settings.StandaloneSharedHostMode
                ? settings
                : new HostSettings
                {
                    AdminPort = settings.AdminPort,
                    StandaloneSharedHostMode = true,
                };
            var (scheme, host) = this.ResolveSchemeAndHost();
            return SeasonPanels.SharedHostSettingsUrl(this._currentPanel, effectiveSettings, scheme, host, "seasons");
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this.SeasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0";
        this._hubLinkStatus = this.ServiceProvider.GetService<ISeasonAdmissionService>()?.GetLinkStatus()
            ?? this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
            ?? (this.SettingsService.IsHubAccountLinked()
                ? new HostHubLinkStatus(true, null, null, [], null, "Linked")
                : new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
        this._settings = this.SettingsService.Load();
        if (this._settings is null)
        {
            return;
        }

        this._initialSeasonSix = this._settings.SeasonSixEnabled;
        this._initialSeasonNine = this._settings.SeasonNineEnabled;
        this._initialArena = this._settings.ArenaEnabled;
        this._initialClassic = this._settings.ClassicEnabled;
        this._arenaAutoDisabledNotice = this._settings.ArenaAutoDisabledOnLoad
            || HostSettingsStore.HasPendingArenaAutoDisableNotice(this.SettingsService.SettingsFilePath);
        this._initialSettingsSnapshot = CloneSeasonSettingsSnapshot(this._settings);
        this.ResolveCurrentPanelAndMode();
        this.RefreshPanels();
        if (this.IsHostComputer)
        {
            await this.FetchRealmStatusesAsync().ConfigureAwait(true);
            this.EnsurePollingIfStarting();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._pollCts?.Cancel();
        this._pollCts?.Dispose();
    }


    private static HostSettings CloneSeasonSettingsSnapshot(HostSettings source) =>
        source.CloneAdmissionSnapshot();

    private bool IsSeasonSwitchDisabledByHubLimit(string season)
    {
        if (this._settings is null || this._hubLinkStatus.IsLinked)
        {
            return false;
        }

        if (this._settings.GrandfatheredMultiSeason
            && this._settings.VerifiedGrandfatheredSeasons is { Count: > 1 } verified)
        {
            return !verified.Contains(season) && !HnmoSeasonInstance.IsEnabled(this._settings, season);
        }

        if (season == HnmoSeasonInstance.Arena)
        {
            return !this._settings.ArenaEnabled;
        }

        return !HnmoSeasonInstance.IsEnabled(this._settings, season)
            && HnmoSeasonInstance.EnabledPlayableSeasons(this._settings).Count >= SeasonAdmissionRules.UnlinkedMaxSeasons;
    }

    private string SeasonSwitchTitle(string season) =>
        !this.IsSeasonSwitchDisabledByHubLimit(season)
            ? Resources.SeasonsEnableLabel
            : season == HnmoSeasonInstance.Arena
                ? Resources.SeasonsHubLimitArenaHint
                : Resources.SeasonsHubLimitToggleHint;

    private static string FormatDownReason(string downReason) =>
        string.Equals(downReason, SeasonAdmissionRules.HubLinkRequiredDownReason, StringComparison.OrdinalIgnoreCase)
            ? Resources.SeasonsHubLimitToggleHint
            : downReason;

    private void OnSeasonSixToggled(bool value)
    {
        if (this._settings is null)
        {
            return;
        }

        this._settings.SeasonSixEnabled = value;
        this.ValidateSeasonSelection();
    }

    private void OnSeasonNineToggled(bool value)
    {
        if (this._settings is null)
        {
            return;
        }

        this._settings.SeasonNineEnabled = value;
        this.ValidateSeasonSelection();
    }

    private void OnArenaToggled(bool value)
    {
        if (this._settings is null)
        {
            return;
        }

        this._settings.ArenaEnabled = value;
        this.ValidateSeasonSelection();
    }

    private void OnClassicToggled(bool value)
    {
        if (this._settings is null)
        {
            return;
        }

        this._settings.ClassicEnabled = value;
        this.ValidateSeasonSelection();
    }

    private string StartingRealmBannerText()
    {
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var startingNames = this._realmStatuses.Values
            .Where(r => r.State is "starting" or "restarting")
            .Select(r => r.Season.ToLowerInvariant() switch
            {
                HnmoSeasonInstance.Classic => isVi ? "Cổ điển 0.97d" : "Classic 0.97d",
                HnmoSeasonInstance.SeasonNine => "Season 9",
                HnmoSeasonInstance.Arena => isVi ? "Đấu trường (Arena)" : "Arena",
                _ => "Season 6.3",
            })
            .Distinct()
            .ToArray();

        var joined = string.Join(", ", startingNames);
        return isVi
            ? $"Đang khởi động {joined} — các realm đang chạy vẫn hoạt động bình thường. Lần khởi động đầu tiên mất vài phút."
            : $"Starting {joined} — other running realms stay up. First-time realm initialization may take a few minutes.";
    }
    private void ValidateSeasonSelection()
    {
        if (this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        foreach (var issue in HostSettingsValidator.ValidateRealmCombination(this._settings, isHubLinked: this._hubLinkStatus.IsLinked))
        {
            this._errors.Add(isVi ? issue.MessageVi : issue.MessageEn);
        }
    }

    private string FormatPorts(int connectPort, int adminPort) =>
        string.Format(CultureInfo.CurrentUICulture, Resources.SeasonsPortsSummary, connectPort, adminPort);

    private void RefreshPanels()
    {
        if (this._settings is null)
        {
            return;
        }

        this._panels = SeasonPanels.ForRequest(this._currentPanel, this._settings, this.Navigation.BaseUri, this.Navigation.Uri);
    }

    private string RealmDatabaseLabel(string season)
    {
        var baseDb = string.IsNullOrWhiteSpace(this._settings?.DatabaseName) ? "hnmo" : this._settings.DatabaseName;
        return HnmoSeasonInstance.ResolveRealmDatabaseName(season, baseDb, standaloneSharedHost: this._settings?.StandaloneSharedHostMode == true);
    }

    private (string Scheme, string Host) ResolveSchemeAndHost()
    {
        if (Uri.TryCreate(this.Navigation.Uri, UriKind.Absolute, out var uri))
        {
            return (uri.Scheme, uri.Host);
        }

        return ("http", "127.0.0.1");
    }

    private void ResolveCurrentPanelAndMode()
    {
        var explicitSeason = this.ServiceProvider.GetService<AdminPanelSeason>()?.Season;
        var cliOrEnvMode = SafeResolveHostMode();
        var standalone = this._settings?.StandaloneSharedHostMode == true;

        if (!string.IsNullOrWhiteSpace(explicitSeason))
        {
            if (string.Equals(explicitSeason, "shared", StringComparison.OrdinalIgnoreCase))
            {
                this._currentPanel = "shared";
                this._hostMode = HnmoHostMode.Shared;
                return;
            }

            this._currentPanel = explicitSeason;
            this._hostMode = cliOrEnvMode == HnmoHostMode.Realm || standalone
                ? HnmoHostMode.Realm
                : HnmoHostMode.AllInOne;
            return;
        }

        if (cliOrEnvMode == HnmoHostMode.Shared)
        {
            this._currentPanel = "shared";
            this._hostMode = HnmoHostMode.Shared;
            return;
        }

        this._currentPanel = HnmoSeasonInstance.Current;
        this._hostMode = cliOrEnvMode == HnmoHostMode.Realm || standalone
            ? HnmoHostMode.Realm
            : HnmoHostMode.AllInOne;
    }

    private static HnmoHostMode SafeResolveHostMode()
    {
        try
        {
            return HnmoHostModeParser.Resolve(Environment.GetCommandLineArgs());
        }
        catch (ArgumentException)
        {
            return HnmoHostMode.AllInOne;
        }
    }

    private static string FormatRealmDisplayName(string season) => season.Trim().ToLowerInvariant() switch
    {
        "shared" => L("Shared Host", "Máy chủ dùng chung"),
        HnmoSeasonInstance.SeasonSix => "Season 6.3",
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => "Arena",
        HnmoSeasonInstance.Classic => "Classic 0.97d",
        _ => season.ToUpperInvariant(),
    };

    private async Task SaveAsync()
    {
        if (!this.IsHostComputer || this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        if (this._settings.SeasonNineEnabled && !this.SeasonNineDataAvailable)
        {
            this._errors.Add(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                ? "Gói dữ liệu Season 9 (Data_S9) chưa có trong bản cài đặt này nên không thể bật Season 9."
                : "The Season 9 data pack (Data_S9) is not included in this installation, so Season 9 cannot be enabled.");
            return;
        }

        var admissionService = this.ServiceProvider.GetService<ISeasonAdmissionService>()
            ?? new HNMO.Integrity.SeasonAdmissionService(
                System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(this.SettingsService.SettingsFilePath)) ?? ".",
                linkStatusReader: () => this._hubLinkStatus);
        var runningRealms = this._realmStatuses.Values
            .Where(r => r.State is "ready" or "starting" or "restarting")
            .Select(r => r.Season)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var admission = admissionService.EvaluateSave(this._settings, this._initialSettingsSnapshot, runningRealms);
        if (!admission.Allowed)
        {
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            this._errors.Add(isVi ? admission.ReasonVi : admission.ReasonEn);
            return;
        }

        var bound = new HashSet<int>
        {
            this._settings.WebPort,
            this._settings.AdminPort,
            this._settings.ConnectServerPort,
            this._settings.DatabasePort,
        };
        var validationErrors = this.SettingsService.Validate(this._settings, bound);
        if (validationErrors.Count > 0)
        {
            this._errors.AddRange(validationErrors);
            return;
        }

        var previousDiskSettings = this.SettingsService.Load();
        await this.SettingsService.SaveAsync(this._settings, newDatabasePassword: null).ConfigureAwait(false);
        var seasonsChanged = this._settings.SeasonSixEnabled != this._initialSeasonSix
            || this._settings.SeasonNineEnabled != this._initialSeasonNine
            || this._settings.ArenaEnabled != this._initialArena
            || this._settings.ClassicEnabled != this._initialClassic;
        var syncedWithLauncher = false;
        if (seasonsChanged
            && int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            && launcherPort is >= 1 and <= 65535)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/seasons/sync");
                if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
                {
                    req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                syncedWithLauncher = resp.IsSuccessStatusCode;
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var refusal = TryExtractLauncherError(body)
                        ?? L("Could not sync realm settings with the launcher.", "Không thể đồng bộ cài đặt realm với trình khởi chạy.");
                    this._errors.Add(refusal);
                    await this.SettingsService.SaveAsync(previousDiskSettings, newDatabasePassword: null).ConfigureAwait(false);
                }
            }
            catch
            {
                // Fall back to restart notice if launcher isn't reachable.
            }
        }

        if (syncedWithLauncher)
        {
            this._initialSeasonSix = this._settings.SeasonSixEnabled;
            this._initialSeasonNine = this._settings.SeasonNineEnabled;
            this._initialArena = this._settings.ArenaEnabled;
            this._initialClassic = this._settings.ClassicEnabled;
        }

        if (this._errors.Count == 0)
        {
            this._initialSettingsSnapshot = CloneSeasonSettingsSnapshot(this._settings);
            this._needsRestart = seasonsChanged && !syncedWithLauncher;
            this._settings.ArenaAutoDisabledOnLoad = false;
            this._arenaAutoDisabledNotice = false;
            this._statusMessage = Resources.SeasonsSaved;
            this.RefreshPanels();
        }
        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
        this.EnsurePollingIfStarting();
    }

    private async Task RestartRealmAsync(string season)
    {
        if (string.Equals(season, "shared", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!this.IsHostComputer
            || !int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var displayName = FormatRealmDisplayName(season);

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/realms/{Uri.EscapeDataString(season)}/restart");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            string? opState = null;
            string? opId = null;
            string? opError = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    opState = (doc.RootElement.TryGetProperty("state", out var st) ? st.GetString() : null)
                        ?? (doc.RootElement.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : null);
                    opId = doc.RootElement.TryGetProperty("operationId", out var idEl) ? idEl.GetString() : null;
                    opError = (doc.RootElement.TryGetProperty("error", out var errEl) ? errEl.GetString() : null)
                        ?? TryExtractLocalizedError(text, isVi);
                }
                catch (JsonException)
                {
                }
            }

            if (!resp.IsSuccessStatusCode || string.Equals(opState, "failed", StringComparison.OrdinalIgnoreCase))
            {
                this._statusMessage = null;
                this._errors.Add(TryExtractLauncherError(text) ?? opError ?? (isVi ? $"Khởi động lại {displayName} thất bại." : $"Restarting {displayName} failed."));
                await this.FetchRealmStatusesAsync().ConfigureAwait(true);
            }
            else if ((resp.StatusCode == System.Net.HttpStatusCode.Accepted || string.Equals(opState, "accepted", StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrEmpty(opId))
            {
                this._errors.Clear();
                this._statusMessage = isVi
                    ? $"Đang khởi động lại {displayName} (các realm khác vẫn chạy bình thường)."
                    : $"Restarting {displayName} (other running realms stay up).";
                await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                this.EnsurePollingIfStarting();
                _ = this.PollRealmOperationAsync(launcherPort, season, displayName, opId, isVi);
            }
            else
            {
                this._errors.Clear();
                this._statusMessage = isVi
                    ? $"Đã khởi động lại {displayName} xong (các realm khác vẫn chạy bình thường)."
                    : $"Restarted {displayName} cleanly (other running realms stayed up).";
                await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                this.EnsurePollingIfStarting();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._statusMessage = null;
            this._errors.Add(isVi
                ? $"Không kết nối được trình khởi chạy để khởi động lại {displayName} ({ex.Message})."
                : $"Could not reach launcher to restart {displayName} ({ex.Message}).");
        }
    }

    private async Task PollRealmOperationAsync(int launcherPort, string season, string displayName, string operationId, bool isVi)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(500).ConfigureAwait(false);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{launcherPort}/api/control/operations/{Uri.EscapeDataString(operationId)}");
                if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
                {
                    req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    break;
                }

                var opText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(opText);
                var st = (doc.RootElement.TryGetProperty("state", out var stEl) ? stEl.GetString() : null)
                    ?? (doc.RootElement.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : null);
                if (string.Equals(st, "done", StringComparison.OrdinalIgnoreCase))
                {
                    await this.InvokeAsync(async () =>
                    {
                        this._statusMessage = isVi ? $"{displayName} đã khởi động lại xong." : $"{displayName} restarted.";
                        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                        this.StateHasChanged();
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(st, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    var err = (doc.RootElement.TryGetProperty("error", out var errEl) ? errEl.GetString() : null)
                        ?? TryExtractLocalizedError(opText, isVi);
                    await this.InvokeAsync(async () =>
                    {
                        this._statusMessage = null;
                        this._errors.Add(err ?? (isVi ? $"Khởi động lại {displayName} thất bại." : $"Restarting {displayName} failed."));
                        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                        this.StateHasChanged();
                    }).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._statusMessage = null;
            this._errors.Add(isVi
                ? $"Không kết nối được trình khởi chạy để khởi động lại {displayName}."
                : $"Could not reach launcher to restart {displayName}.");
        }
    }

    private static string? TryExtractJsonProperty(string body, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryExtractLocalizedError(string body, bool isVi)
        => TryExtractJsonProperty(body, isVi ? "messageVi" : "messageEn")
            ?? TryExtractJsonProperty(body, "message")
            ?? TryExtractLauncherError(body);

    private async Task FetchRealmStatusesAsync()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{launcherPort}/api/control/status");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
            if (doc.RootElement.TryGetProperty("hubLinked", out var hlEl) && hlEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                var linked = hlEl.GetBoolean();
                this._hubLinkStatus = new HostHubLinkStatus(
                    linked,
                    this._hubLinkStatus.MaskedEmail,
                    this._hubLinkStatus.AccountId,
                    this._hubLinkStatus.AuthMethods,
                    this._hubLinkStatus.LinkedAtUtc,
                    linked ? "Linked" : "Not linked");
            }

            if (!doc.RootElement.TryGetProperty("realmStatuses", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var updated = new Dictionary<string, RealmLiveStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr.EnumerateArray())
            {
                var season = item.TryGetProperty("season", out var sEl) ? sEl.GetString() : null;
                var state = item.TryGetProperty("state", out var stEl) ? stEl.GetString() : null;
                if (string.IsNullOrEmpty(season) || string.IsNullOrEmpty(state) || string.Equals(season, "shared", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int? elapsed = item.TryGetProperty("elapsedSeconds", out var eEl) && eEl.ValueKind == JsonValueKind.Number ? eEl.GetInt32() : null;
                var firstStart = item.TryGetProperty("firstStartNote", out var fEl) && fEl.ValueKind == JsonValueKind.True;
                var downReason = item.TryGetProperty("downReason", out var dEl) && dEl.ValueKind == JsonValueKind.String ? dEl.GetString() : null;
                var lastError = item.TryGetProperty("lastError", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : null;
                updated[season] = new RealmLiveStatus(season, state, elapsed, firstStart, downReason, lastError);
            }

            this._realmStatuses = updated;
        }
        catch
        {
        }
    }

    private void EnsurePollingIfStarting()
    {
        var anyStarting = this._realmStatuses.Values.Any(r => r.State is "starting" or "restarting");
        if (!anyStarting)
        {
            this._pollCts?.Cancel();
            this._pollCts?.Dispose();
            this._pollCts = null;
            return;
        }

        if (this._pollCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        this._pollCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    await this.FetchRealmStatusesAsync().ConfigureAwait(false);
                    await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
                    if (!this._realmStatuses.Values.Any(r => r.State is "starting" or "restarting"))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private bool IsPrimaryRealm(string season) =>
        this._settings is not null
        && string.Equals(this._settings.GetPrimarySeason(), season, StringComparison.OrdinalIgnoreCase);

    private string FormatRealmState(string season, string fallback)
    {
        if (!this._realmStatuses.TryGetValue(season, out var live))
        {
            return fallback;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var label = live.State switch
        {
            "starting" => isVi ? "Đang khởi động" : "Starting",
            "ready" => isVi ? "Sẵn sàng" : "Ready",
            "stopped" => isVi ? "Đã dừng" : "Stopped",
            "restarting" => isVi ? "Đang khởi động lại" : "Restarting",
            "failed" => isVi ? "Thất bại" : "Failed",
            "off" => isVi ? "Đang tắt" : "Off",
            _ => live.State,
        };
        if (live.State is "starting" or "restarting" && live.ElapsedSeconds is { } sec)
        {
            return $"{label} ({sec}s)";
        }

        return label;
    }

    private string RealmBadgeClass(string season, string fallbackClass)
    {
        if (!this._realmStatuses.TryGetValue(season, out var live))
        {
            return fallbackClass;
        }

        return live.State switch
        {
            "ready" => "text-bg-success",
            "starting" or "restarting" => "text-bg-warning",
            "stopped" or "failed" => "text-bg-danger",
            _ => "text-bg-secondary",
        };
    }

    private async Task RestartAsync()
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        this._confirmRestart = false;
        this._statusMessage = Resources.SeasonsRestartSent;
        await this.RestartService.RequestRestartAsync().ConfigureAwait(false);
    }

    private static string? TryExtractLauncherError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            if (isVi && root.TryGetProperty("messageVi", out var vi) && vi.ValueKind == JsonValueKind.String && vi.GetString() is { Length: > 0 } viText)
            {
                return viText;
            }

            if (root.TryGetProperty("messageEn", out var en) && en.ValueKind == JsonValueKind.String && en.GetString() is { Length: > 0 } enText)
            {
                return enText;
            }

            if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
            {
                return msg.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

}
