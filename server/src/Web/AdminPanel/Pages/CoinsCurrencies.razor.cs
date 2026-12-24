// <copyright file="CoinsCurrencies.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page for the welcome coins, the <see cref="GoblinPointsForPlayTimePlugIn"/> and the <see cref="PlayerShopCurrenciesFeaturePlugIn"/>.
/// </summary>
public partial class CoinsCurrencies : ComponentBase
{
    private readonly StoredSettings<GoblinPointsForPlayTimeConfiguration> _goblinPoints = new(typeof(GoblinPointsForPlayTimePlugIn));
    private readonly StoredSettings<PlayerShopCurrenciesConfiguration> _playerShop = new(typeof(PlayerShopCurrenciesFeaturePlugIn));
    private WelcomeCoinsCard? _welcomeCoins;
    private GameConfiguration? _game;
    private GameWords _words = new(null);
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<CoinsCurrencies> Logger { get; set; } = null!;

    private static string Title => L("Coins & currencies", "Xu & tiền tệ");

    private static string GoblinTitle => L("Goblin Points for play time", "Điểm Goblin theo thời gian chơi");

    private static string ShopTitle => L("Prices in the players' own shops", "Giá trong cửa hàng cá nhân");

    private static string HelpText => L(
        "The account coins are WCoin (C), WCoin (P) and Goblin Points. Here: the welcome coins of a new account, Goblin Points which players earn for their play time, and which coins and items players may ask as price in their personal store. More coins for new players can be part of the starter kit (Onboarding & Starter Kit); coins for money come from Bank top-ups.",
        "Coin tài khoản gồm WCoin (C), WCoin (P) và Điểm Goblin. Ở đây: coin chào mừng của tài khoản mới, Điểm Goblin người chơi nhận theo thời gian chơi, và loại coin, vật phẩm người chơi được dùng làm giá trong cửa hàng cá nhân. Quà khởi đầu cũng có thể tặng thêm coin cho người chơi mới (Tân thủ & Quà khởi đầu); coin bằng tiền đến từ Nạp qua ngân hàng.");

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.LoadSettingsAsync(this._goblinPoints).ConfigureAwait(true);
        await this.LoadSettingsAsync(this._playerShop).ConfigureAwait(true);
        this._isLoading = false;
    }

    private static string L(string en, string vi) => EventText.L(en, vi);

    private static string PlayTime(TimeSpan interval)
    {
        // The game looks once per minute.
        var minutes = Math.Round(Math.Max(1, interval.TotalMinutes), 2);
        return minutes switch
        {
            60 => L("1 hour", "1 giờ"),
            > 60 when minutes % 60 == 0 => string.Format(L("{0} hours", "{0} giờ"), minutes / 60),
            1 => L("1 minute", "1 phút"),
            _ => string.Format(L("{0} minutes", "{0} phút"), minutes),
        };
    }

    private static string PointsSummary(GoblinPointsForPlayTimeConfiguration settings)
    {
        if (settings.Points <= 0)
        {
            return L("Nobody gets points, because the number of points is 0.", "Không ai nhận điểm vì số điểm là 0.");
        }

        var who = settings.MinimumLevel > 0
            ? string.Format(L("a character of level {0} or higher", "nhân vật từ cấp {0} trở lên"), settings.MinimumLevel)
            : L("a character", "nhân vật");
        var offline = settings.IncludeOfflineLeveling
            ? L("Characters which level while the player is offline get them too.", "Nhân vật treo máy khi người chơi offline cũng được nhận.")
            : L("Characters which level while the player is offline get nothing.", "Nhân vật treo máy khi người chơi offline không được nhận.");
        return string.Format(
            L("Each time {0} has played for {1} without leaving the game, the account gets {2}. {3}", "Mỗi khi {0} chơi đủ {1} mà không thoát game, tài khoản nhận {2}. {3}"),
            who,
            PlayTime(settings.Interval),
            EventText.Coins(settings.Points, CashShopCoinType.GoblinPoints),
            offline);
    }

    private static List<string> AllowedCoins(PlayerShopCurrenciesConfiguration settings)
    {
        var coins = new List<string>();
        if (settings.IsWCoinCAllowed)
        {
            coins.Add(WelcomeCoinsCard.CoinLabel(CashShopCoinType.WCoinC));
        }

        if (settings.IsWCoinPAllowed)
        {
            coins.Add(WelcomeCoinsCard.CoinLabel(CashShopCoinType.WCoinP));
        }

        if (settings.IsGoblinPointsAllowed)
        {
            coins.Add(WelcomeCoinsCard.CoinLabel(CashShopCoinType.GoblinPoints));
        }

        return coins;
    }

    private string ShopSummary(PlayerShopCurrenciesConfiguration settings)
    {
        var items = settings.PriceItems.Select(item => this._words.Name(GamePictureKind.Item, item.Group, item.Number)).ToList();
        var coins = AllowedCoins(settings);
        if (items.Count + coins.Count == 0)
        {
            return L("Players can ask only for Zen, because no item and no coin is chosen.", "Người chơi chỉ bán được lấy Zen vì chưa chọn vật phẩm hay coin nào.");
        }

        var defaults = new PlayerShopCurrenciesConfiguration();
        var limits = new List<string>();
        if (items.Count > 0)
        {
            limits.Add(string.Format(L("{0} pieces of an item", "{0} vật phẩm"), EventText.Amount(settings.MaximumItemAmount > 0 ? settings.MaximumItemAmount : defaults.MaximumItemAmount)));
        }

        if (coins.Count > 0)
        {
            limits.Add(string.Format(L("{0} coins", "{0} coin"), EventText.Amount(settings.MaximumCoinAmount > 0 ? settings.MaximumCoinAmount : defaults.MaximumCoinAmount)));
        }

        return string.Format(
            L("In their own shops, players can ask for {0}. One price can be at most {1}.", "Trong cửa hàng cá nhân, người chơi có thể bán lấy {0}. Một giá tối đa là {1}."),
            EventText.Or(["Zen", .. items, .. coins]),
            EventText.Or(limits));
    }

    private void AddPriceItem((int Group, int Number) chosen)
    {
        if (this._playerShop.Settings is { } shop
            && !shop.PriceItems.Any(item => item.Group == chosen.Group && item.Number == chosen.Number)
            && this._game?.Items.FirstOrDefault(item => item.Group == chosen.Group && item.Number == chosen.Number) is { } definition)
        {
            shop.PriceItems.Add(definition);
        }
    }

    private void RemovePriceItem((int Group, int Number) chosen)
    {
        if (this._playerShop.Settings is { } shop)
        {
            foreach (var item in shop.PriceItems.Where(item => item.Group == chosen.Group && item.Number == chosen.Number).ToList())
            {
                shop.PriceItems.Remove(item);
            }
        }
    }

    private string Serialize(object settings)
    {
        var serialized = new PlugInConfiguration();
        serialized.SetConfiguration(settings, new ByDataSourceReferenceHandler(this.GameConfigurationSource));
        return serialized.CustomConfiguration ?? "{}";
    }

    private async Task LoadSettingsAsync<T>(StoredSettings<T> stored)
        where T : class, new()
    {
        try
        {
            this._game = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            this._words = new GameWords(this._game);
            if (this._game.PlugInConfigurations.FirstOrDefault(c => c.TypeId == stored.PlugInType.GUID) is not { } row)
            {
                stored.Settings = null;
                return;
            }

            // The saved row, not the panel's cached one: the game server may have changed it since the panel loaded.
            var persisted = row;
            using (var context = this.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false))
            {
                if (await context.GetByIdAsync<PlugInConfiguration>(row.GetId()).ConfigureAwait(true) is { } saved)
                {
                    persisted = saved;
                }
            }

            var settings = persisted.GetConfiguration<T>(new ByDataSourceReferenceHandler(this.GameConfigurationSource)) ?? new T();
            stored.SavedJson = this.Serialize(settings);
            stored.IsOn = stored.WasOn = persisted.IsActive;
            stored.Settings = settings;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.Logger.LogError(ex, "Could not load the settings of {PlugIn}.", stored.PlugInType.Name);
            this.ToastService.ShowError(ex.Message);
            stored.Settings = null;
        }
    }

    private async Task SaveAsync()
    {
        if (this._isSaving)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            string?[] errors =
            [
                this._welcomeCoins is { } welcomeCoins ? await welcomeCoins.SaveChangesAsync().ConfigureAwait(true) : null,
                await this.SaveSettingsAsync(this._goblinPoints, GoblinTitle).ConfigureAwait(true),
                await this.SaveSettingsAsync(this._playerShop, ShopTitle).ConfigureAwait(true),
            ];
            var problems = errors.OfType<string>().ToList();
            if (problems.Count > 0)
            {
                this.ToastService.ShowError(string.Join(" ", problems));
            }
            else
            {
                this.ToastService.ShowSuccess(L("Saved.", "Đã lưu."));
            }
        }
        finally
        {
            this._isSaving = false;
        }
    }

    // Saves the settings of one plug-in, if they were changed; gives back what went wrong.
    private async Task<string?> SaveSettingsAsync<T>(StoredSettings<T> stored, string title)
        where T : class, new()
    {
        if (stored.Settings is not { } settings)
        {
            return null;
        }

        try
        {
            var id = stored.PlugInType.GUID;
            var json = this.Serialize(settings);
            var isChanged = json != stored.SavedJson;
            if (isChanged)
            {
                var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, settings, json, false, null, default).ConfigureAwait(true);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await this.PluginOperations.ReplaceFromPanelAsync(id, settings, json, true, token, default).ConfigureAwait(true);
                }
            }

            var isSwitched = stored.IsOn != stored.WasOn;
            if (isSwitched)
            {
                var preview = await this.PluginOperations.SetActiveAsync(id, stored.IsOn, false, null, default).ConfigureAwait(true);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await this.PluginOperations.SetActiveAsync(id, stored.IsOn, true, token, default).ConfigureAwait(true);
                }
            }

            if (isChanged || isSwitched)
            {
                await this.LoadSettingsAsync(stored).ConfigureAwait(true);
            }

            return null;
        }
        catch (AdminOperationException ex)
        {
            return $"{title}: {ex.Message}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.Logger.LogError(ex, "Could not save the settings of {PlugIn}.", stored.PlugInType.Name);
            return $"{title}: {ex.Message}";
        }
    }

    /// <summary>The settings of a plug-in on the page, and what is saved of them.</summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="plugInType">The plug-in.</param>
    private sealed class StoredSettings<T>(Type plugInType)
        where T : class, new()
    {
        /// <summary>Gets the plug-in.</summary>
        public Type PlugInType { get; } = plugInType;

        /// <summary>Gets or sets the settings; <c>null</c>, when the season doesn't have the plug-in.</summary>
        public T? Settings { get; set; }

        /// <summary>Gets or sets a value indicating whether the switch on the page is on.</summary>
        public bool IsOn { get; set; }

        /// <summary>Gets or sets a value indicating whether the plug-in was on when it was loaded.</summary>
        public bool WasOn { get; set; }

        /// <summary>Gets or sets the settings as they were loaded.</summary>
        public string? SavedJson { get; set; }
    }
}
