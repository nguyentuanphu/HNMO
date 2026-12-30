// <copyright file="ConfigurationSearch.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Layout;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Header search for pages, guide articles, items, accounts and configuration properties. It offers only what the
/// signed-in person may open, with the same check as the menu (<see cref="AdminNavAccess"/>, i128).
/// </summary>
public partial class ConfigurationSearch : IDisposable
{
    private readonly PageLanguage _language = new();

    private const int MinimumSearchLength = 2;
    private const int MaximumResults = 15;

    private readonly Debouncer _searchDebouncer = new(200);
    private readonly List<ConfigurationSearchEntry> _searchResults = new();

    private bool _isLoading;
    private string _searchText = string.Empty;
    private IReadOnlyList<ConfigurationSearchEntry> _searchEntries = Array.Empty<ConfigurationSearchEntry>();
    private IReadOnlySet<string> _allowedPolicies = new HashSet<string>();
    private bool _networkAnalyzerAvailable;
    private IHubFeatureGate? _featureGate;
    private AdminUserUiPreferencesService? _uiPrefs;
    private string? _currentUserKey;
    private bool _showAdvancedTools;
    private bool _disposed;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private ConfigurationSearchIndexCache SearchIndexCache { get; set; } = null!;

    [Inject]
    private ILogger<ConfigurationSearch> Logger { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private NavigationHistory NavigationHistory { get; set; } = null!;

    [Inject]
    private SetupService SetupService { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed = true;
        this.SetupService.DatabaseInitialized -= this.OnDatabaseInitializedAsync;
        if (this._featureGate is not null)
        {
            this._featureGate.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
        }

        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed -= this.OnUiPreferencesChanged;
        }

        this._searchDebouncer.Dispose();
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this.SetupService.DatabaseInitialized += this.OnDatabaseInitializedAsync;
        this._featureGate = this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        this._featureGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        this._uiPrefs = this.ServiceProvider.GetService<AdminUserUiPreferencesService>();
        if (this._uiPrefs is not null)
        {
            this._uiPrefs.Changed += this.OnUiPreferencesChanged;
        }

        this._networkAnalyzerAvailable = this.ServiceProvider.GetService<IPacketCaptureService>() is not null;
        if (this.AuthenticationStateTask is { } stateTask
            && this.ServiceProvider.GetService<IAuthorizationService>() is { } authorization)
        {
            var state = await stateTask.ConfigureAwait(true);
            this._currentUserKey = AdminUserUiPreferencesService.ResolveUserKey(state.User);
            this._showAdvancedTools = this._uiPrefs?.GetShowAdvancedTools(this._currentUserKey) ?? false;
            this._allowedPolicies = await AdminNavAccess.AllowedPoliciesAsync(authorization, state.User).ConfigureAwait(true);
        }

        if (!this.RendererInfo.IsInteractive)
        {
            return;
        }

        if (this.SearchIndexCache.IsLoaded)
        {
            this._searchEntries = this.SearchIndexCache.Entries;
        }
        else
        {
            this._isLoading = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await this.SearchIndexCache.EnsureLoadedAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Errors are logged inside EnsureLoadedAsync
                }
                finally
                {
                    await this.InvokeAsync(() =>
                    {
                        this._searchEntries = this.SearchIndexCache.Entries;
                        this._isLoading = false;
                        this.StateHasChanged();
                    }).ConfigureAwait(false);
                }
            });
        }
    }

    private static int CalculateScore(ConfigurationSearchEntry entry, string normalizedQuery, IReadOnlyList<string> queryParts)
    {
        if (queryParts.Count == 0 || !queryParts.All(part => entry.NormalizedHaystack.Contains(part, StringComparison.OrdinalIgnoreCase)))
        {
            return int.MaxValue;
        }

        var score = 100;
        if (entry.NormalizedCaption.StartsWith(normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            score -= 60;
        }
        else if (entry.NormalizedCaption.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            score -= 45;
        }
        else
        {
            // Caption does not contain the query, no score adjustment needed.
        }

        if (entry.NormalizedHaystack.StartsWith(normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            score -= 20;
        }

        score += entry.Path.Length / 64;
        return score;
    }

    private static string Normalize(string value)
    {
        return HostFaqCatalog.NormalizeText(value);
    }

    private void OnSearchFocus(FocusEventArgs e)
    {
        this.Logger.LogDebug("Search input focused, event type: {EventType}", e.Type);
        _ = this.UpdateSearchResultsAsync();
    }

    private Task OnSearchInputAsync()
    {
        _ = this._searchDebouncer.DebounceAsync(async token =>
        {
            if (!token.IsCancellationRequested)
            {
                await this.InvokeAsync(async () =>
                {
                    await this.UpdateSearchResultsAsync().ConfigureAwait(true);
                    this.StateHasChanged();
                }).ConfigureAwait(false);
            }
        });

        return Task.CompletedTask;
    }

    private async Task OnSearchBlurAsync(FocusEventArgs e)
    {
        this.Logger.LogDebug("Search input blurred, event type: {EventType}", e.Type);
        await Task.Delay(100).ConfigureAwait(true);
        this._searchResults.Clear();
    }

    private Task OnSearchKeyDownAsync(KeyboardEventArgs args)
    {
        if (string.Equals(args.Key, "Escape", StringComparison.Ordinal))
        {
            this._searchText = string.Empty;
            this._searchResults.Clear();
        }
        else if (string.Equals(args.Key, "Enter", StringComparison.Ordinal)
                 && this._searchResults.FirstOrDefault() is { } firstResult)
        {
            this.NavigateToResult(firstResult);
        }
        else
        {
            // Other keys are not handled.
        }

        return Task.CompletedTask;
    }

    private async ValueTask OnDatabaseInitializedAsync()
    {
        this._searchEntries = Array.Empty<ConfigurationSearchEntry>();
        this._searchResults.Clear();
        await this._language.InvokeAsync(this.InvokeAsync, this.StateHasChanged).ConfigureAwait(false);
    }

    private async Task UpdateSearchResultsAsync()
    {
        this._searchResults.Clear();
        var rawQuery = this._searchText.Trim();
        var normalizedQuery = Normalize(this._searchText);
        if (normalizedQuery.Length < MinimumSearchLength)
        {
            return;
        }

        // 1. Admin Panel Pages (EN & VI titles + one-line descriptions): only those the menu shows this person.
        var pageTag = L("Page", "Trang");
        var season = AdminPanelSeason.Of(this.ServiceProvider);
        foreach (var page in AdminNavCatalog.Search(rawQuery, 5, e => AdminNavAccess.IsVisible(e, this._allowedPolicies, this._networkAnalyzerAvailable, season, this._featureGate)))
        {
            var url = string.IsNullOrEmpty(page.Route) ? "/" : page.Route;
            this._searchResults.Add(new ConfigurationSearchEntry(
                $"[{pageTag}] {page.LocalizedTitle}",
                page.LocalizedDescription,
                url,
                page.LocalizedTitle,
                page.LocalizedTitle));
        }

        // 2. Admin Guide & Recipes
        var guideTag = L("Guide", "Hướng dẫn");
        foreach (var article in this.CanOpen("admin-guide") ? AdminGuideCatalog.Search(rawQuery).Take(3) : [])
        {
            this._searchResults.Add(new ConfigurationSearchEntry(
                $"[{guideTag}] {article.LocalizedTitle}",
                article.LocalizedSummary,
                $"admin-guide?q={Uri.EscapeDataString(rawQuery)}",
                article.LocalizedTitle,
                article.LocalizedTitle));
        }

        // 2b. Host FAQ & 3-Way Online Guide (diacritic-insensitive + EN/VI synonyms)
        var faqTag = L("FAQ", "Hỏi đáp");
        foreach (var faq in HostFaqCatalog.Search(this._searchText, 4))
        {
            this._searchResults.Add(new ConfigurationSearchEntry(
                $"[{faqTag}] {faq.LocalizedQuestion}",
                faq.LocalizedAnswer,
                faq.TargetRoute,
                HostFaqCatalog.NormalizeText(faq.LocalizedQuestion),
                HostFaqCatalog.NormalizeText(faq.LocalizedQuestion)));
        }

        // 3. Players & Items (safe optional lookup if DataSource is available in DI)
        await this.AddOptionalEntityMatchesAsync(normalizedQuery).ConfigureAwait(true);

        // 4. Configuration Properties
        if (this._searchEntries.Count > 0)
        {
            var queryParts = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var remaining = Math.Max(4, MaximumResults - this._searchResults.Count);
            var configResults = this._searchEntries
                .Select(entry => (Entry: entry, Score: CalculateScore(entry, normalizedQuery, queryParts)))
                .Where(result => result.Score < int.MaxValue && this.CanOpen(result.Entry.Url))
                .OrderBy(result => result.Score)
                .ThenBy(result => result.Entry.Path, StringComparer.Ordinal)
                .Take(remaining)
                .Select(result => result.Entry);

            this._searchResults.AddRange(configResults);
        }
    }

    private async Task AddOptionalEntityMatchesAsync(string query)
    {
        try
        {
            if (this.CanOpen("item-definitions") && !AdminNavAccess.NeedsSeasonPanel("item-definitions") && this.ServiceProvider.GetService<IDataSource<GameConfiguration>>() is { } source)
            {
                var config = await source.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(true);
                var itemTag = L("Item", "Vật phẩm");
                foreach (var item in config.Items
                    .Where(i =>
                        (i.Name.ValueInNeutralLanguage?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (i.Name.ToString()?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                    .Take(3))
                {
                    var localizedName = item.Name.ToString();
                    var label = !string.IsNullOrWhiteSpace(localizedName)
                        ? localizedName
                        : !string.IsNullOrWhiteSpace(item.Name.ValueInNeutralLanguage)
                            ? item.Name.ValueInNeutralLanguage
                            : $"{item.Group}:{item.Number}";
                    this._searchResults.Add(new ConfigurationSearchEntry(
                        $"[{itemTag}] {label}",
                        string.Format(CultureInfo.CurrentCulture, Properties.Resources.ConfigurationSearchItemGroup, item.Group, item.Number) + " · /item-definitions",
                        "item-definitions",
                        label,
                        label));
                }
            }

            if (this.CanOpen("accounts")
                && this.ServiceProvider.GetService<IPersistenceContextProvider>() is { } persistence
                && this.ServiceProvider.GetService<IDataSource<GameConfiguration>>() is { } configSource)
            {
                var config = await configSource.GetOwnerUnlessSharedHostAsync().ConfigureAwait(true);
                using var context = persistence.CreateNewPlayerContext(config!);
                var playerTag = L("Account", "Tài khoản");
                var accounts = await context.SearchAccountsAsync(query, 0, 3).ConfigureAwait(true);
                foreach (var acc in accounts)
                {
                    this._searchResults.Add(new ConfigurationSearchEntry(
                        $"[{playerTag}] {acc.LoginName}",
                        L("Manage account & characters", "Quản lý tài khoản & nhân vật"),
                        "accounts",
                        acc.LoginName,
                        acc.LoginName));
                }
            }
        }
        catch
        {
            // Optional entity quick-search degrades silently during setup or uninitialized DB.
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._disposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, async () =>
        {
            if (this._disposed)
            {
                return;
            }

            await this.UpdateSearchResultsAsync().ConfigureAwait(true);
            this.StateHasChanged();
        });
    }

    private void OnUiPreferencesChanged(string userKey)
    {
        if (this._disposed || !string.Equals(userKey, this._currentUserKey, StringComparison.Ordinal))
        {
            return;
        }

        this._showAdvancedTools = this._uiPrefs?.GetShowAdvancedTools(userKey) ?? false;
        try
        {
            _ = this._language.InvokeAsync(this.InvokeAsync, async () =>
            {
                if (!this._disposed)
                {
                    await this.UpdateSearchResultsAsync().ConfigureAwait(true);
                    this.StateHasChanged();
                }
            });
        }
        catch (ObjectDisposedException)
        {
            // The circuit was closed before the callback ran.
        }
    }

    private bool CanOpen(string url)
        => (!AdminUserUiPreferencesService.IsRawEditorUrl(url) || this._showAdvancedTools)
           && AdminNavAccess.CanOpenUrl(url, this._allowedPolicies, this._featureGate);

    private void NavigateToResult(ConfigurationSearchEntry entry)
    {
        this._searchText = string.Empty;
        this._searchResults.Clear();
        this.NavigationHistory.Clear();
        this.NavigationManager.NavigateTo(entry.Url);
    }
}
