// <copyright file="CashShopCatalog.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// The page which edits the packages and products of the cash shop.
/// </summary>
/// <remarks>
/// The game client shows the catalog of its own script files, so this page only edits the server side
/// of it: what is for sale, which items are delivered and the prices which are charged, while preserving
/// the exact <see cref="CashShopConfiguration"/>, <see cref="CashShopPackage"/> and <see cref="CashShopProduct"/> schema.
/// </remarks>
public partial class CashShopCatalog : ComponentBase, IAsyncDisposable
{
    private const string NoValue = "–";
    private const int CardsPerPage = 18;
    private const int MaxDurationHours = 876_000;
    private const int MostChoicesInASentence = 4;

    private CancellationTokenSource? _disposeCts;
    private IDisposable? _navigationLockDisposable;
    private IContext? _persistenceContext;
    private CashShopConfiguration? _configuration;
    private CashShopPackage? _selectedPackage;
    private IReadOnlyList<ItemDefinition> _gameItems = [];
    private IReadOnlyList<CharacterClass> _characterClasses = [];
    private string _searchText = string.Empty;
    private CashShopCategory _selectedCategory = CashShopCategory.All;
    private CashShopCoinType? _coinFilter;
    private bool _onlyForSale;
    private bool _showAllPackages;
    private int _pageIndex;
    private bool _isLoading = true;
    private bool _isCashShopEnabled;
    private bool _isClassic097d;

    private string? _confirmDeletePackageKey;
    private string? _confirmDeleteProductKey;
    private string? _saveValidationError;

    /// <summary>The open question for all filtered packages: put on sale, take off sale, or none.</summary>
    private bool? _saleQuestion;
    private bool _isSavingSale;

    /// <summary>The numbers of the saved catalog, which stay as they are.</summary>
    private CashShopCatalogNumbers _numbers = new(null);

    private enum CashShopCategory
    {
        All,
        Bundles,
        SealsBoosts,
        EquipmentJewels,
        PetsUtility,
    }

    [Inject]
    private IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JavaScript { get; set; } = null!;

    [Inject]
    private ILogger<CashShopCatalog> Logger { get; set; } = null!;

    /// <summary>Gets or sets an optional override forcing Classic 0.97d catalog defaults in tests.</summary>
    [Parameter]
    public bool? ClassicModeOverride { get; set; }

    private bool IsClassicSeason =>
        this.ClassicModeOverride
        ?? (this._isClassic097d
            || HNMO.GameLogic.PlugIns.ClassicRules.Active
            || CashShopCatalogCheck.IsClassic097dConfiguration(AdminPanelSeason.Of(this.ServiceProvider)));

    private IReadOnlyList<ItemDefinition> PickerDefinitions
    {
        get
        {
            var isSeasonNine = AdminPanelSeason.Of(this.ServiceProvider) == HNMO.Interfaces.HnmoSeasonInstance.SeasonNine;
            var items = this.IsClassicSeason
                ? this._gameItems.Where(CashShopCatalogCheck.IsAllowedInClassic097d)
                : this._gameItems.Where(item => item.IsActive);
            return isSeasonNine
                ? items.ToList()
                : items.Where(item => !(item.Group == 14 && item.Number is 215 or 216)).ToList();
        }
    }

    private IReadOnlyList<CashShopPackage> OrderedPackages => this._configuration is null
        ? []
        : this._configuration.Packages.OrderBy(p => p.PackageSequence).ToList();

    private IReadOnlyList<CashShopPackage> SearchFilteredPackages => this.OrderedPackages
        .Where(p => !this._onlyForSale || p.IsForSale)
        .Where(p => this._coinFilter is null || p.CoinType == this._coinFilter.Value)
        .Where(this.MatchesSearch)
        .ToList();

    private IReadOnlyList<CashShopPackage> FilteredPackages => this._selectedCategory == CashShopCategory.All
        ? this.SearchFilteredPackages
        : this.SearchFilteredPackages.Where(p => CategorizePackage(p) == this._selectedCategory).ToList();

    private IReadOnlyList<CashShopPackage> PackagesToPutOnSale =>
        this.FilteredPackages.Where(p => !p.IsForSale && CashShopCatalogCheck.CanBeSold(p, this.IsClassicSeason)).ToList();

    private IReadOnlyList<CashShopPackage> ReadyToEnablePackages => this._configuration is null
        ? []
        : this.OrderedPackages
            .Where(p => !p.IsForSale
                && CashShopCatalogCheck.CanBeSold(p, this.IsClassicSeason)
                && CashShopCatalogCheck.GetIssues(this._configuration, p, this.IsClassicSeason).Count == 0)
            .ToList();

    private IReadOnlyList<CashShopPackage> PackagesToTakeOffSale =>
        this.FilteredPackages.Where(p => p.IsForSale).ToList();

    private int TotalPages => this._showAllPackages
        ? 1
        : Math.Max(1, (this.FilteredPackages.Count + CardsPerPage - 1) / CardsPerPage);

    private int CurrentPageIndex => Math.Clamp(this._pageIndex, 0, this.TotalPages - 1);

    private IReadOnlyList<CashShopPackage> PagedPackages => this._showAllPackages
        ? this.FilteredPackages
        : this.FilteredPackages.Skip(this.CurrentPageIndex * CardsPerPage).Take(CardsPerPage).ToList();

    private int IssuePackageCount => this._configuration is null
        ? 0
        : this._configuration.Packages.Count(p => CashShopCatalogCheck.GetIssues(this._configuration, p, this.IsClassicSeason).Count > 0);

    private int SellablePackageCount => this._configuration is null
        ? 0
        : this._configuration.Packages.Count(p => CashShopCatalogCheck.IsSellable(p, this.IsClassicSeason));

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this._navigationLockDisposable?.Dispose();
        this._navigationLockDisposable = null;
        await (this._disposeCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        this._disposeCts?.Dispose();
        this._disposeCts = null;

        // The data source is shared, so unsaved changes would be saved by the next page which saves.
        // The navigation handler only catches navigation within the panel, not a closed tab or a reload.
        if (this._persistenceContext?.HasChanges is true)
        {
            await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._navigationLockDisposable = this.NavigationManager.RegisterLocationChangingHandler(this.OnBeforeInternalNavigationAsync);
        base.OnInitialized();
    }

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await (this._disposeCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(true);
        this._disposeCts?.Dispose();
        this._disposeCts = new CancellationTokenSource();
        await this.LoadDataAsync(this._disposeCts.Token).ConfigureAwait(true);
        await base.OnParametersSetAsync().ConfigureAwait(true);
    }

    private static CultureInfo EffectiveUiCulture() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("vi")
            : CultureInfo.GetCultureInfo("en");

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string PackageKey(CashShopPackage package) =>
        package is IIdentifiable id && id.Id != Guid.Empty
            ? id.Id.ToString("N")
            : FormattableString.Invariant($"obj:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(package)}");

    private static string ProductKey(CashShopProduct product) =>
        product is IIdentifiable id && id.Id != Guid.Empty
            ? id.Id.ToString("N")
            : FormattableString.Invariant($"obj:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(product)}");

    private static string GetPackageName(CashShopPackage package) =>
        package.Name.GetTranslation(EffectiveUiCulture()) ?? string.Empty;

    private static string GetSecondaryPackageName(CashShopPackage package)
    {
        var current = GetPackageName(package);
        var isVietnamese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var altCulture = CultureInfo.GetCultureInfo(isVietnamese ? "en" : "vi");
        var alt = isVietnamese
            ? package.Name.ValueInNeutralLanguage
            : package.Name.GetOwnTranslation(altCulture);

        return string.IsNullOrWhiteSpace(alt) || string.Equals(alt, current, StringComparison.Ordinal)
            ? string.Empty
            : alt;
    }

    private static string GetItemName(ItemDefinition item) =>
        item.Name.GetTranslation(EffectiveUiCulture()) is { Length: > 0 } name ? name : L("an item without a name", "vật phẩm chưa có tên");

    private static ItemDefinition? GetPrimaryItem(CashShopPackage package) =>
        package.Products.OrderBy(p => p.PriceSequence).Select(p => p.ItemDefinition).FirstOrDefault(item => item is not null);

    private static CashShopCategory CategorizePackage(CashShopPackage package)
    {
        if (package.IsBundle)
        {
            return CashShopCategory.Bundles;
        }

        var primaryProduct = package.Products.OrderBy(p => p.PriceSequence).FirstOrDefault();
        var item = primaryProduct?.ItemDefinition;
        if (item is null)
        {
            return primaryProduct is { Duration.Ticks: > 0 } ? CashShopCategory.SealsBoosts : CashShopCategory.PetsUtility;
        }

        if (item.Group <= 12
            || (item.Group == 14 && item.Number is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 53 or 96))
        {
            return CashShopCategory.EquipmentJewels;
        }

        if ((item.Group == 13 && item.Number is >= 43 and <= 48 or 52 or >= 62 and <= 65 or >= 93 and <= 96 or >= 103 and <= 105 or >= 116 and <= 121 or 124)
            || (item.Group == 14 && item.Number is >= 70 and <= 90 or >= 97 and <= 100 or >= 140 and <= 144)
            || primaryProduct is { Duration.Ticks: > 0 })
        {
            return CashShopCategory.SealsBoosts;
        }

        return CashShopCategory.PetsUtility;
    }

    private static string GetCategoryTabId(CashShopCategory category) => category switch
    {
        CashShopCategory.Bundles => "cashshop-tab-bundles",
        CashShopCategory.SealsBoosts => "cashshop-tab-seals",
        CashShopCategory.EquipmentJewels => "cashshop-tab-equipment",
        CashShopCategory.PetsUtility => "cashshop-tab-utility",
        _ => "cashshop-tab-all",
    };

    private static string GetCategoryLabel(CashShopCategory category) => category switch
    {
        CashShopCategory.Bundles => L("Bundles", "Gói trọn bộ"),
        CashShopCategory.SealsBoosts => L("Seals & Boosts", "Ấn & Tăng tốc"),
        CashShopCategory.EquipmentJewels => L("Equipment & Jewels", "Trang bị & Ngọc"),
        CashShopCategory.PetsUtility => L("Pets & Utility", "Thú nuôi & Tiện ích"),
        _ => L("All", "Tất cả"),
    };

    private static string GetCoinBadgeClass(CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinP => "cashshop-coin-badge--wcoinp",
        CashShopCoinType.GoblinPoints => "cashshop-coin-badge--goblin",
        _ => "cashshop-coin-badge--wcoinc",
    };

    private static string GetPriceText(CashShopPackage package)
    {
        if (package.IsBundle)
        {
            return package.Price.ToString("N0", CultureInfo.CurrentCulture);
        }

        var prices = package.Products.Select(p => p.Price).Distinct().Order().ToList();
        return prices.Count switch
        {
            0 => NoValue,
            1 => prices[0].ToString("N0", CultureInfo.CurrentCulture),
            _ => $"{prices[0]:N0} – {prices[^1]:N0}",
        };
    }

    // What a player pays for the package, and what it gives for how long, in one sentence.
    private static string PackageSentence(CashShopPackage package)
    {
        var products = package.Products.OrderBy(p => p.PriceSequence).ToList();
        if (products.Count == 0)
        {
            return L("Nothing is in this package yet, so nobody can buy it.", "Gói này chưa có gì nên chưa ai mua được.");
        }

        if (package.IsBundle || products.Count == 1)
        {
            var hasOneTime = products.Select(p => p.Duration).Distinct().Count() == 1;
            var things = EventText.And(products.Select(p => hasOneTime ? ThingWords(p) : $"{ThingWords(p)} ({TimeWords(p.Duration)})").ToList());
            return string.Format(
                L("The player pays {0} and gets {1}.", "Người chơi trả {0} và nhận {1}."),
                PriceWords(package.IsBundle ? package.Price : products[0].Price, package.CoinType),
                hasOneTime ? $"{things}, {TimeWords(products[0].Duration)}" : things);
        }

        var choices = string.Join("; ", products.Take(MostChoicesInASentence).Select(p => ChoiceWords(package, p)));
        var more = products.Count - MostChoicesInASentence;
        return string.Format(L("The player chooses one of {0}: {1}", "Người chơi chọn 1 trong {0}: {1}"), products.Count, choices)
               + (more > 0 ? string.Format(L("; and {0} more.", "; và {0} lựa chọn khác."), more) : ".");
    }

    // What a single entry of the package gives, in one sentence.
    private static string ProductSentence(CashShopPackage package, CashShopProduct product) => package.IsBundle
        ? $"{ThingWords(product)}, {TimeWords(product.Duration)}."
        : $"{ChoiceWords(package, product)}.";

    private static string ChoiceWords(CashShopPackage package, CashShopProduct product) => string.Format(
        L("{0} for {1}, {2}", "{0} giá {1}, {2}"),
        ThingWords(product),
        PriceWords(product.Price, package.CoinType),
        TimeWords(product.Duration));

    // The exact amount, never rounded: it's what the server charges.
    private static string PriceWords(int price, CashShopCoinType coinType) =>
        $"{price.ToString("N0", CultureInfo.CurrentCulture)} {CashShopCoinCaption.Get(coinType)}";

    private static string ThingWords(CashShopProduct product)
    {
        if (product.ItemDefinition is not { } item)
        {
            return L("an item which isn't chosen yet", "một vật phẩm chưa được chọn");
        }

        var name = GameWords.NamesAtLevel(item.Group, item.Number, product.ItemLevel) is { } names
            ? L(names.En, names.Vi)
            : GetItemName(item) + (product.ItemLevel > 0 ? $" +{product.ItemLevel}" : string.Empty);
        return $"{product.Quantity} × {name}";
    }

    private static string TimeWords(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return L("with no time limit", "không giới hạn thời gian");
        }

        if (duration.Ticks % TimeSpan.TicksPerDay == 0)
        {
            return duration.Days == 1
                ? L("usable for 1 day", "dùng trong 1 ngày")
                : string.Format(L("usable for {0} days", "dùng trong {0} ngày"), duration.Days);
        }

        if (duration.Ticks % TimeSpan.TicksPerHour == 0)
        {
            return duration.TotalHours == 1
                ? L("usable for 1 hour", "dùng trong 1 giờ")
                : string.Format(L("usable for {0} hours", "dùng trong {0} giờ"), (long)duration.TotalHours);
        }

        return string.Format(L("usable for {0} minutes", "dùng trong {0} phút"), (long)Math.Ceiling(duration.TotalMinutes));
    }

    private static void SetDurationHours(CashShopProduct product, object? value)
    {
        var raw = value?.ToString()?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        if (decimal.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
        {
            var clamped = hours <= 0m ? 0L : hours >= MaxDurationHours ? MaxDurationHours : (long)hours;
            product.Duration = TimeSpan.FromHours(clamped);
            return;
        }

        if (raw.StartsWith('-') && raw.Length > 1 && raw[1..].All(char.IsAsciiDigit))
        {
            product.Duration = TimeSpan.Zero;
        }
        else if (raw.TrimStart('+') is { Length: > 0 } positive && positive.All(char.IsAsciiDigit))
        {
            product.Duration = TimeSpan.FromHours(MaxDurationHours);
        }
    }

    private bool MatchesSearch(CashShopPackage package)
    {
        if (string.IsNullOrWhiteSpace(this._searchText))
        {
            return true;
        }

        var term = this._searchText.Trim();
        var vi = CultureInfo.GetCultureInfo("vi");
        return GetPackageName(package).Contains(term, StringComparison.OrdinalIgnoreCase)
               || package.Name.ValueInNeutralLanguage.Contains(term, StringComparison.OrdinalIgnoreCase)
               || (package.Name.GetOwnTranslation(vi)?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
               || package.PackageSequence.ToString(CultureInfo.InvariantCulture) == term
               || package.Products.Any(p => p.ItemDefinition is { } item
                                            && (item.Name.ValueInNeutralLanguage.Contains(term, StringComparison.OrdinalIgnoreCase)
                                                || (item.Name.GetOwnTranslation(vi)?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)));
    }

    private int CountForCategory(CashShopCategory category) => category == CashShopCategory.All
        ? this.SearchFilteredPackages.Count
        : this.SearchFilteredPackages.Count(p => CategorizePackage(p) == category);

    private ISet<(byte Group, short Number)> PackageStockedItems(CashShopPackage package) =>
        package.Products
            .Where(p => p.ItemDefinition is not null)
            .Select(p => (p.ItemDefinition!.Group, p.ItemDefinition.Number))
            .ToHashSet();

    private bool CanBeSold(GameObjectChoice choice) => choice.Kind != GamePictureKind.Item
        || this.PickerDefinitions.Any(item => item.Group == choice.Group && item.Number == choice.Number);

    private void ChooseItem(CashShopProduct product, GameObjectChoice choice)
    {
        // The definition has to come from the same context as the product.
        if (this._gameItems.FirstOrDefault(item => item.Group == choice.Group && item.Number == choice.Number) is { } definition)
        {
            product.ItemDefinition = definition;
        }
    }

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        this._isLoading = true;
        try
        {
            this._persistenceContext = await this.DataSource.GetContextAsync(cancellationToken).ConfigureAwait(true);
            var gameConfiguration = await this.DataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(true);
            this._configuration = gameConfiguration.CashShopConfiguration;
            this._numbers = new CashShopCatalogNumbers(this._configuration);
            this._gameItems = gameConfiguration.Items.ToList();
            this._characterClasses = gameConfiguration.CharacterClasses.ToList();
            this._isClassic097d = CashShopCatalogCheck.IsClassic097dConfiguration(gameConfiguration);
            this._isCashShopEnabled = await this.ReadCashShopEnabledAsync(gameConfiguration, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Expected when navigating away.
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading the cash shop catalog."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task<bool> ReadCashShopEnabledAsync(GameConfiguration gameConfiguration, CancellationToken cancellationToken)
    {
        var provider = this.ServiceProvider.GetService<IPersistenceContextProvider>();
        if (provider is not null)
        {
            try
            {
                using var probe = provider.CreateNewTypedContext(typeof(HNMO.PlugIns.PlugInConfiguration), false);
                if (probe is not null)
                {
                    var (exists, active, _) = await PlugInSettings.ReadStoredAsync<CashShopSettings>(provider, typeof(CashShopFeaturePlugIn), cancellationToken).ConfigureAwait(true);
                    if (exists)
                    {
                        return active;
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                // Fall back to the loaded configuration's plugin collection below.
            }
        }

        var inConfig = gameConfiguration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID);
        if (inConfig is not null)
        {
            return inConfig.IsActive;
        }

        return false;
    }

    private Task OnCashShopActiveChangedAsync(bool enabled)
    {
        this._isCashShopEnabled = enabled;
        this._confirmDeletePackageKey = null;
        this._confirmDeleteProductKey = null;
        if (!enabled)
        {
            this._selectedPackage = null;
        }

        return Task.CompletedTask;
    }

    private async ValueTask OnBeforeInternalNavigationAsync(LocationChangingContext context)
    {
        if (this._persistenceContext?.HasChanges is not true)
        {
            return;
        }

        if (!await this.JavaScript.InvokeAsync<bool>("window.confirm", Resources.UnsavedChangesQuestion).ConfigureAwait(true))
        {
            context.PreventNavigation();
        }
        else
        {
            await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
        }
    }

    private void OnSearchInput(ChangeEventArgs args)
    {
        this._searchText = args.Value?.ToString() ?? string.Empty;
        this._saleQuestion = null;
        this._pageIndex = 0;
    }

    private void SelectCategory(CashShopCategory category)
    {
        this._selectedCategory = category;
        this._saleQuestion = null;
        this._pageIndex = 0;
    }

    private void SelectCoinFilter(CashShopCoinType? coinType)
    {
        this._coinFilter = coinType;
        this._saleQuestion = null;
        this._pageIndex = 0;
    }

    private void OnOnlyForSaleChanged(ChangeEventArgs args)
    {
        this._saleQuestion = null;
        this._onlyForSale = args.Value is true || string.Equals(args.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        this._pageIndex = 0;
    }

    private void SetPage(int pageIndex)
    {
        this._showAllPackages = false;
        this._pageIndex = Math.Clamp(pageIndex, 0, this.TotalPages - 1);
    }

    private void ToggleShowAllPackages()
    {
        this._showAllPackages = !this._showAllPackages;
        this._pageIndex = 0;
    }

    private void OnEditPackage(CashShopPackage package)
    {
        this._confirmDeletePackageKey = null;
        this._confirmDeleteProductKey = null;
        this._saveValidationError = null;
        this._saleQuestion = null;
        this._selectedPackage = package;
    }

    private void OnBackToList()
    {
        this._confirmDeletePackageKey = null;
        this._confirmDeleteProductKey = null;
        this._saveValidationError = null;
        this._selectedPackage = null;
    }

    private void OnAddPackage()
    {
        if (this._persistenceContext is not { } context || this._configuration is not { } configuration)
        {
            return;
        }

        var package = context.CreateNew<CashShopPackage>();
        package.PackageSequence = CashShopCatalogNumbers.GetNew(configuration.Packages.Select(p => p.PackageSequence), DateTime.UtcNow);
        package.CoinType = CashShopCoinType.WCoinC;
        package.IsForSale = true;
        configuration.Packages.Add(package);
        this._selectedCategory = CashShopCategory.All;
        this._coinFilter = null;
        this._saleQuestion = null;
        this._pageIndex = 0;
        this._saveValidationError = null;
        this._selectedPackage = package;
    }

    private void OnAddProduct(CashShopPackage package)
    {
        if (this._persistenceContext is not { } context || this._configuration is not { } configuration)
        {
            return;
        }

        var product = context.CreateNew<CashShopProduct>();
        product.ProductSequence = CashShopCatalogNumbers.GetNew(configuration.Packages.SelectMany(p => p.Products).Select(p => p.ProductSequence), DateTime.UtcNow);
        product.PriceSequence = CashShopCatalogNumbers.GetNew(configuration.Packages.SelectMany(p => p.Products).Select(p => p.PriceSequence), DateTime.UtcNow);
        product.Quantity = 1;
        package.Products.Add(product);
    }

    private Task OnAddPickedItemAsync(ItemDefinition definition)
    {
        if (this._selectedPackage is not { } package
            || this._persistenceContext is not { } context
            || this._configuration is not { } configuration)
        {
            return Task.CompletedTask;
        }

        if (this.IsClassicSeason && !CashShopCatalogCheck.IsAllowedInClassic097d(definition))
        {
            this.ToastService.ShowError(L(
                "Only Classic 0.97d items can be added when Classic 0.97d is selected.",
                "Chỉ được thêm vật phẩm Classic 0.97d khi đang chọn server Classic 0.97d."));
            return Task.CompletedTask;
        }

        var product = context.CreateNew<CashShopProduct>();
        product.ProductSequence = CashShopCatalogNumbers.GetNew(configuration.Packages.SelectMany(p => p.Products).Select(p => p.ProductSequence), DateTime.UtcNow);
        product.PriceSequence = CashShopCatalogNumbers.GetNew(configuration.Packages.SelectMany(p => p.Products).Select(p => p.PriceSequence), DateTime.UtcNow);
        product.ItemDefinition = definition;
        product.Quantity = Math.Max((int)definition.Durability, 1);
        product.Price = package.IsBundle ? 0 : 100;
        package.Products.Add(product);

        if (string.IsNullOrWhiteSpace(package.Name.ValueInNeutralLanguage))
        {
            package.Name = new LocalizedString(definition.Name.ValueInNeutralLanguage);
            var vi = CultureInfo.GetCultureInfo("vi");
            if (definition.Name.GetOwnTranslation(vi) is { Length: > 0 } viName)
            {
                package.Name = package.Name.WithTranslation(vi, viName);
            }
        }

        return Task.CompletedTask;
    }

    private void RequestDeleteProduct(CashShopProduct product)
    {
        this._confirmDeleteProductKey = ProductKey(product);
    }

    private void CancelDeleteProduct()
    {
        this._confirmDeleteProductKey = null;
    }

    private async Task ConfirmDeleteProductAsync(CashShopPackage package, CashShopProduct product)
    {
        this._confirmDeleteProductKey = null;
        package.Products.Remove(product);
        if (this._persistenceContext is { } context)
        {
            await context.DeleteAsync(product).ConfigureAwait(true);
        }
    }

    private void RequestDeletePackage(CashShopPackage package)
    {
        this._confirmDeletePackageKey = PackageKey(package);
    }

    private void CancelDeletePackage()
    {
        this._confirmDeletePackageKey = null;
    }

    private async Task ConfirmDeletePackageAsync(CashShopPackage package)
    {
        this._confirmDeletePackageKey = null;
        if (this._persistenceContext is not { } context || this._configuration is not { } configuration)
        {
            return;
        }

        configuration.Packages.Remove(package);
        foreach (var product in package.Products.ToList())
        {
            await context.DeleteAsync(product).ConfigureAwait(true);
        }

        await context.DeleteAsync(package).ConfigureAwait(true);
        if (this._selectedPackage == package)
        {
            this._selectedPackage = null;
        }
    }

    private string SaleQuestion(bool putOnSale)
    {
        var alsoSaved = this._persistenceContext?.HasChanges is true
            ? L(" Your other unsaved changes on this page are saved too.", " Các thay đổi chưa lưu khác trên trang này cũng được lưu.")
            : string.Empty;
        if (!putOnSale)
        {
            var count = this.PackagesToTakeOffSale.Count;
            return L($"Take {count} packages off sale and save?", $"Ngừng bán {count} gói và lưu?") + alsoSaved;
        }

        var onSale = this.PackagesToPutOnSale.Count;
        var left = this.FilteredPackages.Count(p => !p.IsForSale) - onSale;
        return L($"Put {onSale} packages on sale and save?", $"Mở bán {onSale} gói và lưu?")
               + (left > 0
                   ? L(
                       $" {left} more stay off, because players could not get what is in them.",
                       $" {left} gói khác vẫn không bán, vì người chơi không nhận được món trong gói.")
                   : string.Empty)
               + alsoSaved;
    }

    private async Task ConfirmSaleForFilteredAsync()
    {
        if (this._isSavingSale || this._saleQuestion is not { } putOnSale)
        {
            return;
        }

        this._isSavingSale = true;
        try
        {
            var packages = putOnSale ? this.PackagesToPutOnSale : this.PackagesToTakeOffSale;
            foreach (var package in packages)
            {
                package.IsForSale = putOnSale;
            }

            if (!await this.SaveAsync().ConfigureAwait(true))
            {
                foreach (var package in packages)
                {
                    package.IsForSale = !putOnSale;
                }
            }
        }
        finally
        {
            this._isSavingSale = false;
            this._saleQuestion = null;
        }
    }

    private async Task EnableAllReadyPackagesAsync()
    {
        if (this._isSavingSale)
        {
            return;
        }

        var ready = this.ReadyToEnablePackages;
        if (ready.Count == 0)
        {
            return;
        }

        this._isSavingSale = true;
        try
        {
            foreach (var package in ready)
            {
                package.IsForSale = true;
            }

            if (!await this.SaveAsync().ConfigureAwait(true))
            {
                foreach (var package in ready)
                {
                    package.IsForSale = false;
                }
            }
        }
        finally
        {
            this._isSavingSale = false;
        }
    }

    private Task OnSaveAsync() => this.SaveAsync();

    private async Task<bool> SaveAsync()
    {
        try
        {
            if (this._persistenceContext is not { } context)
            {
                this.ToastService.ShowError(Resources.FailedByUninitializedContext);
                return false;
            }

            if ((this.ValidatePricesForSave() ?? this.ValidateSaleWindowsForSave() ?? this.ValidateNumbersForSave()) is { } validationError)
            {
                this._saveValidationError = validationError;
                this.ToastService.ShowError(validationError);
                return false;
            }

            this._saveValidationError = null;
            var success = await context.SaveChangesAsync().ConfigureAwait(true);
            this._numbers = new CashShopCatalogNumbers(this._configuration);
            this.ToastService.ShowSuccess(success ? Resources.SavedChanges : Resources.NoChangesToSave);
            return true;
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "An unexpected error occurred on saving the cash shop catalog."));
            return false;
        }
    }

    private static TimeZoneInfo HostSaleTimeZone => HNMO.Interfaces.HnmoTime.ResolveZone(null);

    private static string FormatHostLocalInput(DateTime? utcValue)
    {
        if (utcValue is not { } value)
        {
            return string.Empty;
        }

        var utc = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, HostSaleTimeZone);
        return local.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
    }

    private static DateTime? ParseHostLocalInput(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!DateTime.TryParseExact(
                raw.Trim(),
                ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var local))
        {
            return null;
        }

        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), HostSaleTimeZone);
    }

    private void SetSaleStartLocal(CashShopPackage package, string? raw)
    {
        package.SaleStartUtc = ParseHostLocalInput(raw);
    }

    private void SetSaleEndLocal(CashShopPackage package, string? raw)
    {
        package.SaleEndUtc = ParseHostLocalInput(raw);
    }

    private string? ValidateSaleWindowsForSave()
    {
        var packages = this._configuration?.Packages
            .Where(p => !ReferenceEquals(p, this._selectedPackage))
            .OrderBy(p => p.PackageSequence)
            .ToList() ?? [];

        if (this._selectedPackage is { } selected)
        {
            packages.Insert(0, selected);
        }

        foreach (var package in packages)
        {
            if (!package.HasValidSaleWindow())
            {
                return L(
                    $"Package {package.PackageSequence}: sale end time must be after sale start time.",
                    $"Gói {package.PackageSequence}: thời gian kết thúc bán phải sau thời gian bắt đầu bán.");
            }
        }

        return null;
    }

    private string? ValidateNumbersForSave()
    {
        if (this._configuration is not { } configuration)
        {
            return null;
        }

        if (this._numbers.FindNewDuplicatePackage(configuration) is { } packageNumber)
        {
            return L(
                $"Package number {packageNumber} is used twice. The game client finds a package by its number, so give the new package another one.",
                $"Số gói {packageNumber} bị dùng hai lần. Client tìm gói theo số này, nên hãy đặt số khác cho gói mới.");
        }

        if (this._numbers.FindNewDuplicatePrice(configuration) is { } duplicate)
        {
            return L(
                $"Price number {duplicate.PriceSequence} is used twice in package {duplicate.Package.PackageSequence}. Give the new option another number.",
                $"Số giá {duplicate.PriceSequence} bị dùng hai lần trong gói {duplicate.Package.PackageSequence}. Hãy đặt số khác cho tùy chọn mới.");
        }

        return null;
    }

    private string? ValidatePricesForSave()
    {
        var packages = this._configuration?.Packages
            .Where(p => !ReferenceEquals(p, this._selectedPackage))
            .OrderBy(p => p.PackageSequence)
            .ToList() ?? [];

        if (this._selectedPackage is { } selected)
        {
            packages.Insert(0, selected);
        }

        foreach (var package in packages)
        {
            if (package.Price < 0)
            {
                return L(
                    $"Package {package.PackageSequence} has a negative bundle price ({package.Price}). Prices cannot be negative.",
                    $"Gói {package.PackageSequence} có giá trọn gói âm ({package.Price}). Giá không được âm.");
            }

            foreach (var product in package.Products.OrderBy(p => p.PriceSequence))
            {
                if (product.Price < 0)
                {
                    return L(
                        $"Product {product.PriceSequence} in package {package.PackageSequence} has a negative price ({product.Price}). Prices cannot be negative.",
                        $"Sản phẩm {product.PriceSequence} trong gói {package.PackageSequence} có giá âm ({product.Price}). Giá không được âm.");
                }
            }
        }

        return null;
    }

    private async Task OnDiscardAsync()
    {
        this._confirmDeletePackageKey = null;
        this._confirmDeleteProductKey = null;
        this._saveValidationError = null;
        this._saleQuestion = null;
        var selectedSequence = this._selectedPackage?.PackageSequence;
        await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
        await this.LoadDataAsync(this._disposeCts?.Token ?? default).ConfigureAwait(true);
        this._selectedPackage = selectedSequence is { } sequence
            ? this._configuration?.Packages.FirstOrDefault(p => p.PackageSequence == sequence)
            : null;
    }
}
