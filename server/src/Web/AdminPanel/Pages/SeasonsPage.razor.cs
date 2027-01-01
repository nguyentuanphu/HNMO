// <copyright file="SeasonsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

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
using Microsoft.JSInterop;

/// <summary>
/// Unified Admin Panel page for inspecting and enabling Season 6.3, Season 9, and Arena.
/// </summary>
public partial class SeasonsPage : IDisposable
{
    [Inject]
    private ILogger<SeasonsPage> Logger { get; set; } = null!;

    internal static TimeSpan SwitchTimeout { get; set; } = TimeSpan.FromMinutes(15);

    private sealed record RealmLiveStatus(string Season, string State, int? ElapsedSeconds, bool FirstStartNote, string? DownReason, string? LastError, bool Waiting = false, string? ClosedPortsEn = null, string? ClosedPortsVi = null, int StartedForPrograms = 0, int? PlayersOnline = null)
    {
        public bool IsComingUp => this.Waiting || this.State is "starting" or "restarting";
    }

    private HostSettings? _settings;
    private HostSettings? _initialSettingsSnapshot;
    private IReadOnlyList<SeasonPanel> _panels = [];
    private Dictionary<string, RealmLiveStatus> _realmStatuses = new(StringComparer.OrdinalIgnoreCase);
    private int? _databaseMaxConnections;
    private List<string> _errors = [];
    private string? _statusMessage;
    private bool _initialSeasonSix;
    private bool _initialSeasonNine;
    private bool _initialArena;
    private bool _initialClassic;
    private bool _needsRestart;
    private bool _confirmRestart;
    private const string MoveDoneDismissedKey = "hnmo.seasons.s6DataMoveDoneDismissed";
    private WorldDataMoveStatus? _worldDataMove;
    private bool _moveDoneAsked;

    // Closed until the browser said that the host didn't close it before, so that it never shows for a moment only.
    private bool _moveDoneDismissed = true;
    private bool _confirmMoveAgain;
    private bool _switching;
    private bool _arenaAutoDisabledNotice;
    private CancellationTokenSource? _pollCts;
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");
    private bool _severalSeasonsAllowed;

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

    [Inject]
    private IJSRuntime JSRuntime { get; set; } = default!;

    private bool IsHostComputer { get; set; }

    private bool SeasonNineDataAvailable { get; set; } = true;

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
        var saveDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(this.SettingsService.SettingsFilePath));
        this._severalSeasonsAllowed = !string.IsNullOrWhiteSpace(saveDir)
            ? HNMO.Integrity.SavedHostRules.IsSeveralSeasonsAllowed(saveDir, this._hubLinkStatus.IsLinked)
            : this._hubLinkStatus.IsLinked;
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
        this.RefreshPanels();
        if (this.IsHostComputer)
        {
            await this.FetchRealmStatusesAsync().ConfigureAwait(true);
            this.EnsurePollingIfStarting();
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Asked once, and only when there is a notice about a finished move; its state can come after the first render.
        if (this._moveDoneAsked || this._worldDataMove is not { IsDone: true })
        {
            return;
        }

        this._moveDoneAsked = true;
        string? dismissed = null;
        try
        {
            dismissed = await this.JSRuntime.InvokeAsync<string?>("localStorage.getItem", MoveDoneDismissedKey).ConfigureAwait(true);
        }
        catch (JSDisconnectedException)
        {
            return;
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            // Without an answer the notice is shown.
        }

        if (!string.Equals(dismissed, "1", StringComparison.Ordinal))
        {
            this._moveDoneDismissed = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private async Task DismissMoveDoneAsync()
    {
        this._moveDoneDismissed = true;
        try
        {
            await this.JSRuntime.InvokeVoidAsync("localStorage.setItem", MoveDoneDismissedKey, "1").ConfigureAwait(true);
        }
        catch (JSException)
        {
        }
        catch (InvalidOperationException)
        {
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

    private bool IsSeasonSwitchDisabledByHubLimit(string season) =>
        SeasonAdmissionRules.IsSeasonSwitchDisabled(
            this._settings,
            season,
            this._hubLinkStatus.IsLinked,
            this._severalSeasonsAllowed);

    private string SeasonSwitchTitle(string season) =>
        !this.IsSeasonSwitchDisabledByHubLimit(season)
            ? Resources.SeasonsEnableLabel
            : this._hubLinkStatus.IsLinked && !this._severalSeasonsAllowed
                ? L(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn, SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi)
                : season == HnmoSeasonInstance.Arena
                    ? Resources.SeasonsHubLimitArenaHint
                    : Resources.SeasonsHubLimitToggleHint;

    private static string FormatDownReason(string downReason) =>
        string.Equals(downReason, SeasonAdmissionRules.HubLinkRequiredDownReason, StringComparison.OrdinalIgnoreCase)
            ? Resources.SeasonsHubLimitToggleHint
            : string.Equals(downReason, SeasonAdmissionRules.SeveralSeasonsDisabledDownReason, StringComparison.OrdinalIgnoreCase)
              || string.Equals(downReason, SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey, StringComparison.OrdinalIgnoreCase)
                ? L(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn, SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi)
                : string.Equals(downReason, SeasonAdmissionRules.GrandfatherProbeFailedDownReason, StringComparison.OrdinalIgnoreCase)
                    ? Resources.SeasonsGrandfatherProbeFailedHint
                    : string.Equals(downReason, "arena-requires-running-realms", StringComparison.OrdinalIgnoreCase)
                        ? L(
                            "Arena cannot start until one other season is running: Season 6.3, Season 9 or Classic.",
                            "Đấu trường (Arena) chưa thể khởi động cho đến khi có một season khác đang chạy: Season 6.3, Season 9 hoặc Classic.")
                        : string.Equals(downReason, "missing-data", StringComparison.OrdinalIgnoreCase)
                            ? L(
                                "The Season 9 data pack (Data/packs/s9) is missing from this build.",
                                "Thiếu gói dữ liệu Season 9 (Data/packs/s9) trong bản cài đặt này.")
                            : downReason;

    private Task OnSeasonSixToggled(bool value)
    {
        if (this._settings is null)
        {
            return Task.CompletedTask;
        }

        this._settings.SeasonSixEnabled = value;
        return this.SelectionChangedAsync();
    }

    private Task OnSeasonNineToggled(bool value)
    {
        if (this._settings is null)
        {
            return Task.CompletedTask;
        }

        this._settings.SeasonNineEnabled = value;
        return this.SelectionChangedAsync();
    }

    private Task OnArenaToggled(bool value)
    {
        if (this._settings is null)
        {
            return Task.CompletedTask;
        }

        this._settings.ArenaEnabled = value;
        return this.SelectionChangedAsync();
    }

    private Task OnClassicToggled(bool value)
    {
        if (this._settings is null)
        {
            return Task.CompletedTask;
        }

        this._settings.ClassicEnabled = value;
        return this.SelectionChangedAsync();
    }

    /// <summary>Checks the chosen switches; when other seasons restart for them, asks how many players that disconnects.</summary>
    private async Task SelectionChangedAsync()
    {
        this.ValidateSeasonSelection();
        if (this.IsHostComputer && this.RestartingSeasons().Count > 0)
        {
            await this.FetchRealmStatusesAsync().ConfigureAwait(true);
        }
    }

    private string StartingRealmBannerText()
    {
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var startingNames = this._realmStatuses.Values
            .Where(r => r.IsComingUp)
            .Select(r => SeasonLabel(r.Season))
            .Distinct()
            .ToArray();

        var joined = string.Join(", ", startingNames);
        return isVi
            ? $"Đang khởi động {joined} — các season đang chạy vẫn hoạt động bình thường. Lần khởi động đầu tiên mất vài phút."
            : $"Starting {joined} — other running seasons stay up. First-time season initialization may take a few minutes.";
    }

    private static string SeasonLabel(string season) => season.ToLowerInvariant() switch
    {
        HnmoSeasonInstance.Classic => L("Classic 0.97d", "Classic 0.97d"),
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => L("Arena", "Đấu trường (Arena)"),
        _ => "Season 6.3",
    };

    /// <summary>Which running seasons restart when the changed switches are saved.</summary>
    /// <returns>The keys of the seasons.</returns>
    private IReadOnlyList<string> RestartingSeasons()
    {
        if (this._switching || this._settings is null || this._initialSettingsSnapshot is null || this._errors.Count > 0)
        {
            return [];
        }

        var on = HnmoSeasonInstance.EnabledPlayableSeasons(this._settings);
        if (on.SequenceEqual(HnmoSeasonInstance.EnabledPlayableSeasons(this._initialSettingsSnapshot)))
        {
            return [];
        }

        return SeasonSwitchRestarts.Get(
            this._realmStatuses.Values.ToDictionary(r => r.Season, r => r.StartedForPrograms, StringComparer.OrdinalIgnoreCase),
            on.Where(s => s != HnmoSeasonInstance.SeasonNine || this.SeasonNineDataAvailable).ToArray(),
            this._databaseMaxConnections,
            sharedHost: this._settings.StandaloneSharedHostMode);
    }

    /// <summary>Which running seasons restart when the changed switches are saved, and how many players are online there.</summary>
    /// <returns>The warning, or <c>null</c>.</returns>
    private string? RestartsText()
    {
        var restarts = this.RestartingSeasons();
        if (restarts.Count == 0)
        {
            return null;
        }

        var names = string.Join(", ", restarts.Select(SeasonLabel));
        var online = restarts.Select(s => this._realmStatuses.GetValueOrDefault(s)?.PlayersOnline).ToArray();
        int? total = online.All(n => n is not null) ? online.Sum() : null;
        var players = total switch
        {
            null => L(
                "Players there are saved and disconnected until their season runs again.",
                "Người chơi ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại."),
            <= 0 => L("No players are online there.", "Không có người chơi online ở đó."),
            var n => L(
                $"{n} player(s) online there are saved and disconnected until their season runs again.",
                $"{n} người chơi đang online ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại."),
        };
        return L($"Saving this also restarts: {names}.", $"Lưu thay đổi này cũng khởi động lại: {names}.") + " " + players;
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
        foreach (var issue in HostSettingsValidator.ValidateRealmCombination(
            this._settings,
            isHubLinked: this._hubLinkStatus.IsLinked,
            severalSeasonsAllowed: this._severalSeasonsAllowed))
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

        this._panels = SeasonPanels.ForRequest(AdminPanelSeason.PanelOf(this.ServiceProvider), this._settings, this.Navigation.BaseUri, this.Navigation.Uri);
    }

    private bool CanOpenPanel(string season) =>
        this._realmStatuses.TryGetValue(season, out var live) ? RealmPanelState.CanOpenPanel(live.State, live.ElapsedSeconds) : !this._switching;

    private string? ProgressText(string season)
    {
        if (this._settings is null)
        {
            return null;
        }

        var state = this._realmStatuses.TryGetValue(season, out var live) ? live.State : null;
        if (state is "starting" or "restarting")
        {
            var seconds = live!.ElapsedSeconds is { } elapsed ? $" ({elapsed}s)" : string.Empty;
            return L(
                $"Starting{seconds}. The first start of a season takes a few minutes. You can stay on this page.",
                $"Đang khởi động{seconds}. Lần khởi động đầu tiên của một season mất vài phút. Bạn cứ ở lại trang này.");
        }

        if (live?.Waiting is true)
        {
            return L("Waiting for its turn to start...", "Đang chờ đến lượt khởi động...");
        }

        if (!this._switching)
        {
            return null;
        }

        var wasOn = season switch
        {
            HnmoSeasonInstance.SeasonNine => this._initialSeasonNine,
            HnmoSeasonInstance.Arena => this._initialArena,
            HnmoSeasonInstance.Classic => this._initialClassic,
            _ => this._initialSeasonSix,
        };
        var isOn = HnmoSeasonInstance.IsEnabled(this._settings, season);
        return isOn && !wasOn && state is not "ready"
            ? L("Waiting for its turn to start...", "Đang chờ đến lượt khởi động...")
            : !isOn && wasOn && state is not "off"
                ? L("Saving and stopping...", "Đang lưu và dừng...")
                : null;
    }

    private async Task SaveAsync()
    {
        if (this._switching || !this.IsHostComputer || this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        if (this._settings.SeasonNineEnabled && !this.SeasonNineDataAvailable)
        {
            this._errors.Add(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                ? "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9."
                : "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.");
            return;
        }

        try
        {
            // The page may be open for long: everything but the four switches is what was saved last.
            var chosen = this._settings;
            var latest = this.SettingsService.LoadToSave();
            CopySeasonSwitches(chosen, latest);
            this._settings = latest;
        }
        catch (HostSettingsUnreadableException ex)
        {
            this._errors.Add(AdminHostError.ForHost(ex, this.Logger, "SeasonsPage.SaveAsync failed"));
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
        try
        {
            await this.SettingsService.SaveAsync(this._settings, newDatabasePassword: null).ConfigureAwait(false);
        }
        catch (HostSettingsUnreadableException ex)
        {
            this._errors.Add(AdminHostError.ForHost(ex, this.Logger, "SeasonsPage.SaveAsync failed"));
            return;
        }

        var seasonsChanged = this._settings.SeasonSixEnabled != this._initialSeasonSix
            || this._settings.SeasonNineEnabled != this._initialSeasonNine
            || this._settings.ArenaEnabled != this._initialArena
            || this._settings.ClassicEnabled != this._initialClassic;
        var syncedWithLauncher = false;
        if (seasonsChanged
            && int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            && launcherPort is >= 1 and <= 65535)
        {
            // The launcher answers when every season is up or down, which takes minutes at a first start. The page shows
            // the progress meanwhile.
            this._switching = true;
            this.RefreshPanels();
            RealmPanelStates.NotifyChanged();
            this.EnsurePollingIfStarting();
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(false);
            try
            {
                using var http = new HttpClient { Timeout = SwitchTimeout };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/seasons/sync");
                if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
                {
                    req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                syncedWithLauncher = resp.IsSuccessStatusCode;
                if (!resp.IsSuccessStatusCode)
                {
                    // The reason first: whatever fails after it, the page never says "saved".
                    this._errors.Add(await ReadRefusalAsync(resp).ConfigureAwait(false)
                        ?? L("Could not sync season settings with the launcher.", "Không thể đồng bộ cài đặt season với trình khởi chạy."));
                    await this.PutSwitchesBackAsync(previousDiskSettings).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                this._errors.Add(L(
                    "The seasons still haven't finished starting or stopping. Your choice is saved. Look at the state of each season below, and at the logs if it doesn't change.",
                    "Các season vẫn chưa khởi động hoặc dừng xong. Lựa chọn của bạn đã được lưu. Hãy xem trạng thái từng season bên dưới, và xem nhật ký nếu không đổi."));
            }
            catch (HttpRequestException)
            {
                // The launcher isn't reachable: the page says that HNMO has to be restarted.
            }
            finally
            {
                this._switching = false;
                RealmPanelStates.NotifyChanged();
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
            if (this._needsRestart)
            {
                this.ServiceProvider.GetService<IPendingRestartCoordinator>()?.MarkRestartRequired("default", RestartRequiredDomain.SeasonEnableDisable);
            }
            this._settings.ArenaAutoDisabledOnLoad = false;
            this._arenaAutoDisabledNotice = false;
            this._statusMessage = Resources.SeasonsSaved;
            this.RefreshPanels();
        }
        await this.FetchRealmStatusesAsync().ConfigureAwait(true);
        this.EnsurePollingIfStarting();
    }

    /// <summary>
    /// Puts the season switches back after the launcher refused them. Only the switches: the host may have saved something
    /// else while the seasons were starting.
    /// </summary>
    private async Task PutSwitchesBackAsync(HostSettings previous)
    {
        try
        {
            var settings = this.SettingsService.LoadToSave();
            CopySeasonSwitches(previous, settings);
            await this.SettingsService.SaveAsync(settings, newDatabasePassword: null).ConfigureAwait(false);
        }
        catch (HostSettingsUnreadableException)
        {
            // The refused seasons couldn't be taken back: the host has to know that the file still holds them.
            this._errors.Add(L(HostSettingsUnreadableException.SeasonsNotTakenBackEn, HostSettingsUnreadableException.SeasonsNotTakenBackVi));
            return;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // The switches on the page keep showing what is in the file.
            this.Logger.LogError(ex, "SeasonsPage.PutSwitchesBackAsync failed");
            this._errors.Add(L(HostSettingsUnreadableException.SeasonsNotTakenBackEn, HostSettingsUnreadableException.SeasonsNotTakenBackVi));
            return;
        }

        if (this._settings is { } shown)
        {
            CopySeasonSwitches(previous, shown);
            this.RefreshPanels();
        }
    }

    private static async Task<string?> ReadRefusalAsync(HttpResponseMessage response)
    {
        try
        {
            return TryExtractLauncherError(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.IO.IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task ShowSeasonAgainAsync(string season)
    {
        if (!this.IsHostComputer || this._switching || this._settings is null)
        {
            return;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var displayName = season.ToLowerInvariant() switch
        {
            HnmoSeasonInstance.Classic => "Classic 0.97d",
            HnmoSeasonInstance.SeasonNine => "Season 9",
            HnmoSeasonInstance.Arena => isVi ? "Đấu trường (Arena)" : "Arena",
            _ => "Season 6.3",
        };

        this._errors.Clear();
        try
        {
            var latest = this.SettingsService.LoadToSave();
            latest.SetSeasonVisible(season, true);
            await this.SettingsService.SaveAsync(latest, newDatabasePassword: null).ConfigureAwait(true);
            this._settings = latest;
            this._statusMessage = isVi
                ? $"{displayName} đã hiện lại với người chơi."
                : $"{displayName} is visible to players again.";
        }
        catch (Exception ex) when (ex is HostSettingsUnreadableException or System.IO.IOException or UnauthorizedAccessException)
        {
            this._statusMessage = null;
            this._errors.Add(AdminHostError.ForHost(ex, this.Logger, "SeasonsPage.ShowSeasonAgainAsync failed"));
        }
    }

    private async Task RestartRealmAsync(string season)
    {
        if (!this.IsHostComputer
            || !int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var displayName = season.ToLowerInvariant() switch
        {
            HnmoSeasonInstance.Classic => "Classic 0.97d",
            HnmoSeasonInstance.SeasonNine => "Season 9",
            HnmoSeasonInstance.Arena => isVi ? "Đấu trường (Arena)" : "Arena",
            _ => "Season 6.3",
        };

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
                    ? $"Đang khởi động lại {displayName} (các season khác vẫn chạy bình thường)."
                    : $"Restarting {displayName} (other running seasons stay up).";
                await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                this.EnsurePollingIfStarting();
                _ = this.PollRealmOperationAsync(launcherPort, season, displayName, opId, isVi);
            }
            else
            {
                this._errors.Clear();
                this._statusMessage = isVi
                    ? $"Đã khởi động lại {displayName} xong (các season khác vẫn chạy bình thường)."
                    : $"Restarted {displayName} cleanly (other running seasons stayed up).";
                await this.FetchRealmStatusesAsync().ConfigureAwait(true);
                this.EnsurePollingIfStarting();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._statusMessage = null;
            this._errors.Add(AdminHostError.ForHost(
                ex,
                this.Logger,
                $"Could not reach launcher to restart {displayName}",
                $"Could not reach launcher to restart {displayName}.",
                $"Không kết nối được trình khởi chạy để khởi động lại {displayName}."));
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
            // The launcher has to ask every season for its players, so only when the page is about to name them.
            var players = this.RestartingSeasons().Count > 0 ? "?players=1" : string.Empty;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{launcherPort}/api/control/status{players}");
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
                var saveDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(this.SettingsService.SettingsFilePath));
                this._severalSeasonsAllowed = !string.IsNullOrWhiteSpace(saveDir)
                    ? HNMO.Integrity.SavedHostRules.IsSeveralSeasonsAllowed(saveDir, linked)
                    : linked;
            }

            this._worldDataMove = WorldDataMoveStatus.Read(doc.RootElement);
            if (!doc.RootElement.TryGetProperty("realmStatuses", out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var updated = new Dictionary<string, RealmLiveStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr.EnumerateArray())
            {
                var season = item.TryGetProperty("season", out var sEl) ? sEl.GetString() : null;
                var state = item.TryGetProperty("state", out var stEl) ? stEl.GetString() : null;
                if (string.IsNullOrEmpty(season) || string.IsNullOrEmpty(state))
                {
                    continue;
                }

                int? elapsed = item.TryGetProperty("elapsedSeconds", out var eEl) && eEl.ValueKind == JsonValueKind.Number ? eEl.GetInt32() : null;
                var firstStart = item.TryGetProperty("firstStartNote", out var fEl) && fEl.ValueKind == JsonValueKind.True;
                var downReason = item.TryGetProperty("downReason", out var dEl) && dEl.ValueKind == JsonValueKind.String ? dEl.GetString() : null;
                var lastError = item.TryGetProperty("lastError", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : null;
                updated[season] = new RealmLiveStatus(season, state, elapsed, firstStart, downReason, lastError, item.TryGetProperty("waiting", out var wEl) && wEl.ValueKind == JsonValueKind.True,
                    item.TryGetProperty("closedPortsEn", out var cEn) && cEn.ValueKind == JsonValueKind.String ? cEn.GetString() : null,
                    item.TryGetProperty("closedPortsVi", out var cVi) && cVi.ValueKind == JsonValueKind.String ? cVi.GetString() : null,
                    item.TryGetProperty("startedForPrograms", out var sfEl) && sfEl.ValueKind == JsonValueKind.Number ? sfEl.GetInt32() : 0,
                    item.TryGetProperty("onlineKnown", out var okEl) && okEl.ValueKind == JsonValueKind.True
                        && item.TryGetProperty("onlineCount", out var onEl) && onEl.ValueKind == JsonValueKind.Number ? onEl.GetInt32() : null);
            }

            this._databaseMaxConnections = doc.RootElement.TryGetProperty("databaseMaxConnections", out var mcEl) && mcEl.ValueKind == JsonValueKind.Number ? mcEl.GetInt32() : null;
            this._realmStatuses = updated;
        }
        catch
        {
        }
    }

    private void EnsurePollingIfStarting()
    {
        var anyStarting = this.IsAnythingStarting;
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
                    if (!this.IsAnythingStarting)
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

    private static void CopySeasonSwitches(HostSettings from, HostSettings to)
    {
        to.SeasonSixEnabled = from.SeasonSixEnabled;
        to.SeasonNineEnabled = from.SeasonNineEnabled;
        to.ArenaEnabled = from.ArenaEnabled;
        to.ClassicEnabled = from.ClassicEnabled;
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

    private bool IsAnythingStarting =>
        this._switching || this._worldDataMove is { IsRunning: true } || this._realmStatuses.Values.Any(r => r.IsComingUp);

    /// <summary>After HNMO gave up moving the Season 6.3 data: the host wants another try, which needs a restart.</summary>
    private async Task MoveWorldDataAgainAsync()
    {
        this._confirmMoveAgain = false;
        if (!this.IsHostComputer
            || !int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{launcherPort}/api/control/world-data-move/try-again");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(true);
            if (resp.IsSuccessStatusCode)
            {
                this._statusMessage = L("HNMO restarts and moves the data. This page comes back by itself.", "HNMO đang khởi động lại và chuyển dữ liệu. Trang này sẽ tự hiện lại.");
            }
            else
            {
                this._errors.Add(TryExtractLauncherError(await resp.Content.ReadAsStringAsync().ConfigureAwait(true)) ?? L("HNMO couldn't be restarted.", "Không khởi động lại được HNMO."));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            this._errors.Add(AdminHostError.ForHost(
                ex,
                this.Logger,
                "Could not reach launcher",
                "Could not reach the launcher.",
                "Không kết nối được trình khởi chạy."));
        }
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
