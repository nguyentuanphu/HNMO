// <copyright file="ProbePlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.RealmProbe;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.Trade;
using HNMO.PlugIns;
using Moq;

/// <summary>A player of the game without a connection: the views only note what the player would see.</summary>
internal sealed class ProbePlayer : Player
{
    private readonly SeenViews _seen = new();

    /// <summary>Initializes a new instance of the <see cref="ProbePlayer"/> class.</summary>
    /// <param name="gameContext">The game context.</param>
    public ProbePlayer(IGameContext gameContext)
        : base(gameContext)
    {
        ((Views)this.ViewPlugIns).Seen = this._seen;
    }

    /// <summary>Gets the last answer of the cash shop.</summary>
    public string LastShopResult => this._seen.ShopResult;

    /// <summary>Takes the result of the last trade.</summary>
    /// <returns>The result; <see langword="null"/> if none ended since the last call.</returns>
    public TradeResult? TakeTradeResult()
    {
        var result = this._seen.TradeResult;
        this._seen.TradeResult = null;
        return result;
    }

    /// <summary>Forgets the last answer of the cash shop.</summary>
    public void ForgetShopResult() => this._seen.ShopResult = "none";

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new Views();

    private sealed class Views : ICustomPlugInContainer<IViewPlugIn>
    {
        private readonly ConcurrentDictionary<Type, IViewPlugIn> _others = new();

        public SeenViews Seen { get; set; } = new();

        public T GetPlugIn<T>()
            where T : class, IViewPlugIn
        {
            if (this.Seen is T seen && (typeof(T) == typeof(ICashShopViewPlugIn) || typeof(T) == typeof(ITradeFinishedPlugIn)))
            {
                return seen;
            }

            return (T)this._others.GetOrAdd(typeof(T), _ => new Mock<T>().Object);
        }
    }

    private sealed class SeenViews : ICashShopViewPlugIn, ITradeFinishedPlugIn
    {
        public string ShopResult { get; set; } = "none";

        public TradeResult? TradeResult { get; set; }

        public ValueTask ShowVersionsAsync(CashShopConfiguration configuration) => default;

        public ValueTask ShowOpenResultAsync(bool isAllowed)
        {
            if (!isAllowed)
            {
                this.ShopResult = "closed";
            }

            return default;
        }

        public ValueTask ShowPointsAsync(Account account) => default;

        public ValueTask ShowBuyResultAsync(CashShopBuyResult result) => this.Note(result.ToString());

        public ValueTask ShowGiftResultAsync(CashShopGiftResult result) => this.Note(result.ToString());

        public ValueTask ShowUseResultAsync(CashShopUseResult result) => this.Note(result.ToString());

        public ValueTask ShowStorageAsync(IReadOnlyList<CashShopStorageItem> items, int pageNumber, bool isGiftStorage) => default;

        public ValueTask TradeFinishedAsync(TradeResult tradeResult)
        {
            this.TradeResult = tradeResult;
            return default;
        }

        private ValueTask Note(string result)
        {
            this.ShopResult = result;
            return default;
        }
    }
}
