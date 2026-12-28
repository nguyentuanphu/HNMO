// <copyright file="ServerCoverage1To15Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Views;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Moq;

/// <summary>Behavioral tests for server coverage audit rows 1-15.</summary>
[TestFixture]
public class ServerCoverage1To15Tests
{
    private delegate bool TryParseLeaseDelegate(
        ReadOnlySpan<byte> jsonBytes,
        bool requireEnvelope,
        out LicenceHeartbeatClaims claims,
        out string? payloadB64,
        out string? signatureB64,
        out bool unsupportedVersion);

    private static readonly TryParseLeaseDelegate TryParseLeaseObject =
        (TryParseLeaseDelegate)Delegate.CreateDelegate(
            typeof(TryParseLeaseDelegate),
            typeof(LicenceHeartbeatVerifier).GetMethod("TryParseLeaseObject", BindingFlags.Static | BindingFlags.NonPublic)!);

    /// <summary>Row 1: <see cref="LicenceHeartbeatVerifier"/> <c>TryParseLeaseObject</c> parses valid v1 leases and rejects invalid versions/statuses/shapes.</summary>
    [Test]
    public void Row01_LicenceHeartbeatVerifier_TryParseLeaseObject_ParsesAndRejects()
    {
        var validJson = "\uFEFF" + """
            {
              "version": 1,
              "licenceId": "LIC-1",
              "machine": "m1",
              "bootId": "b1",
              "hubUtc": "2026-12-28T00:00:00Z",
              "graceExpiresUtc": "2026-12-29T00:00:00Z",
              "status": "active",
              "withdrawnExtras": false,
              "allowedConcurrentBoots": 2,
              "observedConcurrentBoots": 1,
              "concurrentFlag": false,
              "legacyMoved": false,
              "legacyRetired": false,
              "noticeEn": "ok",
              "noticeVi": "tot",
              "revision": 7,
              "migratedLicence": "LIC-2"
            }
            """;
        var ok = TryParseLeaseObject(Encoding.UTF8.GetBytes(validJson), false, out var claims, out _, out _, out var unsupported);
        Assert.That(ok, Is.True);
        Assert.That(unsupported, Is.False);
        Assert.That(claims.LicenceId, Is.EqualTo("LIC-1"));
        Assert.That(claims.Revision, Is.EqualTo(7));
        Assert.That(claims.MigratedLicence, Is.EqualTo("LIC-2"));

        var badVersion = validJson.Replace("\"version\": 1", "\"version\": 2");
        Assert.That(TryParseLeaseObject(Encoding.UTF8.GetBytes(badVersion), false, out _, out _, out _, out var vUnsupported), Is.False);
        Assert.That(vUnsupported, Is.True);

        var badStatus = validJson.Replace("\"status\": \"active\"", "\"status\": \"bogus\"");
        Assert.That(TryParseLeaseObject(Encoding.UTF8.GetBytes(badStatus), false, out _, out _, out _, out _), Is.False);

        var missingNotice = validJson.Replace("\"noticeVi\": \"tot\",", string.Empty);
        Assert.That(TryParseLeaseObject(Encoding.UTF8.GetBytes(missingNotice), false, out _, out _, out _, out _), Is.False);
    }

    /// <summary>Row 5: <see cref="ItemAuctionPlugIn.CreateAuctionAsync"/> enforces state, currency, price, duration, slot, and Zen fee guards.</summary>
    [Test]
    public async Task Row05_ItemAuctionPlugIn_CreateAuctionAsync_EnforcesGuardsAndCreatesAuctionAsync()
    {
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: DateTime.UtcNow, kindSwitches: null, hostSwitches: null));
        try
        {
            var plugIn = new ItemAuctionPlugIn
            {
                Configuration = new AuctionConfiguration
                {
                    SafeZoneOnly = false,
                    ListingZenFee = 500,
                    MinDurationHours = 2,
                    MaxDurationHours = 24,
                    DefaultDurationHours = 6,
                },
            };
            var store = new InMemoryAuctionStore();
            plugIn.StoreOverride = store;

            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Account!.LoginName = "seller1";
            player.SelectedCharacter!.Name = "SellerChar";
            player.Money = 100;

            var bagItem = new TemporaryItem
            {
                Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 2, Name = "Sword" },
                ItemSlot = 12,
                Durability = 20,
            };
            await player.Inventory!.AddItemAsync(12, bagItem).ConfigureAwait(false);

            player.Money = 1000;
            Assert.That(await plugIn.CreateAuctionAsync(player, 12, AuctionCurrency.Zen, 0).ConfigureAwait(false), Is.False);
            Assert.That(await plugIn.CreateAuctionAsync(player, 12, AuctionCurrency.Zen, 100, 99).ConfigureAwait(false), Is.False);
            Assert.That(await plugIn.CreateAuctionAsync(player, 0, AuctionCurrency.Zen, 100, 6).ConfigureAwait(false), Is.False);
            player.Money = 100;
            Assert.That(await plugIn.CreateAuctionAsync(player, 12, AuctionCurrency.Zen, 100, 6).ConfigureAwait(false), Is.False);

            player.Money = 1000;
            Assert.That(await plugIn.CreateAuctionAsync(player, 12, AuctionCurrency.Zen, 100, 6).ConfigureAwait(false), Is.True);
            Assert.That(player.Money, Is.EqualTo(500));
            var active = await store.ListActiveAuctionsAsync(10).ConfigureAwait(false);
            Assert.That(active.Count, Is.EqualTo(1));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>Row 6: <see cref="LiveItemSnapshotBuilder.FromItem"/> classifies rarity and extracts options and grid coordinates.</summary>
    [Test]
    public void Row06_LiveItemSnapshotBuilder_FromItem_ClassifiesRarityAndOptions()
    {
        Assert.Throws<ArgumentNullException>(() => LiveItemSnapshotBuilder.FromItem(null!, "s6"));

        var excItem = new TemporaryItem
        {
            Definition = new ItemDefinition { Group = 0, Number = 19, Width = 1, Height = 3, Name = "Divine Sword" },
            ItemSlot = 21,
            Level = 13,
            HasSkill = true,
        };
        excItem.ItemOptions.Add(new ItemOptionLink
        {
            ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.Luck },
        });
        excItem.ItemOptions.Add(new ItemOptionLink
        {
            Level = 4,
            ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.Option },
        });
        excItem.ItemOptions.Add(new ItemOptionLink
        {
            ItemOption = new IncreasableItemOption
            {
                OptionType = ItemOptionTypes.Excellent,
                Number = 2,
                PowerUpDefinition = new PowerUpDefinition { TargetAttribute = Stats.ExcellentDamageChance },
            },
        });
        excItem.ItemOptions.Add(new ItemOptionLink
        {
            ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.SocketOption, Number = 1 },
        });

        var snap = LiveItemSnapshotBuilder.FromItem(excItem, "s6");
        Assert.That(snap.Rarity, Is.EqualTo("excellent"));
        Assert.That(snap.HasLuck, Is.True);
        Assert.That(snap.HasSkill, Is.True);
        Assert.That(snap.OptionLevel, Is.EqualTo(4));
        Assert.That(snap.ExcellentFlags, Is.EqualTo(4));
        Assert.That(snap.GridX, Is.EqualTo(1));
        Assert.That(snap.GridY, Is.EqualTo(1));
        Assert.That(snap.SocketOptions.Count, Is.EqualTo(1));

        var jewel = new TemporaryItem
        {
            Definition = new ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Name = "Jewel of Bless" },
            ItemSlot = 12,
        };
        Assert.That(LiveItemSnapshotBuilder.FromItem(jewel, "s6").Rarity, Is.EqualTo("jewel"));
    }

    /// <summary>Row 8: <see cref="EventExtraPrizeService.GrantForRecipientsAsync"/> filters recipients, deduplicates, and writes owed rewards.</summary>
    [Test]
    public async Task Row08_EventExtraPrizeService_GrantForRecipientsAsync_RespectsDisabledAndDedupeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "winner1";
        player.SelectedCharacter!.Name = "WinnerChar";
        player.GameContext.Configuration.MaximumInventoryMoney = 100_000;
        var ctx = player.GameContext;

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Recipients = ExtraEventPrizeRecipients.Winners,
            Zen = 2500,
        };

        await EventExtraPrizeService.GrantForEventAsync(
            ctx,
            prize,
            "bc",
            "run1",
            winners: new Player[] { player, player },
            allFinishers: new Player[] { player },
            hasSeparateWinner: true,
            reasonEn: "BC win",
            reasonVi: "Thang BC").ConfigureAwait(false);

        var disabled = new ExtraEventPrize { Enabled = false, Zen = 100 };
        await EventExtraPrizeService.GrantForEventAsync(
            ctx,
            disabled,
            "bc",
            "run2",
            winners: new Player[] { player },
            allFinishers: new Player[] { player },
            hasSeparateWinner: true,
            reasonEn: "Off",
            reasonVi: "Tat").ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(2500));
    }

    /// <summary>Row 9: <see cref="DeveloperHub.SendLicenceHeartbeatAsync"/> skips cleanly when hub is off.</summary>
    [Test]
    public async Task Row09_DeveloperHub_SendLicenceHeartbeatAsync_SkipsWhenHubOffAsync()
    {
        var prevHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        try
        {
            var result = await DeveloperHub.SendLicenceHeartbeatAsync().ConfigureAwait(false);
            Assert.That(result.Sent, Is.False);
            Assert.That(result.Error, Is.EqualTo("free-or-hub-off"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", prevHub);
        }
    }

    /// <summary>Row 14: <see cref="AuctionChatCommandPlugIn.DoHandleCommandAsync"/> handles disabled, empty list, active list, and bad usage.</summary>
    [Test]
    public async Task Row14_AuctionChatCommandPlugIn_DoHandleCommandAsync_HandlesSubcommandsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(m => m.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((msg, _) => messages.Add(msg))
            .Returns(ValueTask.CompletedTask);

        var plugIn = new AuctionChatCommandPlugIn();

        await plugIn.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
        Assert.That(messages[^1], Does.Contain("disabled"));

        var auctionPlugIn = new ItemAuctionPlugIn { Configuration = new AuctionConfiguration() };
        var store = new InMemoryAuctionStore();
        auctionPlugIn.StoreOverride = store;
        player.GameContext.FeaturePlugIns.AddPlugIn(auctionPlugIn, isActive: true);

        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: DateTime.UtcNow, kindSwitches: null, hostSwitches: null));
        try
        {
            await plugIn.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("No active auctions"));

            await plugIn.HandleCommandAsync(player, "/auction sell bad").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("Usage: /auction sell"));

            await plugIn.HandleCommandAsync(player, "/auction bid").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("Usage: /auction bid"));

            await plugIn.HandleCommandAsync(player, "/auction cancel").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("Usage: /auction cancel"));

            await store.CreateAuctionAsync(new AuctionRecord
            {
                Id = "a1",
                SellerLogin = "s1",
                SellerCharacter = "Seller",
                Currency = AuctionCurrency.Zen,
                StartPrice = 100,
                CreatedAtUtc = DateTime.UtcNow,
                EndsAtUtc = DateTime.UtcNow.AddHours(1),
                Status = AuctionStatus.Active,
                Item = new AuctionItemDto { Group = 0, Number = 1, NameEn = "Sword", NameVi = "Kiem", StorageId = Guid.NewGuid() },
            }, maxPerAccount: 5).ConfigureAwait(false);

            await plugIn.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("[a1] Sword"));
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>Row 15: <see cref="CastleSiegeAdministration.SetRewardsAsync"/> validates bounds, item pairs, and initialization state.</summary>
    [Test]
    public async Task Row15_CastleSiegeAdministration_SetRewardsAsync_ValidatesArgumentsAndContextAsync()
    {
        var plugIn = new CastleSiegePlugIn();
        var admin = new CastleSiegeAdministration(plugIn);
        var context = new Mock<IGameContext>().Object;

        var badRange = await admin.SetRewardsAsync(context, null, null, -1, 0, 0).ConfigureAwait(false);
        Assert.That(badRange.IsSuccess, Is.False);
        Assert.That(badRange.Error, Is.EqualTo(CastleSiegeAdministrationError.RewardOutOfRange));

        var badPair = await admin.SetRewardsAsync(context, 14, null, 1, 1, 10).ConfigureAwait(false);
        Assert.That(badPair.IsSuccess, Is.False);
        Assert.That(badPair.Error, Is.EqualTo(CastleSiegeAdministrationError.RewardItemNotFound));

        var notInit = await admin.SetRewardsAsync(context, null, null, 1, 1, 10).ConfigureAwait(false);
        Assert.That(notInit.IsSuccess, Is.False);
        Assert.That(notInit.Error, Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
    }

    /// <summary>Row 12: <see cref="EventExtraPrizeService.TryDeliverGoodsAsync"/> delivers Zen cleanly and defers on Zen cap or open backup inventory.</summary>
    [Test]
    public async Task Row12_EventExtraPrizeService_TryDeliverGoodsAsync_DeliversZenAndGuardsCapAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 100;
        var reward = new EventExtraPrizeService.ExtraEventPrizeOwedReward { RewardId = "r1", Zen = 500 };

        player.GameContext.Configuration.MaximumInventoryMoney = 400;
        Assert.That(await EventExtraPrizeService.TryDeliverGoodsAsync(player, reward).ConfigureAwait(false), Is.False);
        Assert.That(player.Money, Is.EqualTo(100));

        player.GameContext.Configuration.MaximumInventoryMoney = 100_000;
        Assert.That(await EventExtraPrizeService.TryDeliverGoodsAsync(player, reward).ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.EqualTo(600));
    }
}
