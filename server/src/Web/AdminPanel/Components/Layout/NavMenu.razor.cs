// <copyright file="NavMenu.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Layout;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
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
    private bool _isDisposed;

    private bool _collapseNavMenu = true;

    private bool _isLoadingConfig = true;

    private int _isLoadingConfigInProgress;

    private bool _onlyShowSetup;

    private int _availableConfigUpdates;

    private IReadOnlySet<string> _allowedPolicies = new HashSet<string>();

    private AdminNavigationPreferences? _prefs;

    private HostSettings _hostSettings = new();

    private HnmoHostMode _hostMode = HnmoHostMode.AllInOne;

    private IHubFeatureGate? _featureGate;

    private string _gameName = HNMO.GameLogic.PlugIns.GameNameConfiguration.DefaultName;

    private string _brandInitial = "H";

    private const string PlayersGroupId = "players";

    private const string SystemGroupId = "system";

    private const string DashboardGroupId = "dashboard";

    private static readonly HashSet<string> SharedHostAllowedGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        "dashboard",
        "profile",
        "shared",
        "system",
        "help",
    };

    private static readonly HashSet<string> SharedHostHiddenDashboardRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "logged-in",
        "economy-dashboard",
    };

    private static readonly HashSet<string> SharedHostHiddenSystemRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "maintenance-tools",
        "state-retention",
        "connection-limits",
        "login-limits",
        "test-tools",
        "import-server",
        "plugins",
        "setup",
        "network-analyzer",
        "config-captions",
        "create-game-server",
        "create-connect-server",
    };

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
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }

    /// <summary>Gets a value indicating whether only the Setup link and the pages without a database are shown.</summary>
    private bool IsLimitedMenu => !this.IsSharedHostMode && (this._isLoadingConfig || this._onlyShowSetup);

    private bool IsSharedHostMode => this._hostMode == HnmoHostMode.Shared;

    private bool IsStandaloneRealmPanel => this._hostMode == HnmoHostMode.Realm;

    private string SharedHostSettingsHref => this.BuildSharedHostSettingsUrl("accounts");

    private string? CurrentSharedHostRedirectHref =>
        this.IsStandaloneRealmPanel && SeasonPanels.IsSharedHostSettingsRoute(this.CurrentPath)
            ? this.BuildSharedHostSettingsUrl(this.CurrentPath)
            : null;

    /// <summary>Gets a value indicating whether the generic data editors are linked (Administrator, configuration loaded).</summary>
    private bool ShowsRawEditors => !this.IsSharedHostMode
        && !this.IsLimitedMenu
        && this.GameConfigurationId is not null
        && this._allowedPolicies.Contains(AdminPolicies.Administrator);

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

            // A raw data editor opens the group which lists it.
            return this.GameConfigurationId is { } gameConfigurationId
                ? ConfigNavMenu.GroupOf(path, AdminNavCatalog.Groups.Select(g => g.Id), gameConfigurationId)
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

        if (this.IsSharedHostMode)
        {
            if (!SharedHostAllowedGroups.Contains(entry.GroupId))
            {
                return false;
            }

            if (string.Equals(entry.GroupId, DashboardGroupId, StringComparison.OrdinalIgnoreCase)
                && SharedHostHiddenDashboardRoutes.Contains(entry.Route))
            {
                return false;
            }

            if (string.Equals(entry.GroupId, SystemGroupId, StringComparison.OrdinalIgnoreCase)
                && SharedHostHiddenSystemRoutes.Contains(entry.Route))
            {
                return false;
            }

            return true;
        }

        if (this.IsStandaloneRealmPanel && SeasonPanels.IsSharedHostSettingsRoute(entry.Route))
        {
            return false;
        }

        return !this.IsLimitedMenu || AvailableWithoutConfigurationRoutes.Contains(entry.Route);
    }

    /// <summary>Whether a group shows its pages: the user's own choice, else open for the Dashboard and the
    /// current page's group (and every group while the short menu without a database is shown).</summary>
    private IReadOnlyList<NavEntry> RawEditorsOf(string groupId) =>
        this.ShowsRawEditors && this.GameConfigurationId is { } gameConfigurationId
            ? ConfigNavMenu.EntriesFor(groupId, gameConfigurationId)
            : [];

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
        this.IsSharedHostMode
            ? [AdminNavScopeBadge.Shared]
            : new[] { AdminNavScopeBadge.Shared, AdminNavScopeBadge.ThisSeason }
                .Concat(AdminNavCatalog.Entries.Where(this.IsVisible).Select(AdminNavScopeBadge.For))
                .DistinctBy(b => b.Kind)
                .ToList();

    /// <summary>Gets the season of this panel; pages for other seasons only are left out or marked.</summary>
    private string Season { get; set; } = HNMO.Interfaces.HnmoSeasonInstance.Current;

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
        if (this._prefs is not null)
        {
            this._prefs.Changed -= this.OnPreferencesChanged;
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
        this._hostSettings = this.LoadHostSettingsSafe();
        this.ResolveSeasonAndHostMode();
        await this.LoadAllowedPoliciesAsync().ConfigureAwait(true);
        this._gameName = await AdminHostBranding.ResolveHostNameAsync(this.ServiceProvider).ConfigureAwait(false);
        this._brandInitial = this._gameName[0].ToString().ToUpperInvariant();

        if (this.IsSharedHostMode)
        {
            this._onlyShowSetup = false;
            this._isLoadingConfig = false;
        }

        await base.OnInitializedAsync().ConfigureAwait(false);
        this.SetupService.DatabaseInitialized += this.OnDatabaseInitializedAsync;
        this.UpdateService.UpdatesInstalled += this.OnUpdatesInstalledAsync;
        this.NavigationManager.LocationChanged += this.OnLocationChanged;
        this.FeatureGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        if (!this.IsSharedHostMode)
        {
            _ = Task.Run(async () =>
            {
                await this.LoadGameConfigurationAsync().ConfigureAwait(false);
                await this.CheckForUpdatesAsync().ConfigureAwait(false);
            });
        }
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
        if (this.IsSharedHostMode)
        {
            await this.RenderIfAliveAsync(() =>
            {
                this.GameConfigurationId = null;
                this._onlyShowSetup = false;
                this._isLoadingConfig = false;
            }).ConfigureAwait(false);
            return;
        }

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
                this.GameConfigurationId = gameConfigurationId;
                this._onlyShowSetup = gameConfigurationId is null;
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
            await this.InvokeAsync(() =>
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
        _ = this.RenderIfAliveAsync(static () => { });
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

    private HostSettings LoadHostSettingsSafe()
    {
        try
        {
            return (this.ServiceProvider.GetService(typeof(IHostSettingsService)) as IHostSettingsService)?.Load() ?? new HostSettings();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return new HostSettings();
        }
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

    private void ResolveSeasonAndHostMode()
    {
        var explicitSeason = this.ServiceProvider.GetService<AdminPanelSeason>()?.Season;
        var cliOrEnvMode = SafeResolveHostMode();
        if (!string.IsNullOrWhiteSpace(explicitSeason))
        {
            if (string.Equals(explicitSeason, "shared", StringComparison.OrdinalIgnoreCase))
            {
                this.Season = "shared";
                this._hostMode = HnmoHostMode.Shared;
                return;
            }

            this.Season = explicitSeason;
            this._hostMode = cliOrEnvMode == HnmoHostMode.Realm || this._hostSettings.StandaloneSharedHostMode
                ? HnmoHostMode.Realm
                : HnmoHostMode.AllInOne;
            return;
        }

        if (cliOrEnvMode == HnmoHostMode.Shared)
        {
            this.Season = "shared";
            this._hostMode = HnmoHostMode.Shared;
            return;
        }

        this.Season = HnmoSeasonInstance.Current;
        this._hostMode = cliOrEnvMode == HnmoHostMode.Realm || this._hostSettings.StandaloneSharedHostMode
            ? HnmoHostMode.Realm
            : HnmoHostMode.AllInOne;
    }

    private string BuildSharedHostSettingsUrl(string relativeRoute)
    {
        var scheme = "http";
        var host = "127.0.0.1";
        if (Uri.TryCreate(this.NavigationManager.Uri, UriKind.Absolute, out var uri))
        {
            scheme = uri.Scheme;
            host = uri.Host;
        }

        var settings = this._hostSettings.StandaloneSharedHostMode
            ? this._hostSettings
            : new HostSettings
            {
                AdminPort = this._hostSettings.AdminPort,
                StandaloneSharedHostMode = true,
            };

        return SeasonPanels.SharedHostSettingsUrl(this.Season, settings, scheme, host, relativeRoute);
    }
}
