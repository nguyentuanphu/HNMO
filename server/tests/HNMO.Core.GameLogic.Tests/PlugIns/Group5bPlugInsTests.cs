// <copyright file="Group5bPlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.MossMerchant;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for remaining Group 5 plug-ins (ChaosRates, Moss, MultiVault, JewelBank, GremoryCase, Market, Escrow, Vip, TopUpMilestones, ArenaShop).</summary>
[TestFixture]
internal sealed class Group5bPlugInsTests : GameContextTestBase
{
    [Test]
    public void ChaosRates_AppliesOverrideAndMultiplierClamped()
    {
        var plugIn = new ChaosRatesPlugIn
        {
            Configuration = new ChaosRatesConfiguration
            {
                Enabled = true,
                ServerWideMultiplier = 1.5,
                RecipeOverrides = [new ChaosRecipeOverride { RecipeNumber = 3, SuccessRateOverridePercent = 40, RateMultiplier = 1.25 }],
            },
        };

        Assert.That(typeof(ChaosRatesPlugIn).GUID, Is.EqualTo(Guid.Parse("3C9E1B47-5D28-4A6F-8E91-2B4C6D8A0E17")));
        Assert.That(plugIn.AdjustSuccessRate(3, 50), Is.EqualTo(75));
        Assert.That(plugIn.AdjustSuccessRate(1, 0), Is.EqualTo(0));
        Assert.That(plugIn.AdjustSuccessRate(1, 80), Is.EqualTo(100));
    }

    [Test]
    public async Task MultiVault_JewelBank_Gremory_Market_Escrow_Vip_Milestones_ArenaShopAsync()
    {
        var store = new InMemoryStore();
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;

        var player = new Player(this.Game, new Group5bViews(new PlayerViews()));
        await this.EnterAsync(player, "G5bHero").ConfigureAwait(false);
        player.Account!.LoginName = "g5b";
        player.Account.WCoinC = 1000;
        player.TryAddMoney(500_000);

        // MultiVault
        var mv = new MultiVaultPlugIn { Configuration = new MultiVaultConfiguration { FileName = "mem" }, StateStore = store };
        Assert.That(typeof(MultiVaultPlugIn).GUID, Is.EqualTo(Guid.Parse("9D1E4F28-7A3B-4C95-B812-6F0E3C7D9A24")));
        Assert.That(mv.GetUnlockedCount(player), Is.EqualTo(2));
        await mv.HandleCommandAsync(player, "2").ConfigureAwait(false);

        // JewelBank: deposit requires and consumes real inventory jewels (unbound and bound separated).
        var blessDef = new HNMO.Persistence.BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10 };
        var marketDef = new HNMO.Persistence.BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var unboundJewel = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        unboundJewel.Definition = blessDef;
        unboundJewel.Durability = 5;
        await player.Inventory!.AddItemAsync(12, unboundJewel).ConfigureAwait(false);
        var boundJewel = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        boundJewel.Definition = blessDef;
        boundJewel.Durability = 3;
        player.GameContext.Restrictions.Bind(boundJewel);
        await player.Inventory.AddItemAsync(13, boundJewel).ConfigureAwait(false);

        var jb = new JewelBankPlugIn { Configuration = new JewelBankConfiguration { FileName = "mem", SafeZoneOnly = false }, StateStore = store };
        Assert.That(typeof(JewelBankPlugIn).GUID, Is.EqualTo(Guid.Parse("B918E2F4-40A9-4D17-9F1C-8A0E5B4C2391")));
        Assert.That((await jb.DepositAsync(player, "bless", 5, bound: false).ConfigureAwait(false)).Success, Is.True);
        Assert.That((await jb.DepositAsync(player, "bless", 3, bound: true).ConfigureAwait(false)).Success, Is.True);
        Assert.That(jb.GetBalance("g5b", "bless"), Is.EqualTo(5));
        Assert.That(jb.GetBalance("g5b", "bound:bless"), Is.EqualTo(3));
        Assert.That(player.Inventory.Items, Is.Empty);

        // GremoryCaseSession
        var gc = new GremoryCaseSessionPlugIn();
        Assert.That(typeof(GremoryCaseSessionPlugIn).GUID, Is.EqualTo(Guid.Parse("C41D7E2A-6B3F-4A95-8E10-2F7D5B9C3A64")));
        GremoryCaseSessionPlugIn.MarkLoaded(player);
        Assert.That(GremoryCaseSessionPlugIn.IsLoaded(player), Is.True);
        await gc.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(GremoryCaseSessionPlugIn.IsLoaded(player), Is.False);

        // Market: listing requires and removes the real item from inventory.
        var marketItem = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        marketItem.Definition = marketDef;
        marketItem.Durability = 1;
        await player.Inventory.AddItemAsync(14, marketItem).ConfigureAwait(false);

        var mk = new MarketPlugIn { Configuration = new MarketConfiguration { FileName = "mem", SafeZoneOnly = false, AccessFee = 0 }, StateStore = store };
        Assert.That(typeof(MarketPlugIn).GUID, Is.EqualTo(Guid.Parse("A41D9B83-27F6-409C-B1E4-5C83D2F6E790")));
        Assert.That((await mk.CreateListingAsync(player, 14, 13, 0, "WCoinC", 50).ConfigureAwait(false)).Success, Is.True);
        Assert.That(player.Inventory.GetItem(14), Is.Null);

        // Escrow
        var esc = new EscrowContractsPlugIn { Configuration = new EscrowConfiguration { Enabled = true, FileName = "mem" }, StateStore = store };
        Assert.That(typeof(EscrowContractsPlugIn).GUID, Is.EqualTo(Guid.Parse("5A9D3F10-6C4E-4B18-9A72-1E3D5F7A9B02")));
        Assert.That(esc.ComputeFee(1000), Is.EqualTo(25));

        // Vip
        var vip = new VipPlugIn { Configuration = new VipConfiguration { Enabled = true, FileName = "mem" }, StateStore = store };
        Assert.That(typeof(VipPlugIn).GUID, Is.EqualTo(Guid.Parse("B5EE9346-9ED8-4CC0-8CA2-2D0E27CA2081")));
        Assert.That(await vip.TryPurchaseOfferAsync(player, 1, 7).ConfigureAwait(false), Is.True);
        Assert.That(await vip.TryClaimDailyAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(await vip.TryClaimDailyAsync(player).ConfigureAwait(false), Is.False);

        // TopUpMilestones
        var ms = new TopUpMilestonesPlugIn { Configuration = new TopUpMilestonesConfiguration { FileName = "mem" }, StateStore = store };
        Assert.That(typeof(TopUpMilestonesPlugIn).GUID, Is.EqualTo(Guid.Parse("8F32B710-4D6E-49B2-A517-3C8F90D14E55")));
        ms.RecordTopUp("g5b", 150_000, this.World.Clock.UtcNow);
        Assert.That(await ms.TryClaimStepAsync(player, "step-100k").ConfigureAwait(false), Is.True);
        Assert.That(await ms.TryClaimStepAsync(player, "step-100k").ConfigureAwait(false), Is.False);

        // ArenaShop + Moss
        var arenaShop = new ArenaShopPlugIn();
        Assert.That(typeof(ArenaShopPlugIn).GUID, Is.EqualTo(Guid.Parse("2B6F9D41-7E83-4C25-A9D0-5F1C8E3B6A72")));
        Assert.That(arenaShop.StateOf(this.Game)?.Items, Has.Count.EqualTo(13));
        Assert.That(typeof(MossGamblePlugIn).GUID, Is.EqualTo(Guid.Parse("B2D84E71-9C43-4F65-8A12-5D9C3B4E7092")));
    }

    private sealed class Group5bViews(PlayerViews inner) :
        ICustomPlugInContainer<IViewPlugIn>,
        IHnmoVaultPageViewPlugIn,
        IHnmoJewelBankViewPlugIn,
        IHnmoMarketViewPlugIn,
        IHnmoEscrowViewPlugIn,
        IHnmoVipViewPlugIn,
        IHnmoTopUpMilestonesViewPlugIn
    {
        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowVaultPagesAsync(string json) => default;
        public ValueTask ShowJewelBankAsync(string json, bool requested) => default;
        public ValueTask ShowMarketAsync(string json, bool requested) => default;
        public ValueTask ShowEscrowAsync(string json, bool requested) => default;
        public ValueTask ShowVipAsync(uint requestId, string json) => default;
        public ValueTask ShowTopUpMilestonesAsync(string json, bool requested) => default;
    }

    private sealed class InMemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = next;
            return next;
        }
    }
}
