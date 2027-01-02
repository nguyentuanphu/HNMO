// <copyright file="Index.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The start page of the admin panel, which shows a dashboard with statistics about the server.
/// </summary>
public partial class Index : IDisposable
{
    private readonly HNMO.Web.Shared.Services.PageLanguage _language = new();

    private IList<IManageableServer> _servers = [];

    /// <summary>Gets or sets the optional post-login Google link status query parameter.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "google")]
    public string? GoogleStatusQuery { get; set; }

    private AccountStatistics? _accountStatistics;

    private GuildStatistics? _guildStatistics;

    private bool _isLoadingStatistics = true;

    private bool _isGlobalMessageAvailable;

    private SetupWizardChecklistState _checklist = new();

    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");

    private string _selectedTimeZoneId = string.Empty;

    private bool _timeZoneSaved;
    private bool _timeZoneSaveFailed;
    private string? _dashboardSaveError;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private string? TimeZoneNotice => this._timeZoneSaveFailed
        ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? "Không lưu được múi giờ. Hãy thử lại."
            : "Couldn't save the timezone. Please try again."
        : this._timeZoneSaved
            ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                ? "Đã lưu múi giờ. Hãy khởi động lại các server game để áp dụng lịch mới."
                : "Timezone saved. Restart the game servers for schedule changes to take effect."
            : null;

    private WeeklyAdminGiftReport? _weeklyAdminGifts;
    private string? _auditChainWarning;

    private string? _auditChainUnknown;

    private IReadOnlyCollection<string> _testAccountReviewAccounts = [];

    private string? _realEnabledSeasonsSummary;

    private string? _realOnlineMode;

    private string? RealPortMapSummary
    {
        get
        {
            if (this._servers.Count <= 0)
            {
                return null;
            }

            var started = this._servers.Count(s => s.ServerState == ServerState.Started);
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            return isVi
                ? $"{started}/{this._servers.Count} server đã khởi động"
                : $"{started}/{this._servers.Count} servers started";
        }
    }

    private bool _showBannedWordsMigrationNotice;

    private bool _needsCustomServerName;
    private string _customServerNameInput = string.Empty;
    private string? _customServerNameError;
    private bool _savingCustomServerName;

    private IReadOnlyCollection<TimeZoneInfo> _timeZones = [];

    private AdminUserUiPreferencesService? _uiPrefs;

    private string? _currentUserKey;

    private bool _isAdministrator;

    private bool _showAdvancedTools;

    private bool _isDisposed;

    private bool _isLoaded;

    private IDisposable? _firstDraw;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IServerProvider ServerProvider { get; set; } = null!;

    [Inject]
    private ServerReadOperations ReadOperations { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private ILogger<Index> Logger { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this._isDisposed = true;
        this._firstDraw?.Dispose();
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed -= this.OnUiPreferencesChanged;
        }

        this.ServerProvider.PropertyChanged -= this.OnServerProviderPropertyChanged;
        this.UnsubscribeFromServers();
    }

    private const string FirstDrawName = "dashboard";

    /// <summary>The address the old Host page (/host) now opens: its overview on the Dashboard (i045).</summary>
    internal const string HostOverviewAddress = "./#host-overview";

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (HNMO.Web.AdminPanel.Services.AdminNavigationPreferences.NormalizeRoute(this.Navigation.ToBaseRelativePath(this.Navigation.Uri)) == "host")
        {
            this.Navigation.NavigateTo(HostOverviewAddress, replace: true);
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        this.ServerProvider.PropertyChanged += this.OnServerProviderPropertyChanged;
        this.SubscribeToServers();
        this._uiPrefs = this.ServiceProvider.GetService<AdminUserUiPreferencesService>();
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed += this.OnUiPreferencesChanged;
        }

        // The game servers are only available in the all-in-one deployment.
        this._isGlobalMessageAvailable = this.ServiceProvider.GetService<IDictionary<int, IGameServer>>() is not null;
        this._hubLinkStatus = this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
            ?? DeveloperHub.IsHostLinkedToHub();

        this.LoadChecklist();

        // Before the first await: the live page then draws the same as the first draw, without empty cards in between.
        this._firstDraw = FirstDraw.Keep(this.ServiceProvider, FirstDrawName, () => this._isLoaded && this._accountStatistics is not null && (SharedHost || this._guildStatistics is not null) ? this.CurrentDraw() : null);
        var restored = FirstDraw.Take<DashboardDraw>(this.ServiceProvider, FirstDrawName);
        if (restored is not null)
        {
            this.Restore(restored);
        }

        await this.RefreshAdvancedToolsPreferenceAsync().ConfigureAwait(true);
        if (await this.TryAutoOpenWizardAsync().ConfigureAwait(true))
        {
            return;
        }

        if (restored is not null)
        {
            this._isLoaded = true;
            return;
        }

        await Task.WhenAll(
            this.LoadWeeklyAdminGiftsAsync(),
            this.CheckAuditChainAsync(),
            this.LoadBannedWordsNoticeAsync(),
            this.LoadCustomServerNamePromptAsync(),
            this.LoadStatisticsAsync()).ConfigureAwait(true);
        this._isLoaded = true;
    }

    private DashboardDraw CurrentDraw() => new(
        this._accountStatistics,
        this._guildStatistics,
        this._checklist,
        this._weeklyAdminGifts,
        this._auditChainWarning,
        this._auditChainUnknown,
        this._testAccountReviewAccounts,
        this._showBannedWordsMigrationNotice,
        this._timeZones,
        this._selectedTimeZoneId,
        this._isAdministrator,
        this._showAdvancedTools);

    private void Restore(DashboardDraw draw)
    {
        this._accountStatistics = draw.AccountStatistics;
        this._guildStatistics = draw.GuildStatistics;
        this._isLoadingStatistics = false;
        this._checklist = draw.Checklist;
        this._weeklyAdminGifts = draw.WeeklyAdminGifts;
        this._auditChainWarning = draw.AuditChainWarning;
        this._auditChainUnknown = draw.AuditChainUnknown;
        this._testAccountReviewAccounts = draw.TestAccountReviewAccounts;
        this._showBannedWordsMigrationNotice = draw.ShowBannedWordsMigrationNotice;
        this._timeZones = draw.TimeZones;
        this._selectedTimeZoneId = draw.SelectedTimeZoneId;
        this._isAdministrator = draw.IsAdministrator;
        this._showAdvancedTools = draw.ShowAdvancedTools;
    }

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>
    /// K4: the weekly admin gift summary, from every gift row of the audit in the last 7 days. Only an Administrator
    /// loads it (the card is inside the Administrator view too).
    /// </summary>
    private async Task LoadWeeklyAdminGiftsAsync()
    {
        try
        {
            if (this.ServiceProvider.GetService<HNMO.Persistence.AdminAuth.IAdminAuditRepository>() is not { } audit
                || this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authState
                || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization)
            {
                return;
            }

            var user = (await authState.GetAuthenticationStateAsync().ConfigureAwait(true)).User;
            if (!(await authorization.AuthorizeAsync(user, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded)
            {
                return;
            }

            // A failed read shows "unavailable", never a zero that looks like no gifts.
            this._weeklyAdminGifts = await WeeklyAdminGiftSummary.TryBuildReportAsync(audit, DateTime.UtcNow, ex => this.Logger.LogWarning(ex, "Weekly admin gift summary couldn't be loaded.")).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Weekly admin gift summary couldn't be loaded.");
        }
    }

    private async Task LoadBannedWordsNoticeAsync()
    {
        try
        {
            if (this.ServiceProvider.GetService<IPersistenceContextProvider>() is not { } persistence
                || this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authState
                || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization)
            {
                return;
            }

            var user = (await authState.GetAuthenticationStateAsync().ConfigureAwait(true)).User;
            if (!(await authorization.AuthorizeAsync(user, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded)
            {
                return;
            }

            var (exists, _, cfg) = await PlugInSettings.ReadStoredAsync<BannedWordsConfiguration>(
                persistence,
                typeof(BannedWordsPlugIn),
                default).ConfigureAwait(true);
            this._showBannedWordsMigrationNotice = exists && cfg is { Migrated: true, MigrationNoticeDismissed: false };
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Could not inspect Banned Words migration notice state.");
        }
    }

    private async Task LoadCustomServerNamePromptAsync()
    {
        try
        {
            var settingsService = this.ServiceProvider.GetService<IHostSettingsService>();
            if (settingsService is null || !await this.IsAdministratorAsync().ConfigureAwait(true))
            {
                return;
            }

            var rawName = settingsService.Load().Brand?.Name;
            if (HostBrandSettings.IsDefaultServerName(rawName))
            {
                var persistence = this.ServiceProvider.GetService<IPersistenceContextProvider>();
                var brandState = this.ServiceProvider.GetService<HostBrandState>();
                var gate = this.ServiceProvider.GetService<IHubFeatureGate>();
                var snapshot = await HostBrandResolver.LoadAsync(settingsService, persistence, brandState, gate).ConfigureAwait(true);
                rawName = snapshot.Brand.Name;
            }

            this._needsCustomServerName = HostBrandSettings.IsDefaultServerName(rawName);
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't inspect host server name prompt state.");
        }
    }

    private async Task SaveCustomServerNameFromDashboardAsync()
    {
        if (this._savingCustomServerName || !await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        this._customServerNameError = null;
        if (!HostSettingsValidator.ValidateServerName(
                this._customServerNameInput,
                isVi,
                out _,
                out _,
                out var errorMessage,
                out var normalizedName))
        {
            this._customServerNameError = errorMessage;
            return;
        }

        this._savingCustomServerName = true;
        try
        {
            var settingsService = this.ServiceProvider.GetService<IHostSettingsService>();
            var persistence = this.ServiceProvider.GetService<IPersistenceContextProvider>();
            var pluginOps = this.ServiceProvider.GetService<PlugInManager>() is not null
                ? this.ServiceProvider.GetService<PluginWriteOperations>()
                : null;
            var brandState = this.ServiceProvider.GetService<HostBrandState>();
            var gate = this.ServiceProvider.GetService<IHubFeatureGate>();
            var current = await HostBrandResolver.LoadAsync(settingsService, persistence, brandState, gate).ConfigureAwait(true);
            var next = current.Brand.Clone();
            next.Name = normalizedName;

            await HostBrandResolver.SaveAsync(
                settingsService,
                persistence,
                pluginOps,
                next,
                null,
                false,
                brandState).ConfigureAwait(true);

            this._needsCustomServerName = false;
            this._customServerNameInput = string.Empty;
            this._checklist.GameName = true;
            if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
            {
                this._checklist = wizard.ToggleChecklistItem("gameName", true);
            }

            this.ServiceProvider.GetService<HNMO.Web.Shared.Components.Toast.IToastService>()?.ShowSuccess(
                isVi ? "Đã lưu tên server." : "Server name saved.");
        }
        finally
        {
            this._savingCustomServerName = false;
        }
    }

    private async Task DismissBannedWordsNoticeAsync()
    {
        try
        {
            if (this.ServiceProvider.GetService<IPersistenceContextProvider>() is not { } persistence)
            {
                return;
            }

            var (exists, _, cfg) = await PlugInSettings.ReadStoredAsync<BannedWordsConfiguration>(
                persistence,
                typeof(BannedWordsPlugIn),
                default).ConfigureAwait(true);
            if (!exists || cfg is null)
            {
                return;
            }

            cfg.MigrationNoticeDismissed = true;
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";

            if (this.ServiceProvider.GetService<PluginWriteOperations>() is { } pluginOps)
            {
                var id = typeof(BannedWordsPlugIn).GUID;
                var preview = await pluginOps.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await pluginOps.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
                }
            }
            else
            {
                using var ctx = persistence.CreateNewContext();
                var row = (await ctx.GetAsync<PlugInConfiguration>().ConfigureAwait(true))
                    .FirstOrDefault(r => r.TypeId == typeof(BannedWordsPlugIn).GUID);
                if (row is not null)
                {
                    row.CustomConfiguration = json;
                    if (!await ctx.SaveChangesAsync().ConfigureAwait(true))
                    {
                        this.Logger.LogWarning("Could not persist Banned Words notice dismissal.");
                        this._dashboardSaveError = IsVi
                            ? "Không thể lưu việc ẩn thông báo Từ cấm. Vui lòng thử lại."
                            : "Could not save dismissing the Banned Words notice. Please try again.";
                        return;
                    }
                }
            }

            this._dashboardSaveError = null;
            this._showBannedWordsMigrationNotice = false;
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Could not persist Banned Words notice dismissal.");
            this._dashboardSaveError = IsVi
                ? "Không thể lưu việc ẩn thông báo Từ cấm. Vui lòng thử lại."
                : "Could not save dismissing the Banned Words notice. Please try again.";
        }
    }

    /// <summary>Gets the weekly summary window in the host's timezone, for the card.</summary>
    /// <param name="report">The report.</param>
    /// <returns>The window text.</returns>
    private string WeeklyWindowText(WeeklyAdminGiftReport report)
    {
        var zone = HostSettings.ResolveTimeZone(this._selectedTimeZoneId);
        string Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return $"{Local(report.FromUtc)} – {Local(report.ToUtc)} ({HNMO.Web.AdminPanel.Components.Layout.HostClock.OffsetLabel(zone.GetUtcOffset(report.ToUtc))})";
    }

    private static string CoinsText(IReadOnlyDictionary<string, long> coins)
        => coins.Count == 0
            ? "0"
            : string.Join(", ", coins.Select(c => $"{c.Value.ToString("N0", CultureInfo.CurrentCulture)} {(c.Key == GiftAuditContract.UnknownCurrency ? "?" : c.Key)}"));

    /// <summary>
    /// K3: shows whether the admin audit hash chain is intact. The result comes from <see cref="AdminAuditChainMonitor"/>,
    /// which verifies at most once every few minutes for all dashboards and logs a broken chain itself. A store that
    /// can't verify the chain shows "not verified", never "valid".
    /// </summary>
    private async Task CheckAuditChainAsync()
    {
        try
        {
            var monitor = this.ServiceProvider.GetService<AdminAuditChainMonitor>();
            if (monitor is null)
            {
                if (this.ServiceProvider.GetService<HNMO.Persistence.AdminAuth.IAdminAuditRepository>() is not { } audit)
                {
                    return;
                }

                // A host without the admin operations registration: verify without the shared cache.
                monitor = new AdminAuditChainMonitor(
                    audit,
                    this.ServiceProvider.GetService<ILogger<AdminAuditChainMonitor>>() ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AdminAuditChainMonitor>.Instance,
                    TimeProvider.System);
            }

            var status = await monitor.GetStatusAsync().ConfigureAwait(true);
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            if (status.IsBroken)
            {
                this._auditChainWarning = isVi
                    ? $"Cảnh báo: Chuỗi nhật ký kiểm toán bị gián đoạn (mục {status.FirstBrokenEntryId}). Có thể dữ liệu đã bị sửa trực tiếp trong cơ sở dữ liệu."
                    : $"Warning: Audit chain broken (entry {status.FirstBrokenEntryId}). A direct database edit may have occurred.";
            }
            else if (!status.IsVerified)
            {
                this._auditChainUnknown = isVi
                    ? "Chuỗi nhật ký kiểm toán: chưa xác minh được (kho nhật ký này không kiểm tra chuỗi băm, hoặc không đọc được)."
                    : "Audit chain: not verified (this audit store has no hash chain, or it could not be read).";
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Audit chain status couldn't be shown on the dashboard.");
        }
    }

    /// <summary>
    /// Gets the shortcuts to purpose-built configuration pages shown on the dashboard by default.
    /// </summary>
    private static IEnumerable<(string Caption, string Href, string Icon)> GameConfigurationLinks
    {
        get
        {
            yield return (Resources.MerchantStores, "merchants/", "oi-cart");
            yield return (Resources.CashShopCatalog, "cash-shop-catalog", "oi-credit-card");
            yield return (Resources.ItemDrops, "edit-item-drops", "oi-data-transfer-download");
            yield return (Resources.Plugins, "plugins", "oi-puzzle-piece");
        }
    }

    /// <summary>
    /// Gets the raw configuration editor shortcuts, shown only when an Administrator enables "Show advanced tools".
    /// </summary>
    private static IEnumerable<(string Caption, string Href, string Icon)> RawGameConfigurationLinks
    {
        get
        {
            static string Grid<T>() => $"edit-config-grid/{typeof(T).FullName}/";
            yield return (Resources.FullConfiguration, $"edit-config/{typeof(DataModel.Configuration.GameConfiguration).FullName}/", "oi-dial");
            yield return (Resources.Items, Grid<DataModel.Configuration.Items.ItemDefinition>(), "oi-box");
            yield return (Resources.Monsters, Grid<DataModel.Configuration.MonsterDefinition>(), "oi-bug");
            yield return (Resources.Skills, Grid<DataModel.Configuration.Skill>(), "oi-bolt");
            yield return (Resources.CharacterClasses, Grid<DataModel.Configuration.CharacterClass>(), "oi-people");
            yield return (Resources.GameMaps, Grid<DataModel.Configuration.GameMapDefinition>(), "oi-map");
        }
    }

    private async Task RefreshAdvancedToolsPreferenceAsync()
    {
        var authTask = this.AuthenticationStateTask
            ?? this.ServiceProvider.GetService<AuthenticationStateProvider>()?.GetAuthenticationStateAsync();
        if (authTask is null)
        {
            this._currentUserKey = null;
            this._isAdministrator = false;
            this._showAdvancedTools = false;
            return;
        }

        var state = await authTask.ConfigureAwait(true);
        var authorization = this.ServiceProvider.GetService<IAuthorizationService>();
        this._isAdministrator = state.User.Identity?.IsAuthenticated is true
            && authorization is not null
            && (await authorization.AuthorizeAsync(state.User, null, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded;
        this._currentUserKey = AdminUserUiPreferencesService.ResolveUserKey(state.User);
        this._showAdvancedTools = this._isAdministrator && (this._uiPrefs?.GetShowAdvancedTools(this._currentUserKey) ?? false);
    }

    private void OnUiPreferencesChanged(string userKey)
    {
        if (this._isDisposed || !string.Equals(userKey, this._currentUserKey, StringComparison.Ordinal))
        {
            return;
        }

        this._showAdvancedTools = this._isAdministrator && (this._uiPrefs?.GetShowAdvancedTools(userKey) ?? false);
        try
        {
            _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // The circuit was closed before the callback ran.
        }
    }

    private static string GetLoadText(IManageableServer server)
    {
        return server.Type == ServerType.GameServer && server.MaximumConnections < int.MaxValue
            ? $"{server.CurrentConnections:N0} / {server.MaximumConnections:N0}"
            : string.Format(Resources.DashboardConnections, server.CurrentConnections.ToString("N0"));
    }

    private static string? GetLoadPercentage(IManageableServer server)
    {
        if (server.MaximumConnections <= 0 || server.MaximumConnections == int.MaxValue)
        {
            return null;
        }

        var percentage = Math.Clamp(100.0 * server.CurrentConnections / server.MaximumConnections, 0, 100);
        return percentage.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static string GetStateBadgeClass(ServerState state)
    {
        return state switch
        {
            ServerState.Started => "text-bg-success",
            ServerState.Stopped => "text-bg-danger",
            ServerState.Timeout => "text-bg-danger",
            _ => "text-bg-warning",
        };
    }

    private string GetStatisticText(int? value)
    {
        if (value is { } notNull)
        {
            return notNull.ToString("N0");
        }

        return this._isLoadingStatistics ? "…" : Resources.DashboardNotAvailable;
    }

    /// <summary>Gets a value indicating whether this panel is the Shared Host's, which has accounts but no world.</summary>
    private static bool SharedHost => HnmoSeasonInstance.IsStandaloneSharedHostEnabled();

    private string GetGuildDetails()
    {
        var details = new List<string>(2);
        if (this._guildStatistics is { } guilds)
        {
            details.Add(string.Format(Resources.DashboardAlliances, guilds.AllianceCount.ToString("N0")));
        }

        if (this._accountStatistics is { } accounts)
        {
            details.Add(string.Format(Resources.DashboardCharacters, accounts.CharacterCount.ToString("N0")));
        }

        return string.Join(" · ", details);
    }

    private async Task LoadStatisticsAsync()
    {
        // The shared panel has no guilds of its own: each season shows them on its own page.
        var accountsTask = this.ReadAccountStatsSafeAsync();
        var guildsTask = SharedHost ? Task.CompletedTask : this.ReadGuildStatsSafeAsync();
        await Task.WhenAll(accountsTask, guildsTask).ConfigureAwait(true);

        this._isLoadingStatistics = false;
        this.LoadChecklist();
        await this.ApplyConfiguredChecklistHintsAsync().ConfigureAwait(true);
        this.LoadTimeZone();
    }

    private async Task ReadAccountStatsSafeAsync()
    {
        try
        {
            this._accountStatistics = await this.ReadOperations.ReadAccountStatisticsAsync(7, default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't load the account statistics.");
        }
    }

    private async Task ReadGuildStatsSafeAsync()
    {
        try
        {
            this._guildStatistics = await this.ReadOperations.ReadGuildStatisticsAsync(default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't load the guild statistics.");
        }
    }

    private void LoadTimeZone()
    {
        try
        {
            this._timeZones = HnmoTime.GetSystemTimeZones();
            var settings = (this.ServiceProvider.GetService(typeof(HNMO.Web.AdminPanel.Services.IHostSettingsService)) as HNMO.Web.AdminPanel.Services.IHostSettingsService)?.Load()
                ?? HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
            this._selectedTimeZoneId = settings?.TimeZoneId ?? string.Empty;
            this._testAccountReviewAccounts = settings?.TestAccountReviewAccounts ?? [];
            if (settings is not null)
            {
                var seasons = new List<string>(4);
                if (settings.SeasonSixEnabled) { seasons.Add("6.3"); }
                if (settings.SeasonNineEnabled) { seasons.Add("9"); }
                if (settings.ArenaEnabled) { seasons.Add("Arena"); }
                if (settings.ClassicEnabled) { seasons.Add("0.97d"); }
                this._realEnabledSeasonsSummary = seasons.Count > 0 ? string.Join(" / ", seasons) : null;
                this._realOnlineMode = settings.ShowTailscaleToPlayers ? "Tailscale / Online" : null;
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't load the host timezone.");
        }
    }

    private async Task OnTimeZoneChanged(ChangeEventArgs args)
    {
        var value = (args.Value?.ToString() ?? string.Empty).Trim();
        if (!HostSettings.IsValidTimeZoneId(value))
        {
            this.Logger.LogWarning("Rejected invalid host timezone '{TimeZoneId}'.", value);
            return;
        }

        this._selectedTimeZoneId = value;
        this._timeZoneSaved = false;
        this._timeZoneSaveFailed = false;
        try
        {
            if (this.ServiceProvider.GetService(typeof(HNMO.Web.AdminPanel.Services.IHostSettingsService)) as HNMO.Web.AdminPanel.Services.IHostSettingsService is { } service)
            {
                var settings = service.Load();
                settings.TimeZoneId = value;
                await service.SaveAsync(settings, string.Empty).ConfigureAwait(true);
            }
            else
            {
                var path = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
                var settings = HostSettingsStore.LoadOrCreateStrict(path);
                settings.TimeZoneId = value;
                HostSettingsStore.Save(path, settings);
            }

            this._timeZoneSaved = true;
        }
        catch (Exception ex)
        {
            this._timeZoneSaved = false;
            this._timeZoneSaveFailed = true;
            this.Logger.LogWarning(ex, "Couldn't save the host timezone.");
        }
    }

    private static bool IsWelcomeWizardQuery(string uri)
    {
        var queryIndex = uri.IndexOf('?', StringComparison.Ordinal);
        if (queryIndex < 0)
        {
            return false;
        }

        var query = uri[(queryIndex + 1)..];
        var fragmentIndex = query.IndexOf('#', StringComparison.Ordinal);
        if (fragmentIndex >= 0)
        {
            query = query[..fragmentIndex];
        }

        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals("welcome=1", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> TryAutoOpenWizardAsync()
    {
        if (AdminNavigationPreferences.NormalizeRoute(this.Navigation.ToBaseRelativePath(this.Navigation.Uri)) == "host")
        {
            return false;
        }

        var shouldAutoOpen = this._checklist.ShouldAutoOpenOnFirstRun
            || (this._checklist.ShouldPromptWizard && IsWelcomeWizardQuery(this.Navigation.Uri));
        if (!shouldAutoOpen)
        {
            return false;
        }

        if (this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authState
            || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization)
        {
            return false;
        }

        var user = (await authState.GetAuthenticationStateAsync().ConfigureAwait(true)).User;
        if (!(await authorization.AuthorizeAsync(user, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded)
        {
            return false;
        }

        if (this._checklist.PendingFirstRunAutoOpen)
        {
            if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
            {
                this._checklist = wizard.ConsumeFirstRunAutoOpen();
            }
            else
            {
                this._checklist.PendingFirstRunAutoOpen = false;
                this.PersistChecklistFallback();
            }
        }

        this.Navigation.NavigateTo("finish-setup", replace: true);
        return true;
    }

    private async Task ApplyConfiguredChecklistHintsAsync()
    {
        try
        {
            if (this.ServiceProvider.GetService<ISetupWizardService>() is SetupWizardService concrete)
            {
                this._checklist = await concrete.LoadEffectiveChecklistAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't refresh finish-setup checklist hints.");
        }
    }

    private void LoadChecklist()
    {
        try
        {
            if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
            {
                this._checklist = wizard.LoadChecklist();
                return;
            }

            var resolved = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName);
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(resolved);
            backend.EnsureSchema();
            var row = backend.LoadAll(SetupWizardService.ChecklistFeature)
                .FirstOrDefault(r => string.Equals(r.ScopeId, SetupWizardService.ChecklistScope, StringComparison.Ordinal));
            if (row is not null)
            {
                this._checklist = JsonSerializer.Deserialize<SetupWizardChecklistState>(row.PayloadJson) ?? new SetupWizardChecklistState();
                this._checklist.CurrentStep = Math.Clamp(this._checklist.CurrentStep, 1, 5);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't load the finish-setup checklist.");
        }
    }

    private async Task<bool> IsAdministratorAsync()
    {
        if (this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authState
            || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization)
        {
            return false;
        }

        var user = (await authState.GetAuthenticationStateAsync().ConfigureAwait(true)).User;
        return (await authorization.AuthorizeAsync(user, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded;
    }

    private async Task ToggleChecklistItem(string key, bool value)
    {
        if (!await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
        {
            this._checklist = wizard.ToggleChecklistItem(key, value);
            await this.ApplyConfiguredChecklistHintsAsync().ConfigureAwait(true);
            return;
        }

        switch (key)
        {
            case "gameName":
                this._checklist.GameName = value;
                SetupWizardService.UpdateDismissedHint(this._checklist, "gameName", value);
                break;
            case "webAddress":
                this._checklist.WebAddress = value;
                SetupWizardService.UpdateDismissedHint(this._checklist, "webAddress", value);
                break;
            case "seasons": this._checklist.Seasons = value; break;
            case "payments": this._checklist.Payments = value; break;
            case "email":
                this._checklist.Email = value;
                SetupWizardService.UpdateDismissedHint(this._checklist, "email", value);
                break;
            case "safety": this._checklist.Safety = value; break;
        }

        this.PersistChecklistFallback();
    }

    private void SetChecklistHidden(bool hidden)
    {
        this._checklist.ChecklistHidden = hidden;
        if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
        {
            wizard.SaveChecklist(this._checklist);
            return;
        }

        this.PersistChecklistFallback();
    }

    private async Task DismissSetupWizard()
    {
        if (!await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            return;
        }

        if (this.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
        {
            this._checklist = wizard.DismissWizard();
            return;
        }

        this._checklist.WizardDismissed = true;
        this._checklist.PendingFirstRunAutoOpen = false;
        this._checklist.DismissedAtUtc = DateTime.UtcNow;
        this.PersistChecklistFallback();
    }

    private void PersistChecklistFallback()
    {
        try
        {
            var resolved = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName);
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(resolved);
            backend.EnsureSchema();
            var row = new HnmoFeatureRow(
                SetupWizardService.ChecklistFeature,
                SetupWizardService.ChecklistScope,
                JsonSerializer.Serialize(this._checklist),
                DateTime.UtcNow,
                null);
            backend.UpsertBatch([row], []);
        }
        catch (Exception ex)
        {
            this.Logger.LogWarning(ex, "Couldn't save the finish-setup checklist.");
            this._dashboardSaveError = IsVi
                ? "Không thể lưu tiến độ danh sách hoàn tất thiết lập. Vui lòng thử lại."
                : "Could not save the finish-setup checklist progress. Please try again.";
        }
    }

    private void OnServerProviderPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IServerProvider.Servers))
        {
            return;
        }

        this.UnsubscribeFromServers();
        this.SubscribeToServers();
        _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
    }

    private void OnServerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
    }

    private void SubscribeToServers()
    {
        this._servers = this.ServerProvider.Servers;
        foreach (var server in this._servers)
        {
            server.PropertyChanged += this.OnServerPropertyChanged;
        }
    }

    private void UnsubscribeFromServers()
    {
        foreach (var server in this._servers)
        {
            server.PropertyChanged -= this.OnServerPropertyChanged;
        }
    }

    /// <summary>What the first draw of the dashboard loaded, for the live page (<see cref="FirstDraw"/>).</summary>
    private sealed record DashboardDraw(
        AccountStatistics? AccountStatistics,
        GuildStatistics? GuildStatistics,
        SetupWizardChecklistState Checklist,
        WeeklyAdminGiftReport? WeeklyAdminGifts,
        string? AuditChainWarning,
        string? AuditChainUnknown,
        IReadOnlyCollection<string> TestAccountReviewAccounts,
        bool ShowBannedWordsMigrationNotice,
        IReadOnlyCollection<TimeZoneInfo> TimeZones,
        string SelectedTimeZoneId,
        bool IsAdministrator,
        bool ShowAdvancedTools);
}
