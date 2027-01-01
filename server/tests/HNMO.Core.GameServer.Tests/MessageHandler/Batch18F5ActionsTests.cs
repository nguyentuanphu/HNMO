// <copyright file="Batch18F5ActionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>End-to-end tests verifying all 9 Batch #18 F5 handlers execute real backend mutations and queries.</summary>
[TestFixture]
internal sealed class Batch18F5ActionsTests : HandlerTestBase
{
    /// <summary>Verifies F5:25 VIP buy (offerToken + levelId/days), daily claim, requestId echo, invalid JSON, and offered-items guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VipBuyDailyAndGuardsWorkAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "vipuser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.Account.WCoinC = 500;

        var store = new InMemoryStateStore();
        var vip = new VipPlugIn
        {
            StateStore = store,
            Configuration = new VipConfiguration
            {
                Enabled = true,
                FileName = "vip.json",
                Levels =
                [
                    new()
                    {
                        LevelId = 2,
                        NameEn = "Silver",
                        NameVi = "Bac",
                        DailyCoins = 25,
                        DailyCoinType = CashShopCoinType.GoblinPoints,
                        Offers = [new() { Days = 7, Price = 200, CoinType = CashShopCoinType.WCoinC }],
                    },
                ],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(vip);
        var handler = new HnmoVipRequestHandlerPlugIn();

        // Buy via offerToken.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildVipPacket(99, "{\"action\":\"buy\",\"offerToken\":\"2:7\"}")).ConfigureAwait(false);
        var buyFrames = this.Connection.TakePackets();
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(300));
        var vipFrame = buyFrames.First(f => f[3] == 0xF5 && f[4] == 0x26);
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(vipFrame.AsSpan(5, 4)), Is.EqualTo(99u));
        Assert.That(Encoding.UTF8.GetString(vipFrame[9..]).TrimEnd('\0'), Does.Contain("\"status\":\"purchased\""));

        // Daily claim succeeds once per UTC day.
        await handler.HandlePacketAsync(this.Player, BuildVipPacket(100, "{\"action\":\"daily\"}")).ConfigureAwait(false);
        var afterFirstDaily = this.Player.Account.GoblinPoints;
        Assert.That(afterFirstDaily, Is.EqualTo(25));

        await handler.HandlePacketAsync(this.Player, BuildVipPacket(101, "{\"action\":\"daily\"}")).ConfigureAwait(false);
        Assert.That(this.Player.Account.GoblinPoints, Is.EqualTo(afterFirstDaily));

        // Malformed JSON replies cleanly with invalid_request.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildVipPacket(102, "{bad")).ConfigureAwait(false);
        var badFrame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x26);
        Assert.That(Encoding.UTF8.GetString(badFrame[9..]).TrimEnd('\0'), Does.Contain("\"status\":\"invalid_request\""));

        // Offered items refuse purchase.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await handler.HandlePacketAsync(this.Player, BuildVipPacket(103, "{\"action\":\"buy\",\"levelId\":2,\"days\":7}")).ConfigureAwait(false);
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(300));
        this.Player.BackupInventory = null;
    }

    /// <summary>Verifies F5:30 TopUp claim (reached/unreached/double-claim), TakeOwed, and offered-items guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TopUpClaimAndTakeOwedWorkAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "topupuser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.Account.GoblinPoints = 0;
        this.Player.SelectedCharacter!.Inventory!.Money = 0;

        var store = new InMemoryStateStore();
        var topUp = new TopUpMilestonesPlugIn
        {
            StateStore = store,
            Configuration = new TopUpMilestonesConfiguration
            {
                FileName = "topup.json",
                Steps =
                [
                    new() { Id = "s1", ThresholdVnd = 100_000, Coins = 200, CoinType = CashShopCoinType.GoblinPoints },
                    new() { Id = "s2", ThresholdVnd = 500_000, Coins = 1000, CoinType = CashShopCoinType.GoblinPoints },
                ],
            },
        };
        topUp.RecordTopUp(this.Player.Account.LoginName, 150_000, DateTime.UtcNow);
        topUp.EnqueueOwedReward(this.Player.Account.LoginName, zen: 50_000, coins: 0, stepId: "s1");
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(topUp);

        var handler = new HnmoTopUpMilestonesCommandHandlerPlugIn();

        // Claim reached step once.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.Claim, "s1")).ConfigureAwait(false);
        Assert.That(this.Player.Account.GoblinPoints, Is.EqualTo(200));

        // Duplicate claim is ignored.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.Claim, "s1")).ConfigureAwait(false);
        Assert.That(this.Player.Account.GoblinPoints, Is.EqualTo(200));

        // Unreached step refused.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.Claim, "s2")).ConfigureAwait(false);
        Assert.That(this.Player.Account.GoblinPoints, Is.EqualTo(200));

        // TakeOwed delivers queued Zen reward.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.TakeOwed, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(50_000));

        // Duplicate TakeOwed delivers nothing extra.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.TakeOwed, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(50_000));
    }

    /// <summary>Verifies F5:1F Resets executes reset, relife, delegated on/off, info, and offered-items guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResetsResetRelifeDelegatedAndInfoWorkAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "resetuser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.Attributes![Stats.Level] = 400;
        this.Player.Attributes[Stats.Resets] = 0;
        this.Player.SelectedCharacter!.Inventory!.Money = 10_000_000;

        var store = new InMemoryStateStore();
        var resets = new ResetOptionsPlugIn
        {
            StateStore = store,
            Configuration = new ResetOptionsConfiguration
            {
                FileName = "resets.json",
                MoveHome = false,
                LogOut = false,
                Tiers = [new() { FromResets = 0, ToResets = 10, RequiredLevel = 400, LevelAfterReset = 1, Zen = 1_000_000, Points = 100 }],
                Relife = new() { Enabled = true, ResetsNeeded = 1, RequiredLevel = 400, LevelAfterRelife = 1, Zen = 2_000_000, PointsPerRelife = 500 },
                Delegated = new() { Enabled = true },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(resets);
        var handler = new HnmoResetsActionHandlerPlugIn();

        // Delegated On/Off.
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.DelegatedOn }).ConfigureAwait(false);
        Assert.That(resets.IsDelegatedEnabled(this.Player), Is.True);
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.DelegatedOff }).ConfigureAwait(false);
        Assert.That(resets.IsDelegatedEnabled(this.Player), Is.False);

        // Info sends message + state.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.Info }).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Not.Empty);

        // Reset refused while offered items exist.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.Reset }).ConfigureAwait(false);
        Assert.That((int)this.Player.Attributes[Stats.Resets], Is.Zero);
        this.Player.BackupInventory = null;

        // Real Reset executes.
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.Reset }).ConfigureAwait(false);
        Assert.That((int)this.Player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That((int)this.Player.Attributes[Stats.Level], Is.EqualTo(1));

        // Real Relife executes when requirements met.
        this.Player.Attributes[Stats.Level] = 400;
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.Relife }).ConfigureAwait(false);
        Assert.That((int)this.Player.Attributes[Stats.Resets], Is.Zero);
        Assert.That((int)this.Player.Attributes[Stats.Level], Is.EqualTo(1));
    }

    /// <summary>Verifies F5:19 TopRaces and F5:0D WorldBosses ClaimRewards pay real owed Zen once and respect offered-items guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TopRacesAndWorldBossesClaimRewardsWorkAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "rewarduser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.SelectedCharacter!.Inventory!.Money = 0;

        var store = new InMemoryStateStore();
        var races = new TopRacesPlugIn { StateStore = store, Configuration = new TopRacesConfiguration { FileName = "races.json" } };
        store.Update<TopRacesState>("races.json", "topRaces", existing =>
        {
            var state = existing ?? new TopRacesState();
            state.OwedByAccount[this.Player.Account.LoginName] = [new() { RaceId = "daily", Zen = 12_345 }];
            return state;
        });

        var bosses = new WorldBossesPlugIn { StateStore = store, Configuration = new WorldBossesConfiguration { FileName = "bosses.json" } };
        store.Update<WorldBossesState>("bosses.json", "worldBosses", existing =>
        {
            var state = existing ?? new WorldBossesState();
            state.OwedByAccount[this.Player.Account.LoginName] = [new() { BossEn = "Kundun", Tier = "Top1", Zen = 23_456 }];
            return state;
        });

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(races);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(bosses);

        var raceHandler = new HnmoTopRacesActionHandlerPlugIn();
        var bossHandler = new HnmoWorldBossesActionHandlerPlugIn();

        // Offered items guard blocks both.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await raceHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x19, (byte)HnmoTopRacesAction.HnmoTopRacesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        await bossHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x0D, (byte)HnmoWorldBossesAction.HnmoWorldBossesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.Zero);
        this.Player.BackupInventory = null;

        // Claim both once.
        await raceHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x19, (byte)HnmoTopRacesAction.HnmoTopRacesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        await bossHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x0D, (byte)HnmoWorldBossesAction.HnmoWorldBossesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(35_801));

        // Repeat claims do not double-pay.
        await raceHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x19, (byte)HnmoTopRacesAction.HnmoTopRacesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        await bossHandler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x0D, (byte)HnmoWorldBossesAction.HnmoWorldBossesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(35_801));
    }

    /// <summary>Verifies F5:44 PartyOptions advertise, set password, join (wrong/right pin), and stop listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyOptionsAdvertisePasswordJoinAndStopWorkAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.World.Players.Add(this.Player);
        this.Player.Account!.LoginName = "leaderuser";
        this.Player.Account.LanguageIsoCode = "en";
        var leaderName = this.Player.SelectedCharacter!.Name!;

        var store = new InMemoryStateStore();
        var party = new PartyOptionsPlugIn
        {
            StateStore = store,
            Configuration = new PartyOptionsConfiguration { FileName = "party.json", AllowAutoSpotParty = true, AllowPasswordJoin = true },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(party);
        var handler = new HnmoPartyOptionsCommandHandlerPlugIn();

        // Advertise and set password.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionAdvertise, "LostTower 7")).ConfigureAwait(false);
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionSetPassword, "4321")).ConfigureAwait(false);
        Assert.That(party.GetPassword(leaderName), Is.EqualTo("4321"));

        // Second player attempts wrong password then right password.
        var joiner = await this.EnterOtherAsync("Joiner").ConfigureAwait(false);
        try
        {
            await handler.HandlePacketAsync(joiner, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionJoin, $"{leaderName} 0000")).ConfigureAwait(false);
            Assert.That(joiner.Party, Is.Null);

            await handler.HandlePacketAsync(joiner, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionJoin, $"{{\"leader\":\"{leaderName}\",\"password\":\"4321\"}}")).ConfigureAwait(false);
            Assert.That(joiner.Party, Is.Not.Null);
            Assert.That(joiner.Party!.PartyMaster, Is.SameAs(this.Player));
        }
        finally
        {
            await joiner.DisposeAsync().ConfigureAwait(false);
        }

        // Stop clears listing.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionStop, string.Empty)).ConfigureAwait(false);
        var frame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x45);
        Assert.That(Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0'), Does.Contain("\"ownAd\":null"));
    }

    /// <summary>Verifies F5:46 Ranking bulk add stats supports JSON and plain text, enforces bounds and offered-items guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RankingBulkAddStatsWorksAndValidatesAsync()
    {
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(HNMO.GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.BaseStrength), 10, true) { Id = Guid.NewGuid() });
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(HNMO.GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.BaseAgility), 10, true) { Id = Guid.NewGuid() });
        this.SetStat(Stats.BaseStrength, 10);
        this.SetStat(Stats.BaseAgility, 10);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "rankuser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.SelectedCharacter!.LevelUpPoints = 25;

        var ranking = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { EnableRankings = true, EnableBulkAddStats = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranking);
        var handler = new HnmoRankingCommandHandlerPlugIn();

        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x46, HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, "str 10")).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(15));

        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x46, HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, "{\"stat\":\"agi\",\"amount\":5}")).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));

        // Invalid amount rejected.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x46, HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, "str 99999")).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));

        // Offered items guard rejects.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x46, HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, "str 5")).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));
        this.Player.BackupInventory = null;
    }

    /// <summary>Verifies F5:13 Guilds ClaimRewards delivers real queued guild rewards (not only buff refresh) and is idempotent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsClaimRewardsDeliversOwedRewardOnceAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "guilduser";
        this.Player.Account.LanguageIsoCode = "en";
        this.Player.SelectedCharacter!.Inventory!.Money = 0;

        var store = new InMemoryStateStore();
        var guilds = new GuildsPlugIn { StateStore = store, Configuration = new GuildsConfiguration { FileName = "guilds.json" } };
        guilds.EnqueueOwedReward(this.Player.Account.LoginName, zen: 77_777, coins: 0, reason: "LadderRank1");
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(guilds);
        var handler = new HnmoGuildsActionHandlerPlugIn();

        // Offered items guard blocks claim.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x13, (byte)HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.Zero);
        this.Player.BackupInventory = null;

        // Real reward claim pays once.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x13, (byte)HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(77_777));

        // Repeat claim does not double-pay.
        await handler.HandlePacketAsync(this.Player, BuildActionTextPacket(0x13, (byte)HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(77_777));
    }

    /// <summary>Verifies F5:6A StoreSearch returns live open personal store listings, filters by query, and excludes closed stores.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreSearchReturnsLiveOpenListingsAndFiltersAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.World.Players.Add(this.Player);
        var seller = await this.EnterOtherAsync("ShopSeller").ConfigureAwait(false);
        var closedSeller = await this.EnterOtherAsync("ClosedGuy").ConfigureAwait(false);
        try
        {
            var dragonDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 19, Name = "Divine Sword", Width = 1, Height = 2, Durability = 40, IsActive = true };
            this.World.Configuration.Items.Add(dragonDef);

            var item = seller.PersistenceContext.CreateNew<Item>();
            item.Definition = dragonDef;
            item.Level = 13;
            item.Durability = 40;
            item.ItemSlot = 12;
            ShopPrice.Set(item, new ShopPrice(1_500_000));
            seller.SelectedCharacter!.StoreName = "BestGear";
            Assert.That(await seller.ShopStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
            seller.ShopStorage.StoreOpen = true;

            var hiddenItem = closedSeller.PersistenceContext.CreateNew<Item>();
            hiddenItem.Definition = dragonDef;
            hiddenItem.Level = 0;
            hiddenItem.Durability = 40;
            hiddenItem.ItemSlot = 12;
            ShopPrice.Set(hiddenItem, new ShopPrice(500));
            Assert.That(await closedSeller.ShopStorage!.AddItemAsync(hiddenItem).ConfigureAwait(false), Is.True);
            closedSeller.ShopStorage.StoreOpen = false;

            var handler = new HnmoStoreSearchRequestHandlerPlugIn();

            // Empty query is rejected by the 2..40 char length rule without scanning.
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, BuildTextPacket(0x6A, string.Empty)).ConfigureAwait(false);
            var emptyJson = Encoding.UTF8.GetString(this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x6B)[5..]).TrimEnd('\0');
            using (var doc = JsonDocument.Parse(emptyJson))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("queryLength"));
                Assert.That(doc.RootElement.GetProperty("count").GetInt32(), Is.Zero);
            }

            // Valid query returns only open store item.
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, BuildTextPacket(0x6A, "Divine")).ConfigureAwait(false);
            var allJson = Encoding.UTF8.GetString(this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x6B)[5..]).TrimEnd('\0');
            using (var doc = JsonDocument.Parse(allJson))
            {
                Assert.That(doc.RootElement.GetProperty("count").GetInt32(), Is.EqualTo(1));
                var entry = doc.RootElement.GetProperty("items")[0];
                Assert.That(entry.GetProperty("seller").GetString(), Is.EqualTo("ShopSeller"));
                Assert.That(entry.GetProperty("storeName").GetString(), Is.EqualTo("BestGear"));
                Assert.That(entry.GetProperty("price").GetInt32(), Is.EqualTo(1_500_000));
                Assert.That(entry.GetProperty("currency").GetString(), Is.EqualTo("Zen"));
                Assert.That(entry.GetProperty("level").GetInt32(), Is.EqualTo(13));
            }

            // Non-matching query returns empty (after cooldown elapses).
            this.World.Clock.Advance(2);
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, BuildTextPacket(0x6A, "NoSuchItemXYZ")).ConfigureAwait(false);
            var missJson = Encoding.UTF8.GetString(this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x6B)[5..]).TrimEnd('\0');
            using (var doc = JsonDocument.Parse(missJson))
            {
                Assert.That(doc.RootElement.GetProperty("count").GetInt32(), Is.Zero);
            }
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await closedSeller.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static byte[] BuildActionTextPacket(byte subCode, byte action, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var pkt = new byte[6 + bytes.Length];
        pkt[0] = 0xC1;
        pkt[1] = (byte)pkt.Length;
        pkt[2] = 0xF5;
        pkt[3] = subCode;
        pkt[4] = action;
        bytes.CopyTo(pkt.AsSpan(5));
        pkt[^1] = 0;
        return pkt;
    }

    private static byte[] BuildTextPacket(byte subCode, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var pkt = new byte[5 + bytes.Length];
        pkt[0] = 0xC1;
        pkt[1] = (byte)pkt.Length;
        pkt[2] = 0xF5;
        pkt[3] = subCode;
        bytes.CopyTo(pkt.AsSpan(4));
        pkt[^1] = 0;
        return pkt;
    }

    private static byte[] BuildVipPacket(uint requestId, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var pkt = new byte[9 + bytes.Length];
        pkt[0] = 0xC1;
        pkt[1] = (byte)pkt.Length;
        pkt[2] = 0xF5;
        pkt[3] = 0x25;
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(4, 4), requestId);
        bytes.CopyTo(pkt.AsSpan(8));
        pkt[^1] = 0;
        return pkt;
    }

    private async Task<RemotePlayer> EnterOtherAsync(string name)
    {
        var character = this.World.Character(100, 110);
        character.Name = name;
        character.Attributes.Add(new Model.StatAttribute(HNMO.GameLogic.Tests.Bridge.ModelBuilder.Stored(Stats.Level), 1) { Id = Guid.NewGuid() });
        var account = new Model.Account { Id = Guid.NewGuid(), LoginName = name, LanguageIsoCode = "en" };
        account.Characters.Add(character);
        var player = new RemotePlayer(this.World, new TestConnection(), Extended, this.World.Random) { Account = account };
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        this.World.Players.Add(player);
        await this.WaitAsync().ConfigureAwait(false);
        return player;
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<(string File, string Section), object> _data = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue((fileName ?? string.Empty, sectionKey), out var value) ? (T)value : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._data.TryGetValue(key, out var raw) ? (T)raw : null;
            var next = update(existing);
            this._data[key] = next;
            return next;
        }
    }
}
