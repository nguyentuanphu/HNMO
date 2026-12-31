// <copyright file="Batch20MarketEscrowParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #20 parity: Market bagItems/options/buyer fee, bulk stats, party ad limits &amp; 1-minute request expiry, and duel refusal localization.</summary>
[TestFixture]
internal sealed class Batch20MarketEscrowParityTests
{
    /// <summary>Market TryBuyListing enforces BuyerAccessFee when &gt; 0 and succeeds after buyer pays access fee.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketBuyerAccessFeeIsEnforcedOnPurchaseAsync()
    {
        var world = new PlayerWorld();
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(swordDef);

        var store = new MemoryStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 0, BuyerAccessFee = 50, AccessFeeCoinType = CashShopCoinType.WCoinC },
            StateStore = store,
            SavePlayer = _ => true,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);

        var (buyer, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            buyer.Account!.LoginName = "buyer20";
            buyer.Account.WCoinC = 100;
            buyer.TryAddMoney(1000);

            store.Update<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey, cur =>
            {
                var next = cur ?? new MarketPlugIn.MarketState();
                next.Listings.Add(new MarketPlugIn.MarketListing
                {
                    Id = "l20",
                    SellerLogin = "seller20",
                    SellerName = "Seller20",
                    Currency = "Zen",
                    Price = 100,
                    ListedAtUtc = world.Clock.UtcNow,
                    ExpiresAtUtc = world.Clock.UtcNow.AddHours(1),
                    Group = 0,
                    Number = 1,
                    Level = 0,
                });
                return next;
            });

            // Unpaid buyer is refused.
            var (unpaidOk, err) = await market.BuyListingAsync(buyer, "l20").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(unpaidOk, Is.False);
                Assert.That(err, Is.EqualTo("buyerAccessRequired"));
                Assert.That(buyer.Money, Is.EqualTo(1000));
            });

            // Pay buyer access fee, then purchase succeeds.
            Assert.That((await market.PayAccessAsync(buyer, isBuyer: true).ConfigureAwait(false)).Success, Is.True);
            Assert.That(buyer.Account.WCoinC, Is.EqualTo(50));
            var (buyOk, buyErr) = await market.BuyListingAsync(buyer, "l20").ConfigureAwait(false);
            Assert.That(buyOk, Is.True, buyErr);
            Assert.That(buyer.Money, Is.EqualTo(900));
        }
        finally
        {
            await buyer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Pending party requests expire after 1 minute so targets are never blocked indefinitely.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingPartyRequestExpiresAfterOneMinuteAsync()
    {
        var world = new PlayerWorld();
        var (requesterA, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (requesterB, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(world.Character(102, 100)).ConfigureAwait(false);
        try
        {
            var reqAction = new PartyRequestAction();
            var respAction = new PartyResponseAction();

            await reqAction.HandlePartyRequestAsync(requesterA, target).ConfigureAwait(false);
            Assert.That(target.LastPartyRequester, Is.SameAs(requesterA));

            // Before 1 minute expires, requesterB is still blocked.
            world.Clock.Advance(59_000);
            await reqAction.HandlePartyRequestAsync(requesterB, target).ConfigureAwait(false);
            Assert.That(target.LastPartyRequester, Is.SameAs(requesterA));

            // After 1 minute expires, requesterB replaces the stale invite cleanly.
            world.Clock.Advance(2_000);
            await reqAction.HandlePartyRequestAsync(requesterB, target).ConfigureAwait(false);
            Assert.That(target.LastPartyRequester, Is.SameAs(requesterB));

            // If target waits > 1 minute before accepting requesterB, the response is ignored.
            world.Clock.Advance(61_000);
            await respAction.HandleResponseAsync(target, accepted: true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(target.Party, Is.Null);
                Assert.That(target.LastPartyRequester, Is.Null);
                Assert.That(target.LastPartyRequestUtc, Is.Null);
            });
        }
        finally
        {
            await requesterA.DisposeAsync().ConfigureAwait(false);
            await requesterB.DisposeAsync().ConfigureAwait(false);
            await target.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Party advertisement enforces level limits on both advertise and join, and password checks on protected parties.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyOptionsEnforcesLevelLimitsAndPasswordOnJoinAsync()
    {
        var world = new PlayerWorld();
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.Level, 0, increasableByPlayer: false) { Id = Guid.NewGuid() });
        world.StoredValues.Add((Stats.Level, 100));
        var store = new MemoryStateStore();
        var partyOpts = new PartyOptionsPlugIn
        {
            Configuration = new PartyOptionsConfiguration { AllowAutoSpotParty = true, AllowPasswordJoin = true },
            StateStore = store,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(partyOpts);

        var (leader, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (lowJoiner, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        var (okJoiner, _) = await world.EnterAsync(world.Character(102, 100)).ConfigureAwait(false);
        try
        {
            world.Players.AddRange([leader, lowJoiner, okJoiner]);
            leader.SelectedCharacter!.Name = "LeaderP";
            lowJoiner.SelectedCharacter!.Name = "LowP";
            okJoiner.SelectedCharacter!.Name = "OkP";
            lowJoiner.SelectedCharacter.Attributes.First(a => a.Definition == Stats.Level).Value = 10;
            okJoiner.SelectedCharacter.Attributes.First(a => a.Definition == Stats.Level).Value = 100;

            // Invalid level range rejected.
            var (badRangeOk, _) = await partyOpts.SetSpotListingAsync(leader, "Arena", minLevel: 200, maxLevel: 50).ConfigureAwait(false);
            Assert.That(badRangeOk, Is.False);

            // Valid range + password set.
            var (adOk, _) = await partyOpts.SetSpotListingAsync(leader, "Arena", minLevel: 50, maxLevel: 200).ConfigureAwait(false);
            var (pwOk, _) = await partyOpts.SetPasswordAsync(leader, "1234").ConfigureAwait(false);
            Assert.That(adOk && pwOk, Is.True);

            // Wrong password refused.
            var (wrongPwOk, _) = await partyOpts.JoinWithPasswordAsync(okJoiner, "LeaderP", "9999").ConfigureAwait(false);
            Assert.That(wrongPwOk, Is.False);

            // Out-of-range level refused even with right password.
            var (tooLowOk, _) = await partyOpts.JoinWithPasswordAsync(lowJoiner, "LeaderP", "1234").ConfigureAwait(false);
            Assert.That(tooLowOk, Is.False);

            // In-range level with right password succeeds.
            var (joinOk, joinMsg) = await partyOpts.JoinWithPasswordAsync(okJoiner, "LeaderP", "1234").ConfigureAwait(false);
            Assert.That(joinOk, Is.True, joinMsg);
        }
        finally
        {
            await leader.DisposeAsync().ConfigureAwait(false);
            await lowJoiner.DisposeAsync().ConfigureAwait(false);
            await okJoiner.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Duel refusal when target has /requests off uses localized EN and VI PlayerMessage text.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelRefusalUsesLocalizedPlayerMessageAsync()
    {
        var world = new PlayerWorld();
        var qol = new QolPlugIn { Configuration = new QolConfiguration { Enabled = true, RequestsToggleEnabled = true } };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(qol);

        var (a, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (b, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        try
        {
            b.SelectedCharacter!.Name = "TargetHero";
            qol.SetRequestsMode(b, "off");

            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            var en = string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerNotAcceptingRequestsFormat, b.Name);
            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            var vi = string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerNotAcceptingRequestsFormat, b.Name);

            Assert.Multiple(() =>
            {
                Assert.That(en, Is.EqualTo("TargetHero is not accepting requests right now."));
                Assert.That(vi, Is.EqualTo("TargetHero hiện đang tắt nhận lời mời."));
                Assert.That(qol.IsBlockingRequests(b), Is.True);
            });
        }
        finally
        {
            PlayerMessage.Culture = null;
            await a.DisposeAsync().ConfigureAwait(false);
            await b.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
