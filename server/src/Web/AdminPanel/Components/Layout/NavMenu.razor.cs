// <copyright file="NavMenu.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Layout;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Navigation menu of the admin panel.
/// </summary>
public partial class NavMenu : IDisposable
{
    private readonly PageLanguage _language = new();

    private const string FirstDrawName = "menu";

    /// <summary>How long the page waits for the menu's entries before it shows the short menu meanwhile.</summary>
    private static readonly TimeSpan MenuWait = TimeSpan.FromSeconds(1);

    private bool _isDisposed;

    private IDisposable? _firstDraw;

    private bool _collapseNavMenu = true;

    private bool _isLoadingConfig = true;

    private int _isLoadingConfigInProgress;

    private bool _onlyShowSetup;

    private int _availableConfigUpdates;

    private IReadOnlySet<string> _allowedPolicies = new HashSet<string>();

    private AdminNavigationPreferences? _prefs;

    private AdminUserUiPreferencesService? _uiPrefs;

    private string? _currentUserKey;

    private string? _advancedToolsSaveError;

    private bool _showAdvancedTools;

    private HostBrandState? _brandState;

    private IHubFeatureGate? _featureGate;

    private string _gameName = HNMO.Interfaces.HostBrandSettings.DefaultName;

    private string _brandInitial = "H";

    private string _logoUrl = string.Empty;

    private const string SystemGroupId = "system";

    private const string DashboardGroupId = "start-here";

    private const string AdvancedRawGroupId = "advanced-raw";

    /// <summary>
    /// The pages which work before the game configuration is loaded or set up (no database yet).
    /// The menu shows only these, next to the Setup link, while it is loading or setup is needed.
    /// </summary>
    private static readonly HashSet<string> AvailableWithoutConfigurationRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "seasons",
        "users",
        "api-keys",
        "discord",
        "server-logs",
        "server-control",
        "host-settings",
        "domain-https",
        "server-plan",
        "logging-configuration",
        "network-analyzer",
    };

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private AdminNavigationPreferences Preferences
    {
        get
        {
            if (this._prefs is null)
            {
                this._prefs = this.ServiceProvider.GetService<AdminNavigationPreferences>() ?? new AdminNavigationPreferences();
                this._prefs.Changed += this.OnPreferencesChanged;
            }

            return this._prefs;
        }
    }

    private void OnPreferencesChanged()
    {
        if (!this._isDisposed)
        {
            _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
        }
    }

    /// <summary>Gets a value indicating whether only the Setup link and the pages without a database are shown.</summary>
    private bool IsLimitedMenu => this._isLoadingConfig || this._onlyShowSetup;

    /// <summary>Gets a value indicating whether the current user may toggle advanced raw-data tools.</summary>
    private bool CanToggleAdvancedTools =>
        this._allowedPolicies.Contains(AdminPolicies.Administrator)
        && this._currentUserKey is not null
        && this._uiPrefs is not null;

    /// <summary>Gets a value indicating whether the current admin enabled advanced raw-data tools.</summary>
    private bool ShowAdvancedTools => this._showAdvancedTools;

    /// <summary>Gets a value indicating whether the generic data editors are linked (Administrator, configuration loaded, and user switch ON).</summary>
    private bool ShowsRawEditors => !this.IsLimitedMenu
        && this.GameConfigurationId is not null
        && this._allowedPolicies.Contains(AdminPolicies.Administrator)
        && this.ShowAdvancedTools;

    private void RefreshShowAdvancedTools() =>
        this._showAdvancedTools = this.CanToggleAdvancedTools
            && this._uiPrefs!.GetShowAdvancedTools(this._currentUserKey);

    private void OnUiPreferencesChanged(string userKey)
    {
        if (this._isDisposed || !string.Equals(userKey, this._currentUserKey, StringComparison.Ordinal))
        {
            return;
        }

        this.RefreshShowAdvancedTools();
        try
        {
            _ = this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // The circuit was closed before the callback ran.
        }
    }

    private void OnShowAdvancedToolsChanged(ChangeEventArgs args)
    {
        if (!this.CanToggleAdvancedTools)
        {
            return;
        }

        var enabled = args.Value is bool flag
            ? flag
            : string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (this._uiPrefs!.SetShowAdvancedTools(this._currentUserKey, enabled))
        {
            this._advancedToolsSaveError = null;
            this.RefreshShowAdvancedTools();
        }
        else
        {
            this._advancedToolsSaveError = L(
                "Could not save this preference. Check save folder permissions.",
                "Không thể lưu tùy chọn này. Hãy kiểm tra quyền ghi thư mục save.");
        }
    }

    private string CurrentPath
    {
        get
        {
            try
            {
                return AdminNavigationPreferences.NormalizeRoute(this.NavigationManager.ToBaseRelativePath(this.NavigationManager.Uri));
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }
    }

    /// <summary>Gets the menu group of the current page: it is open unless the user closed it.</summary>
    private string? CurrentGroupId
    {
        get
        {
            var path = this.CurrentPath;
            if (AdminNavCatalog.FindGroupOf(path) is { } group)
            {
                return group.Id;
            }

            // A raw data editor opens the gated "Advanced: raw data" group when visible.
            return this.ShowsRawEditors && this.GameConfigurationId is { } gameConfigurationId
                && ConfigNavMenu.GroupOf(path, ConfigNavMenu.RawEditorAreas.Select(a => a.AreaId), gameConfigurationId) is not null
                ? AdvancedRawGroupId
                : null;
        }
    }

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    /// <summary>Whether a menu page is shown: the person may open it (i128), it exists in this deployment,
    /// and it works in the current state (no database yet: only the pages that need none).</summary>
    private IHubFeatureGate FeatureGate =>
        this._featureGate ??= this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private bool IsVisible(AdminNavEntry entry)
    {
        if (!AdminNavAccess.IsVisible(entry, this._allowedPolicies, this.IsNetworkAnalyzerAvailable, this.Season, this.FeatureGate))
        {
            return false;
        }

        return !this.IsLimitedMenu || AvailableWithoutConfigurationRoutes.Contains(entry.Route);
    }

    /// <summary>Whether a group shows its pages: the user's own choice, else open for the Dashboard and the
    /// current page's group (and every group while the short menu without a database is shown).</summary>
    private bool IsGroupOpen(string groupId) =>
        this.Preferences.IsGroupOpen(groupId, this.IsLimitedMenu || groupId == DashboardGroupId || groupId == this.CurrentGroupId);

    private void ToggleGroup(string groupId) =>
        this.Preferences.SetGroupOpen(groupId, !this.IsGroupOpen(groupId));

    [Inject]
    private IMigratableDatabaseContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private SetupService SetupService { get; set; } = null!;

    [Inject]
    private DataUpdateService UpdateService { get; set; } = null!;

    [Inject]
    private NavigationHistory NavigationHistory { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    /// <summary>
    /// Gets or sets a value indicating whether the network analyzer is available. It needs the
    /// servers in the same process, so it's only registered in the all-in-one deployment.
    /// </summary>
    /// <remarks>
    /// It's determined once, because the menu also renders when its background loading completes,
    /// which can be after the services of the closed connection were disposed.
    /// </remarks>
    private bool IsNetworkAnalyzerAvailable { get; set; }

    /// <summary>Gets the legend under the menu: shared, this season, and the one-season badges of the shown pages.</summary>
    private IReadOnlyList<AdminNavScopeBadge> LegendBadges =>
        new[] { AdminNavScopeBadge.Shared, AdminNavScopeBadge.ThisSeason }
            .Concat(AdminNavCatalog.Entries.Where(this.IsVisible).Select(AdminNavScopeBadge.For))
            .DistinctBy(b => b.Kind)
            .ToList();

    /// <summary>Gets the season of this panel; pages for other seasons only are left out or marked.</summary>
    private string Season { get; set; } = HNMO.Interfaces.HnmoSeasonInstance.Current;

    /// <summary>Gets the Shared Host's panel when this is the panel of a season next to it.</summary>
    private SeasonPanel? SharedHostPanel { get; set; }

    private Guid? GameConfigurationId { get; set; }

    /// <summary>
    /// Gets the class for the entries of the navigation menu.
    /// "collapse" is a class of bootstrap which hides it.
    /// In our CSS we also define to show it anyway, if the width sufficient.
    /// </summary>
    private string NavMenuCssClass => this._collapseNavMenu ? "collapse" : string.Empty;

    /// <inheritdoc />
    public void Dispose()
    {
        this._isDisposed = true;
        this._firstDraw?.Dispose();
        if (this._prefs is not null)
        {
            this._prefs.Changed -= this.OnPreferencesChanged;
        }

        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed -= this.OnUiPreferencesChanged;
        }

        if (this._brandState is not null)
        {
            this._brandState.Changed -= this.OnBrandStateChanged;
        }

        this.SetupService.DatabaseInitialized -= this.OnDatabaseInitializedAsync;
        this.UpdateService.UpdatesInstalled -= this.OnUpdatesInstalledAsync;
        this.NavigationManager.LocationChanged -= this.OnLocationChanged;
        if (this._featureGate is not null)
        {
            this._featureGate.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this.IsNetworkAnalyzerAvailable = this.ServiceProvider.GetService(typeof(IPacketCaptureService)) is not null;
        this.Season = AdminPanelSeason.Of(this.ServiceProvider);
        this.SharedHostPanel = SeasonPanels.SharedHostOfSeason(
            SeasonPanels.ForServices(this.ServiceProvider, this.NavigationManager.BaseUri, this.NavigationManager.Uri));
        this._uiPrefs = this.ServiceProvider.GetService<AdminUserUiPreferencesService>();
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed += this.OnUiPreferencesChanged;
        }

        this._brandState = this.ServiceProvider.GetService<HostBrandState>();
        if (this._brandState is not null)
        {
            this._brandState.Changed += this.OnBrandStateChanged;
        }

        // Before the first await: the live page then draws the same menu as the first draw, not "Loading…" again.
        this._firstDraw = FirstDraw.Keep(
            this.ServiceProvider,
            FirstDrawName,
            () => this._isLoadingConfig || this._onlyShowSetup
                ? null
                : new MenuDraw(this.GameConfigurationId, this._availableConfigUpdates, this._allowedPolicies, this._currentUserKey, this._gameName, this._brandInitial, this._logoUrl));
        var restored = FirstDraw.Take<MenuDraw>(this.ServiceProvider, FirstDrawName);
        if (restored is not null)
        {
            this.GameConfigurationId = restored.GameConfigurationId;
            this._availableConfigUpdates = restored.AvailableConfigUpdates;
            this._allowedPolicies = restored.AllowedPolicies;
            this._currentUserKey = restored.CurrentUserKey;
            this._gameName = restored.GameName;
            this._brandInitial = restored.BrandInitial;
            this._logoUrl = restored.LogoUrl;
            this._isLoadingConfig = false;
            this.RefreshShowAdvancedTools();
        }

        await this.LoadAllowedPoliciesAsync().ConfigureAwait(true);
        this.RefreshShowAdvancedTools();
        await this.RefreshHostBrandAsync().ConfigureAwait(true);

        await base.OnInitializedAsync().ConfigureAwait(false);
        this.SetupService.DatabaseInitialized += this.OnDatabaseInitializedAsync;
        this.UpdateService.UpdatesInstalled += this.OnUpdatesInstalledAsync;
        this.NavigationManager.LocationChanged += this.OnLocationChanged;
        this.FeatureGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        var entries = Task.Run(this.LoadGameConfigurationAsync);
        _ = Task.Run(async () =>
        {
            await entries.ConfigureAwait(false);
            await this.CheckForUpdatesAsync().ConfigureAwait(false);
        });

        // The first draw: the database normally answers in milliseconds, and the page then comes with the whole menu at
        // once. When it doesn't answer, the page comes without it. A live page which got the menu waits for nothing.
        if (this._firstDraw is not null && restored is null)
        {
            await Task.WhenAny(entries, Task.Delay(MenuWait)).ConfigureAwait(false);
        }
    }

    private async Task RefreshHostBrandAsync()
    {
        var snapshot = await HostBrandResolver.LoadAsync(
            this.ServiceProvider.GetService<IHostSettingsService>(),
            this.ServiceProvider.GetService<IPersistenceContextProvider>(),
            this._brandState,
            this.FeatureGate).ConfigureAwait(false);
        this._gameName = snapshot.EffectiveName;
        this._brandInitial = snapshot.Monogram;
        this._logoUrl = snapshot.AdminLogoUrl;
    }

    private void OnBrandStateChanged()
    {
        if (this._isDisposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, async () =>
        {
            await this.RefreshHostBrandAsync().ConfigureAwait(true);
            this.StateHasChanged();
        });
    }

    /// <summary>
    /// Works out which pages' policies the signed-in person passes, so the menu only lists pages they can open.
    /// Without an authentication state (e.g. a test host) only the pages without a policy are listed.
    /// </summary>
    private async Task LoadAllowedPoliciesAsync()
    {
        if (this.AuthenticationStateTask is null
            || this.ServiceProvider.GetService(typeof(IAuthorizationService)) is not IAuthorizationService authorization)
        {
            this._allowedPolicies = new HashSet<string>();
            return;
        }

        var state = await this.AuthenticationStateTask.ConfigureAwait(true);
        this._currentUserKey = AdminUserUiPreferencesService.ResolveUserKey(state.User);
        this._allowedPolicies = await AdminNavAccess.AllowedPoliciesAsync(authorization, state.User).ConfigureAwait(true);
    }

    private async ValueTask OnUpdatesInstalledAsync()
    {
        this._availableConfigUpdates = 0;
        _ = Task.Run(this.CheckForUpdatesAsync);
    }

    private async ValueTask OnDatabaseInitializedAsync()
    {
        // We have to reload, because the old links are not correct anymore.
        this.GameConfigurationId = null;
        await this.LoadGameConfigurationAsync().ConfigureAwait(false);
        await this.CheckForUpdatesAsync().ConfigureAwait(false);
    }

    private async Task LoadGameConfigurationAsync()
    {
        if (this.GameConfigurationId is not null
            || this._isDisposed
            || Interlocked.CompareExchange(ref this._isLoadingConfigInProgress, 1, 0) != 0)
        {
            return;
        }

        if (!this._isLoadingConfig)
        {
            await this.RenderIfAliveAsync(() => this._isLoadingConfig = true).ConfigureAwait(false);
        }

        Guid? gameConfigurationId = null;
        try
        {
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (await this.PersistenceContextProvider.CanConnectToDatabaseAsync(cts.Token).ConfigureAwait(true)
                && await this.PersistenceContextProvider.DatabaseExistsAsync(cts.Token).ConfigureAwait(true))
            {
                using var context = this.PersistenceContextProvider.CreateNewConfigurationContext();
                gameConfigurationId = await context.GetDefaultGameConfigurationIdAsync(cts.Token).ConfigureAwait(true);
            }
        }
        catch
        {
            gameConfigurationId = null;
        }
        finally
        {
            Interlocked.Exchange(ref this._isLoadingConfigInProgress, 0);
            await this.RenderIfAliveAsync(() =>
            {
                // The Shared Host never has a world of its own (its database can still hold the old copy of one): its
                // menu isn't waiting for a setup and counts no updates of game data.
                var sharedHost = HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled();
                this.GameConfigurationId = sharedHost ? null : gameConfigurationId;
                this._onlyShowSetup = gameConfigurationId is null && !sharedHost;
                this._isLoadingConfig = false;
            }).ConfigureAwait(false);
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (this._isDisposed)
        {
            return;
        }

        var availableUpdates = 0;
        try
        {
            if (this.GameConfigurationId is not null)
            {
                var updates = await this.UpdateService.DetermineAvailableUpdatesAsync().ConfigureAwait(false);
                availableUpdates = updates.Count;
            }
        }
        catch
        {
            availableUpdates = 0;
        }
        finally
        {
            // Only a changed count needs a new render of the (long) menu.
            if (availableUpdates != this._availableConfigUpdates)
            {
                await this.RenderIfAliveAsync(() => this._availableConfigUpdates = availableUpdates).ConfigureAwait(true);
            }
        }
    }

    /// <summary>
    /// Applies a state change and renders the menu on the dispatcher, unless the menu or the
    /// services of its connection have already been disposed.
    /// </summary>
    /// <remarks>
    /// The background loading can finish after the browser tab was closed; creating new child
    /// components in that render would resolve services from the disposed provider.
    /// </remarks>
    /// <param name="update">The state change to apply before rendering.</param>
    private async Task RenderIfAliveAsync(Action update)
    {
        if (this._isDisposed)
        {
            return;
        }

        try
        {
            await this._language.InvokeAsync(this.InvokeAsync, () =>
            {
                if (this._isDisposed)
                {
                    return;
                }

                // A disposed service provider means that the connection is gone; rendering new
                // child components (e.g. NavLink) would fail on service injection.
                _ = this.ServiceProvider.GetService(typeof(NavigationManager));
                update();
                this.StateHasChanged();
            }).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The connection was closed while the background loading was running.
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._isDisposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, async () =>
        {
            if (this._isDisposed)
            {
                return;
            }

            await this.RefreshHostBrandAsync().ConfigureAwait(true);
            this.StateHasChanged();
        });
    }

    private void ToggleNavMenu()
    {
        this._collapseNavMenu = !this._collapseNavMenu;
    }

    private void OnLocationChanged(object? sender, Microsoft.AspNetCore.Components.Routing.LocationChangedEventArgs e)
    {
        // On small screens the menu covers the page, so it closes again after a link was chosen.
        // The group of the new page opens, so the menu is rendered again in any case.
        this._collapseNavMenu = true;
        if (!this._isDisposed)
        {
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    /// <summary>What the first draw of the menu loaded, for the live page (<see cref="FirstDraw"/>).</summary>
    private sealed record MenuDraw(
        Guid? GameConfigurationId,
        int AvailableConfigUpdates,
        IReadOnlySet<string> AllowedPolicies,
        string? CurrentUserKey,
        string GameName,
        string BrandInitial,
        string LogoUrl);
}
