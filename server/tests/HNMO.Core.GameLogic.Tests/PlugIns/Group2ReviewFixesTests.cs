// <copyright file="Group2ReviewFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests reproducing and verifying each of the 8 Group 2 review items.</summary>
[TestFixture]
internal sealed class Group2ReviewFixesTests : GameContextTestBase
{
    private string _tempDir = null!;

    /// <summary>Configures clean temp folder, unlimited Zen, and tracked attributes per test.</summary>
    [SetUp]
    public void InitTestState()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-g2-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.World.Class.BaseAttributeValues.Clear();
        this.World.StoredValues.AddRange(
        [
            (Stats.Level, 1),
            (Stats.MasterLevel, 0),
            (Stats.Resets, 0),
            (Stats.IsVip, 0),
        ]);
    }

    /// <summary>Deletes temporary test files.</summary>
    [TearDown]
    public void CleanupTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Item 1: Reward granting must check beyond 100 coin grants, reject unknown items, check combined bag space, and be all-or-nothing.</summary>
    [Test]
    public async Task RewardHelperChecksFullHistoryRejectsUnknownAndChecksCombinedBagSpaceAtomicallyAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "codes.json");
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 2, Height = 2, Durability = 1 };
        this.World.Configuration.Items.Add(jewelDef);

        var plugIn = new GiftCodesPlugIn
        {
            Configuration = new() { FileName = stateFile, WrongTriesLimit = 0 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await this.EnterWithReviewViewsAsync("RewardHero", "racc1").ConfigureAwait(false);
        var accountId = ((Model.Account)player.Account!).Id;

        // Seed 105 applied coin grants so target ref sits past the newest 100 entries.
        var baseTime = this.World.Clock.UtcNow.AddMinutes(-200);
        for (var i = 0; i < 105; i++)
        {
            var g = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            g.AccountId = accountId;
            g.CoinType = CashShopCoinType.GoblinPoints;
            g.Amount = 1;
            g.Reference = i == 0 ? "giftcode:OLD100:racc1:1" : $"filler:{i}";
            g.CreatedAt = baseTime.AddMinutes(i);
            g.AppliedAt = baseTime.AddMinutes(i);
        }

        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        // Old reference beyond latest 100 must NOT pay coins a second time.
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "OLD100",
            Enabled = true,
            Coins = 50,
            CoinType = CashShopCoinType.GoblinPoints,
        });
        await plugIn.TryRedeemAsync(player, "OLD100").ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(0));

        // Unknown item in reward must fail entire reward (no Zen, no coins).
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "UNKNOWNITEM",
            Enabled = true,
            Zen = 5000,
            Coins = 25,
            CoinType = CashShopCoinType.GoblinPoints,
            Items = [new() { Group = 14, Number = 250, Count = 1 }],
        });
        var (unknownOk, _) = await plugIn.TryRedeemAsync(player, "UNKNOWNITEM").ConfigureAwait(false);
        Assert.That(unknownOk, Is.False);
        Assert.That((player.Money, player.Account.GoblinPoints), Is.EqualTo((0, 0)));

        // Combined space check: two 2x2 items cannot both fit when only one 2x2 area remains.
        var bigFillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Width = 8, Height = 6, Durability = 1 };
        var smallFillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 2, Width = 6, Height = 2, Durability = 1 };
        this.World.Configuration.Items.Add(bigFillerDef);
        this.World.Configuration.Items.Add(smallFillerDef);

        var f1 = player.PersistenceContext.CreateNew<Item>();
        f1.Definition = bigFillerDef;
        f1.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(f1).ConfigureAwait(false), Is.True);

        var f2 = player.PersistenceContext.CreateNew<Item>();
        f2.Definition = smallFillerDef;
        f2.Durability = 1;
        Assert.That(await player.Inventory.AddItemAsync(f2).ConfigureAwait(false), Is.True);

        // 8x8 inventory with 8x6 + 6x2 filled leaves exactly one 2x2 hole -> 1 item fits, 2 items together do NOT!
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "TWO_BIG",
            Enabled = true,
            Zen = 9999,
            Coins = 30,
            Items = [new() { Group = 14, Number = 13, Count = 2 }],
        });
        var (twoOk, _) = await plugIn.TryRedeemAsync(player, "TWO_BIG").ConfigureAwait(false);
        Assert.That(twoOk, Is.False);
        Assert.That(player.Inventory.Items.Any(i => i.Definition == jewelDef), Is.False);
        Assert.That((player.Money, player.Account.GoblinPoints), Is.EqualTo((0, 0)));
    }

    /// <summary>Item 2: Gift codes serialize concurrency, keep permanent claim counters past LogKept trimming, and report owed rewards.</summary>
    [Test]
    public async Task GiftCodesPreventDoubleRedeemPreserveCountsAcrossLogTrimAndShowOwedAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "codes2.json");
        var plugIn = new GiftCodesPlugIn
        {
            Configuration = new() { FileName = stateFile, LogKept = 1, WrongTriesLimit = 0 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "ONCE1", MaxClaimsPerAccount = 1, Coins = 20 });
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "ONCE2", MaxClaimsPerAccount = 1, Coins = 10 });
        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "WEBCODE", MaxClaimsPerAccount = 1, Zen = 7777, Coins = 15 });

        var (player, views) = await this.EnterWithReviewViewsAsync("CodeHero", "cacc1").ConfigureAwait(false);

        // Concurrent redemptions of ONCE1 grant only once.
        var results = await Task.WhenAll(
            plugIn.TryRedeemAsync(player, "ONCE1").AsTask(),
            plugIn.TryRedeemAsync(player, "ONCE1").AsTask()).ConfigureAwait(false);
        Assert.That(results.Count(r => r.Success), Is.EqualTo(1));
        Assert.That(player.Account!.GoblinPoints, Is.EqualTo(20));

        // Redeeming ONCE2 trims ONCE1 from LogKept=1 claim log, yet ONCE1 must still remain blocked!
        var (secondOk, _) = await plugIn.TryRedeemAsync(player, "ONCE2").ConfigureAwait(false);
        Assert.That(secondOk, Is.True);
        var (replayOk, _) = await plugIn.TryRedeemAsync(player, "ONCE1").ConfigureAwait(false);
        Assert.That(replayOk, Is.False);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(30));

        // Website redemption owes Zen in owed[] until claimed in-game.
        var (webOk, _) = await plugIn.TryRedeemAsync(player, "WEBCODE", source: "website").ConfigureAwait(false);
        Assert.That(webOk, Is.True);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(45));
        Assert.That(player.Money, Is.EqualTo(0));
        Assert.That(views.GiftCodePayloads.Last(), Does.Contain("\"owed\":[{\"code\":\"WEBCODE\",\"zen\":7777"));

        var (claimOwedOk, _) = await plugIn.ClaimOwedAsync(player).ConfigureAwait(false);
        Assert.That(claimOwedOk, Is.True);
        Assert.That(player.Money, Is.EqualTo(7777));
        Assert.That(views.GiftCodePayloads.Last(), Does.Contain("\"owed\":[]"));
    }

    /// <summary>Item 3: Missions/Onboarding survive save failures without losing calendar/milestones/referrals, pay offline inviters when online, and check starter kit items first.</summary>
    [Test]
    public async Task MissionsAndOnboardingPreserveUnpaidRewardsAndValidateStarterKitFitAsync()
    {
        // (A) Failing persistence on Missions must NOT mark LoginCalendar or LevelMilestone claimed, and offline inviter must still be paid on later login!
        var missionsFile = Path.Combine(this._tempDir, "missions.json");
        var missions = new MissionsPlugIn
        {
            Configuration = new()
            {
                FileName = missionsFile,
                TimeZone = "UTC",
                LoginCalendar = new() { Enabled = true, DefaultCoins = 10 },
                Milestones = new() { Enabled = true, Levels = [new() { Level = 100, Coins = 20 }] },
                Invite = new() { Enabled = true, RequiredLevel = 100, InviterCoins = 50, InvitedCoins = 30 },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(missions);

        var saveGate = this.UseFailingPersistence();
        var inviter = await this.EnterWithReviewViewsAsync("Inviter", "inv1").ConfigureAwait(false);
        await missions.PlayerStateChangedAsync(inviter.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(inviter.Player.Account!.GoblinPoints, Is.EqualTo(10));
        var invited = await this.EnterWithReviewViewsAsync("Invited", "inv2").ConfigureAwait(false);
        Assert.That(missions.TryRegisterInvite("inv1", "inv2"), Is.True);

        // Fail save on first login calendar check -> must not mark day claimed!
        saveGate.NextResults.Enqueue(false);
        await missions.PlayerStateChangedAsync(invited.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(invited.Player.Account!.GoblinPoints, Is.EqualTo(0));

        // Retry when persistence works -> calendar now pays!
        await missions.PlayerStateChangedAsync(invited.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(invited.Player.Account.GoblinPoints, Is.EqualTo(10));

        // Disconnect inviter BEFORE invited reaches level 100.
        await inviter.Player.DisconnectAsync().ConfigureAwait(false);
        invited.Player.Attributes![Stats.Level] = 100;
        await missions.CharacterLeveledUpAsync(invited.Player).ConfigureAwait(false);
        Assert.That(invited.Player.Account.GoblinPoints, Is.EqualTo(60)); // +20 milestone +30 invite

        // When inviter later enters world, inviter MUST still receive the 50 GoblinPoints referral reward once!
        var (inviterAgain, _) = await this.EnterWithReviewViewsAsync("Inviter", "inv1").ConfigureAwait(false);
        await missions.PlayerStateChangedAsync(inviterAgain, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(inviterAgain.Account!.GoblinPoints, Is.EqualTo(50));
        await missions.PlayerStateChangedAsync(inviterAgain, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(inviterAgain.Account.GoblinPoints, Is.EqualTo(50));

        // (B) Onboarding starter kit must NOT grant LevelUpPoints/Zen/Coins when starter items do not fit!
        var onbFile = Path.Combine(this._tempDir, "onboarding.json");
        var starterSword = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 10, Width = 8, Height = 8, Durability = 1 };
        var tinyItem = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(starterSword);
        this.World.Configuration.Items.Add(tinyItem);

        var onboarding = new OnboardingPlugIn
        {
            Configuration = new()
            {
                FileName = onbFile,
                StarterKit = new()
                {
                    Enabled = true,
                    PointsEnabled = true,
                    LevelUpPoints = 25,
                    ZenEnabled = true,
                    Zen = 5000,
                    CoinsEnabled = true,
                    Coins = 15,
                    ItemsEnabled = true,
                    Items = [new() { ClassNumber = -1, Group = 0, Number = 10, Count = 1 }],
                },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(onboarding);

        var (rookie, _) = await this.EnterWithReviewViewsAsync("RookieBag", "onbBag").ConfigureAwait(false);
        var blocker = rookie.PersistenceContext.CreateNew<Item>();
        blocker.Definition = tinyItem;
        blocker.Durability = 1;
        await rookie.Inventory!.AddItemAsync(blocker).ConfigureAwait(false);

        var ptsBefore = rookie.SelectedCharacter!.LevelUpPoints;
        await onboarding.PlayerStateChangedAsync(rookie, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That((rookie.SelectedCharacter.LevelUpPoints, rookie.Money, rookie.Account!.GoblinPoints), Is.EqualTo((ptsBefore, 0, 0)));

        // Free space -> re-entering grants points, Zen, coins, and starter item together!
        await rookie.Inventory.RemoveItemAsync(blocker).ConfigureAwait(false);
        await onboarding.PlayerStateChangedAsync(rookie, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That((rookie.SelectedCharacter.LevelUpPoints, rookie.Money, rookie.Account.GoblinPoints), Is.EqualTo((ptsBefore + 25, 5000, 15)));
        Assert.That(rookie.Inventory.Items.Any(i => i.Definition == starterSword), Is.True);
    }

    /// <summary>Item 4: QoL mining applies pickaxe wear and wait time before delivering reward.</summary>
    [Test]
    public async Task QolMiningAppliesPickaxeWearAndCooldownBeforeGrantingRewardAsync()
    {
        var toolDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 99, Width = 1, Height = 1, Durability = 2 };
        var oreDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(toolDef);
        this.World.Configuration.Items.Add(oreDef);

        var qol = new QolPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                MiningEnabled = true,
                MiningCooldownSeconds = 30,
                MiningRequiredItemGroup = 13,
                MiningRequiredItemNumber = 99,
                MiningAllowedMapNumbers = [0],
                MiningRewards = [new() { Weight = 100, NameEn = "Ore", NameVi = "Quang", ItemGroup = 14, ItemNumber = 31, Zen = 1234 }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(qol);

        var saveGate = this.UseFailingPersistence();
        var (player, _) = await this.EnterWithReviewViewsAsync("Miner", "mn1").ConfigureAwait(false);

        var tool = player.PersistenceContext.CreateNew<Item>();
        tool.Definition = toolDef;
        tool.ItemSlot = 12;
        tool.Durability = 2;
        await player.Inventory!.AddItemAsync(tool).ConfigureAwait(false);

        var sawDurabilityAtReward = -1;
        saveGate.OnCreateItem = () => { sawDurabilityAtReward = (int)tool.Durability; };

        var (ok, _) = await qol.TryMineAsync(player).ConfigureAwait(false);
        Assert.That(ok, Is.True);
        Assert.That(sawDurabilityAtReward, Is.EqualTo(1));
        saveGate.OnCreateItem = null;

        // Cooldown active immediately -> second attempt refuses and leaves durability intact.
        var (cdOk, _) = await qol.TryMineAsync(player).ConfigureAwait(false);
        Assert.That(cdOk, Is.False);
        Assert.That(tool.Durability, Is.EqualTo(1));

        // After cooldown, if save fails when tool breaks, no free Zen/item stays!
        this.World.Clock.Advance(TimeSpan.FromSeconds(35).TotalMilliseconds);
        saveGate.NextResults.Enqueue(false);
        var (failOk, _) = await qol.TryMineAsync(player).ConfigureAwait(false);
        Assert.That(failOk, Is.False);
        Assert.That(player.Money, Is.EqualTo(1234));
    }

    /// <summary>Item 5: Reset and Relife roll back all fees, items, and stats on save failure and disconnect cleanly on unclear save.</summary>
    [Test]
    public async Task ResetAndRelifeRollBackAllChargesOnFailedSaveAndDisconnectOnUnclearSaveAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "resets.json");
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 15, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(jewelDef);

        var resetsPlugIn = new ResetOptionsPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                Tiers =
                [
                    new()
                    {
                        FromResets = 0,
                        ToResets = 10,
                        RequiredLevel = 350,
                        LevelAfterReset = 1,
                        Zen = 1000,
                        Coins = 10,
                        CoinType = CashShopCoinType.WCoinC,
                        Points = 500,
                        ClearStats = false,
                        Items = [new() { Group = 12, Number = 15, Count = 1 }],
                    },
                ],
                Relife = new()
                {
                    Enabled = true,
                    ResetsNeeded = 0,
                    RequiredLevel = 350,
                    LevelAfterRelife = 1,
                    Zen = 2000,
                    Coins = 15,
                    CoinType = CashShopCoinType.WCoinC,
                    PointsPerRelife = 1000,
                    Items = [new() { Group = 12, Number = 15, Count = 1 }],
                },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(resetsPlugIn);

        var (saveGate, player, _) = await this.EnterWithFailingPersistenceAsync("ResetRoll", "rr1").ConfigureAwait(false);
        player.Attributes![Stats.Level] = 350;
        player.TryAddMoney(10_000);
        player.Account!.WCoinC = 50;

        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = jewelDef;
        jewel.ItemSlot = 12;
        jewel.Durability = 1;
        await player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false);

        // Save failure on Reset rolls back WCoinC, Zen, item, level, and reset count.
        saveGate.NextResults.Enqueue(false);
        Assert.That(await resetsPlugIn.TryResetAsync(player, npc: null).ConfigureAwait(false), Is.False);
        Assert.That((player.Account.WCoinC, player.Money, (int)player.Attributes[Stats.Level], (int)player.Attributes[Stats.Resets]), Is.EqualTo((50, 10_000, 350, 0)));
        Assert.That(player.Inventory.Items.Any(i => i.Definition == jewelDef), Is.True);

        // Save failure on Relife rolls back WCoinC, Zen, item, level, and relife count.
        saveGate.NextResults.Enqueue(false);
        var (relifeOk, _) = await resetsPlugIn.RelifeAsync(player).ConfigureAwait(false);
        Assert.That(relifeOk, Is.False);
        Assert.That((player.Account.WCoinC, player.Money, (int)player.Attributes[Stats.Level]), Is.EqualTo((50, 10_000, 350)));
        Assert.That(player.Inventory.Items.Any(i => i.Definition == jewelDef), Is.True);
        Assert.That(resetsPlugIn.BuildStateJson(player), Does.Contain("\"relifes\":0"));

        // Unclear save on Reset blocks further saves, avoids any second save, and disconnects cleanly.
        saveGate.SaveCalls = 0;
        saveGate.ThrowUnclearOnce = true;
        await resetsPlugIn.TryResetAsync(player, npc: null).ConfigureAwait(false);
        await player.PendingConflictDisconnectTask.ConfigureAwait(false);
        Assert.That(player.SavesDisabled, Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished));
        Assert.That(saveGate.SaveCalls, Is.EqualTo(1));
    }

    /// <summary>Item 6: Marriage Accept and Divorce must not deduct Zen when storing state fails.</summary>
    [Test]
    public async Task MarriageAcceptAndDivorceDoNotDeductZenWhenStateSaveFailsAsync()
    {
        var devias = Map(2);
        this.World.Configuration.Maps.Add(devias);
        var marriageFile = Path.Combine(this._tempDir, "marriage.json");
        var marriage = new MarriagePlugIn
        {
            Configuration = new()
            {
                FileName = marriageFile,
                MinimumLevel = 50,
                CeremonyMapNumber = 2,
                CeremonyX = 210,
                CeremonyY = 23,
                CeremonyRadius = 10,
                CeremonyZenCost = 5000,
                DivorceZenFee = 3000,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(marriage);

        var (groom, _) = await this.EnterWithReviewViewsAsync("GroomR", "mg1").ConfigureAwait(false);
        var (bride, _) = await this.EnterWithReviewViewsAsync("BrideR", "mg2").ConfigureAwait(false);
        groom.Attributes![Stats.Level] = 100;
        bride.Attributes![Stats.Level] = 100;
        groom.TryAddMoney(10_000);
        bride.TryAddMoney(10_000);
        await groom.WarpToAsync(new Model.ExitGate { Map = devias, X1 = 210, X2 = 210, Y1 = 23, Y2 = 23 }).ConfigureAwait(false);
        await bride.WarpToAsync(new Model.ExitGate { Map = devias, X1 = 211, X2 = 211, Y1 = 23, Y2 = 23 }).ConfigureAwait(false);
        await groom.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await bride.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That((await marriage.ProposeAsync(groom, "BrideR").ConfigureAwait(false)).Success, Is.True);

        // Make marriageFile read-only so Read succeeds, AcceptAsync's StateStore write throws -> groom keeps all 10_000 Zen!
        File.SetAttributes(marriageFile, FileAttributes.ReadOnly);
        try
        {
            Assert.CatchAsync<Exception>(async () => await marriage.AcceptAsync(bride).ConfigureAwait(false));
        }
        finally
        {
            File.SetAttributes(marriageFile, FileAttributes.Normal);
        }

        Assert.That(groom.Money, Is.EqualTo(10_000));
        Assert.That(marriage.GetSpouseName("GroomR"), Is.Null);

        // Unlock and complete marriage cleanly.
        Assert.That((await marriage.AcceptAsync(bride).ConfigureAwait(false)).Success, Is.True);
        Assert.That(groom.Money, Is.EqualTo(5000));

        // Make marriageFile read-only so DivorceAsync's state update throws -> bride keeps all 10_000 Zen!
        File.SetAttributes(marriageFile, FileAttributes.ReadOnly);
        try
        {
            Assert.CatchAsync<Exception>(async () => await marriage.DivorceAsync(bride).ConfigureAwait(false));
        }
        finally
        {
            File.SetAttributes(marriageFile, FileAttributes.Normal);
        }

        Assert.That(bride.Money, Is.EqualTo(10_000));
        Assert.That(marriage.GetSpouseName("GroomR"), Is.EqualTo("BrideR"));
    }

    /// <summary>Item 7: Castle Siege pending reward keeps its pending record when adding to bag or saving fails.</summary>
    [Test]
    public async Task CastleSiegePendingRewardPreservesRecordWhenBagAddOrSaveFailsAsync()
    {
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardDef);

        var (saveGate, player, _) = await this.EnterWithFailingPersistenceAsync("SiegeHero", "cs1").ConfigureAwait(false);
        var pending = player.PersistenceContext.CreateNew<CastleSiegePendingReward>();
        pending.CharacterId = player.SelectedCharacter!.Id;
        pending.ItemDefinitionId = rewardDef.Id;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        // Save fails during delivery -> CastleSiegePendingReward must NOT stay deleted in persistence!
        var csPlugIn = new CastleSiegePendingRewardPlugIn();
        saveGate.NextResults.Enqueue(false);
        await csPlugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        using var checkCtx = this.Game.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.Game.Configuration);
        var remaining = (await checkCtx.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Where(r => r.CharacterId == player.SelectedCharacter.Id).ToList();
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(player.Inventory!.Items.Any(i => i.Definition == rewardDef), Is.False);

        // Retry when save succeeds -> item delivered and pending record removed!
        await csPlugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        using var checkCtx2 = this.Game.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.Game.Configuration);
        Assert.That((await checkCtx2.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Where(r => r.CharacterId == player.SelectedCharacter.Id), Is.Empty);
        Assert.That(player.Inventory.Items.Any(i => i.Definition == rewardDef), Is.True);
    }

    /// <summary>Item 8: /clearinv is all-or-nothing in a single save, restoring items and Zen if save fails.</summary>
    [Test]
    public async Task ClearInventoryIsAllOrNothingOnSaveFailureAsync()
    {
        var gemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(gemDef);

        var clearInv = new ClearInventoryChatCommandPlugIn
        {
            Configuration = new() { RequireConfirmation = false, MoneyCost = 1000 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(clearInv);

        var (saveGate, player, _) = await this.EnterWithFailingPersistenceAsync("Packrat", "ci1").ConfigureAwait(false);
        player.TryAddMoney(5000);
        for (var i = 0; i < 3; i++)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = gemDef;
            item.ItemSlot = (byte)(12 + i);
            item.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        }

        // First save fails -> ALL 3 items and all 5000 Zen remain intact (no partial clear)!
        saveGate.NextResults.Enqueue(false);
        await clearInv.HandleCommandAsync(player, "/clearinv").ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(x => x.ItemSlot >= 12), Is.EqualTo(3));
        Assert.That(player.Money, Is.EqualTo(5000));

        // Succeeds in one save -> all 3 items cleared and 1000 Zen deducted!
        await clearInv.HandleCommandAsync(player, "/clearinv").ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(x => x.ItemSlot >= 12), Is.EqualTo(0));
        Assert.That(player.Money, Is.EqualTo(4000));
    }

    /// <summary>Additional edge-case regressions covering all 8 Group 2 review items.</summary>
    [Test]
    public async Task AdditionalGroup2EdgeCasesAsync()
    {
        // Item 1: Negative item number rejected; save failure rolls back items, Zen, coins, and pending grant.
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardDef);
        var (saveGate, hero, _) = await this.EnterWithFailingPersistenceAsync("EdgeHero", "eh1").ConfigureAwait(false);
        var codesFile = Path.Combine(this._tempDir, "codes-edge.json");
        var giftCodes = new GiftCodesPlugIn
        {
            Configuration = new() { FileName = codesFile, LogKept = 1, WrongTriesLimit = 0 },
        };
        giftCodes.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "NEGNUM", Zen = 100, Coins = 10, Items = [new() { Group = 14, Number = -1, Count = 1 }] });
        Assert.That((await giftCodes.TryRedeemAsync(hero, "NEGNUM").ConfigureAwait(false)).Success, Is.False);
        Assert.That((hero.Money, hero.Account!.GoblinPoints), Is.EqualTo((0, 0)));

        giftCodes.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "BUNDLE", Zen = 500, Coins = 20, Items = [new() { Group = 14, Number = 13, Count = 1 }] });
        saveGate.NextResults.Enqueue(false);
        Assert.That((await giftCodes.TryRedeemAsync(hero, "BUNDLE").ConfigureAwait(false)).Success, Is.False);
        Assert.That((hero.Money, hero.Account.GoblinPoints), Is.EqualTo((0, 0)));
        Assert.That(hero.Inventory!.Items.Any(i => i.Definition == rewardDef), Is.False);
        Assert.That(await hero.PersistenceContext.GetPendingCashShopCoinGrantsAsync(((Model.Account)hero.Account).Id).ConfigureAwait(false), Is.Empty);

        // Item 2: Website redemption message reports owed status; partial ClaimOwed reports remaining owed.
        var bigDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 55, Width = 8, Height = 8, Durability = 1 };
        this.World.Configuration.Items.Add(bigDef);
        giftCodes.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "W1", Zen = 111, Coins = 5 });
        giftCodes.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "W2", Items = [new() { Group = 0, Number = 55, Count = 1 }] });
        var (w1Ok, w1Msg) = await giftCodes.TryRedeemAsync(hero, "W1", source: "website").ConfigureAwait(false);
        Assert.That(w1Ok, Is.True);
        Assert.That(w1Msg, Does.Contain("owed"));
        Assert.That((await giftCodes.TryRedeemAsync(hero, "W2", source: "website").ConfigureAwait(false)).Success, Is.True);

        // Occupy 1 slot so W2 cannot fit -> W1 delivered, W2 remains owed and reported.
        var blocker = hero.PersistenceContext.CreateNew<Item>();
        blocker.Definition = rewardDef;
        blocker.Durability = 1;
        Assert.That(await hero.Inventory.AddItemAsync(blocker).ConfigureAwait(false), Is.True);
        var (owedOk, owedMsg) = await giftCodes.ClaimOwedAsync(hero).ConfigureAwait(false);
        Assert.That(owedOk, Is.True);
        Assert.That(owedMsg, Does.Contain("1").And.Contain("owed"));
        Assert.That(hero.Money, Is.EqualTo(111));
        await hero.Inventory.RemoveItemAsync(blocker).ConfigureAwait(false);

        // Legacy claim-log-only state preserves counter for evicted code when LogKept=1 trims.
        File.WriteAllText(
            codesFile,
            """
            {"giftCodes":{"Codes":{"OLD":{"Code":"OLD","Enabled":true,"MaxClaimsPerAccount":1,"Coins":1},"NEW":{"Code":"NEW","Enabled":true,"MaxClaimsPerAccount":1,"Coins":1}},"Claims":[{"Code":"OLD","AccountName":"eh1","CharacterName":"EdgeHero","ClaimedAtUtc":"2026-01-01T00:00:00Z","Source":"ingame"}],"TotalClaimsByCode":{},"AccountClaimsByKey":{},"OwedByAccount":{},"WrongAttemptsByAccount":{}}}
            """);
        Assert.That((await giftCodes.TryRedeemAsync(hero, "NEW").ConfigureAwait(false)).Success, Is.True);
        Assert.That((await giftCodes.TryRedeemAsync(hero, "OLD").ConfigureAwait(false)).Success, Is.False);

        // Item 3: Onboarding starter kit with points-only persists and rolls back on save failure.
        var onbFile = Path.Combine(this._tempDir, "onb-edge.json");
        var onboarding = new OnboardingPlugIn
        {
            Configuration = new()
            {
                FileName = onbFile,
                StarterKit = new()
                {
                    Enabled = true,
                    ItemsEnabled = false,
                    ZenEnabled = false,
                    CoinsEnabled = false,
                    PointsEnabled = true,
                    LevelUpPoints = 12,
                },
            },
        };
        var pts0 = hero.SelectedCharacter!.LevelUpPoints;
        saveGate.NextResults.Enqueue(false);
        await onboarding.PlayerStateChangedAsync(hero, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(hero.SelectedCharacter.LevelUpPoints, Is.EqualTo(pts0));
        var savesBefore = saveGate.SaveCalls;
        await onboarding.PlayerStateChangedAsync(hero, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(hero.SelectedCharacter.LevelUpPoints, Is.EqualTo(pts0 + 12));
        Assert.That(saveGate.SaveCalls, Is.EqualTo(savesBefore + 1));

        // Item 3b: Missions streak bonus can be retried on the same day if bag was full on first attempt.
        var missionsFile = Path.Combine(this._tempDir, "missions-streak.json");
        var missions = new MissionsPlugIn
        {
            Configuration = new()
            {
                FileName = missionsFile,
                TimeZone = "UTC",
                StreakMissionsRequired = 1,
                StreakBonusDay = 1,
                StreakBonus = new() { Zen = 777, Items = [new() { Group = 0, Number = 55, Count = 1 }] },
                Missions =
                [
                    new() { Id = "m1", Period = "Daily", Kind = "PickUpZen", Target = 1, TitleEn = "M1", TitleVi = "M1", Reward = new() { Zen = 10 } },
                    new() { Id = "m2", Period = "Daily", Kind = "PickUpZen", Target = 1, TitleEn = "M2", TitleVi = "M2", Reward = new() { Zen = 20 } },
                ],
            },
        };
        var (streakHero, _) = await this.EnterWithReviewViewsAsync("StreakHero", "sh1").ConfigureAwait(false);
        await missions.MoneyPickedUpAsync(streakHero, 5).ConfigureAwait(false);
        var sBlock = streakHero.PersistenceContext.CreateNew<Item>();
        sBlock.Definition = rewardDef;
        sBlock.Durability = 1;
        Assert.That(await streakHero.Inventory!.AddItemAsync(sBlock).ConfigureAwait(false), Is.True);
        Assert.That((await missions.ClaimMissionAsync(streakHero, "m1").ConfigureAwait(false)).Success, Is.True);
        Assert.That(streakHero.Money, Is.EqualTo(10));
        await streakHero.Inventory.RemoveItemAsync(sBlock).ConfigureAwait(false);
        Assert.That((await missions.ClaimMissionAsync(streakHero, "m2").ConfigureAwait(false)).Success, Is.True);
        Assert.That(streakHero.Money, Is.EqualTo(807));
        Assert.That(streakHero.Inventory.Items.Any(i => i.Definition == bigDef), Is.True);

        // Item 4: Stackable mining reward grants Count=1 (not full default stack), and breaking save failure restores tool + cooldown.
        var toolDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 98, Width = 1, Height = 1, Durability = 1 };
        var stackOreDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 3, Width = 1, Height = 1, Durability = 5 };
        this.World.Configuration.Items.Add(toolDef);
        this.World.Configuration.Items.Add(stackOreDef);
        var qol = new QolPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                MiningEnabled = true,
                MiningCooldownSeconds = 30,
                MiningRequiredItemGroup = 13,
                MiningRequiredItemNumber = 98,
                MiningAllowedMapNumbers = [0],
                MiningRewards = [new() { Weight = 100, NameEn = "StackOre", NameVi = "Quang", ItemGroup = 14, ItemNumber = 3, Zen = 50 }],
            },
        };
        var tool = hero.PersistenceContext.CreateNew<Item>();
        tool.Definition = toolDef;
        tool.ItemSlot = 12;
        tool.Durability = 1;
        Assert.That(await hero.Inventory.AddItemAsync(tool).ConfigureAwait(false), Is.True);

        saveGate.NextResults.Enqueue(false);
        var (mineFail, _) = await qol.TryMineAsync(hero).ConfigureAwait(false);
        Assert.That(mineFail, Is.False);
        Assert.That(hero.Inventory.Items.Any(i => i.Definition == toolDef && i.Durability == 1), Is.True);
        var (mineOk, _) = await qol.TryMineAsync(hero).ConfigureAwait(false);
        Assert.That(mineOk, Is.True);
        Assert.That(hero.Inventory.Items.Single(i => i.Definition == stackOreDef).Durability, Is.EqualTo(1));

        // Item 5: Delegated reset rolls back tierCoins, extraCoins, Zen, and items on save failure.
        var resetFile = Path.Combine(this._tempDir, "reset-edge.json");
        var resetPlugIn = new ResetOptionsPlugIn
        {
            Configuration = new()
            {
                FileName = resetFile,
                Tiers = [new() { FromResets = 0, ToResets = 5, RequiredLevel = 350, LevelAfterReset = 1, Zen = 100, Coins = 5, CoinType = CashShopCoinType.WCoinC, Points = 100, Items = [new() { Group = 14, Number = 13, Count = 1 }] }],
                Delegated = new() { Enabled = true, ExtraZen = 50, ExtraCoins = 3, ExtraCoinType = CashShopCoinType.WCoinP },
            },
        };
        hero.Attributes![Stats.Level] = 350;
        hero.TryAddMoney(1000);
        hero.Account.WCoinC = 20;
        hero.Account.WCoinP = 10;
        var reqJewel = hero.PersistenceContext.CreateNew<Item>();
        reqJewel.Definition = rewardDef;
        reqJewel.Durability = 1;
        Assert.That(await hero.Inventory.AddItemAsync(reqJewel).ConfigureAwait(false), Is.True);
        var moneyBefore = hero.Money;
        saveGate.NextResults.Enqueue(false);
        Assert.That(await resetPlugIn.TryResetAsync(hero, npc: null, isDelegated: true).ConfigureAwait(false), Is.False);
        Assert.That((hero.Account.WCoinC, hero.Account.WCoinP, hero.Money), Is.EqualTo((20, 10, moneyBefore)));
        Assert.That(hero.Inventory.Items.Any(i => i.Definition == rewardDef), Is.True);

        // Item 6: Marriage unclear save keeps relationship state consistent instead of rolling back.
        var marriageFile = Path.Combine(this._tempDir, "marriage-edge.json");
        var marriage = new MarriagePlugIn
        {
            Configuration = new() { FileName = marriageFile, MinimumLevel = 50, RequireCeremonyLocation = false, CeremonyZenCost = 500, DivorceZenFee = 200 },
        };
        var (groom, _) = await this.EnterWithReviewViewsAsync("GroomU", "mgu1").ConfigureAwait(false);
        var (bride, _) = await this.EnterWithReviewViewsAsync("BrideU", "mgu2").ConfigureAwait(false);
        groom.Attributes![Stats.Level] = 100;
        bride.Attributes![Stats.Level] = 100;
        groom.TryAddMoney(1000);
        Assert.That((await marriage.ProposeAsync(groom, "BrideU").ConfigureAwait(false)).Success, Is.True);
        saveGate.ThrowUnclearOnce = true;
        var (accOk, _) = await marriage.AcceptAsync(bride).ConfigureAwait(false);
        Assert.That(accOk, Is.False);
        Assert.That(groom.SavesDisabled, Is.True);
        Assert.That(marriage.GetSpouseName("GroomU"), Is.EqualTo("BrideU"));

        // Item 7: Missing-definition Castle Siege pending reward removes record via storage cleanly.
        var missingReward = hero.PersistenceContext.CreateNew<CastleSiegePendingReward>();
        missingReward.CharacterId = hero.SelectedCharacter.Id;
        missingReward.ItemDefinitionId = Guid.NewGuid();
        await hero.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        await new CastleSiegePendingRewardPlugIn().PlayerStateChangedAsync(hero, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        using var verifyCtx = this.Game.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.Game.Configuration);
        Assert.That((await verifyCtx.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Where(r => r.CharacterId == hero.SelectedCharacter.Id), Is.Empty);

        // Item 8: /clearinv refuses cleanly when target.SavesDisabled is true without removing items or Zen.
        var clearInv = new ClearInventoryChatCommandPlugIn { Configuration = new() { RequireConfirmation = false, MoneyCost = 100 } };
        var moneyBeforeClear = hero.Money;
        var gem = hero.PersistenceContext.CreateNew<Item>();
        gem.Definition = rewardDef;
        gem.ItemSlot = 12;
        gem.Durability = 1;
        Assert.That(await hero.Inventory.AddItemAsync(gem).ConfigureAwait(false), Is.True);
        var invCountBeforeClear = hero.Inventory.Items.Count;
        var savesBeforeClear = saveGate.SaveCalls;
        typeof(Player).GetMethod("BlockSaves", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hero, null);
        Assert.That(hero.SavesDisabled, Is.True);
        await clearInv.HandleCommandAsync(hero, "/clearinv").ConfigureAwait(false);
        Assert.That(hero.Money, Is.EqualTo(moneyBeforeClear));
        Assert.That(hero.Inventory.Items.Count, Is.EqualTo(invCountBeforeClear));
        Assert.That(saveGate.SaveCalls, Is.EqualTo(savesBeforeClear));
    }

    private async Task<(Player Player, ReviewViews Views)> EnterWithReviewViewsAsync(string name, string loginName)
    {
        var inner = new PlayerViews();
        var views = new ReviewViews(inner);
        var player = new Player(this.Game, views);
        inner.Player = player;
        await this.EnterAsync(player, name).ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        return (player, views);
    }

    private SaveGate UseFailingPersistence()
    {
        var gate = new SaveGate();
        var provider = new InterceptingPersistenceProvider(this.World.PersistenceContextProvider, gate);
        this.Game = new GameContext(this.World.Configuration, provider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock);
        return gate;
    }

    private async Task<(SaveGate Gate, Player Player, ReviewViews Views)> EnterWithFailingPersistenceAsync(string name, string loginName)
    {
        var gate = this.UseFailingPersistence();
        var (player, views) = await this.EnterWithReviewViewsAsync(name, loginName).ConfigureAwait(false);
        return (gate, player, views);
    }

    /// <summary>Proxy intercepting <see cref="IContext.SaveChangesAsync"/> to simulate save failure or timeout.</summary>
    public class InterceptingPlayerContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private SaveGate _gate = null!;

        internal static IPlayerContext Create(IPlayerContext inner, SaveGate gate)
        {
            var proxy = Create<IPlayerContext, InterceptingPlayerContext>();
            var self = (InterceptingPlayerContext)(object)proxy;
            self._inner = inner;
            self._gate = gate;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name is nameof(IContext.SaveChangesAsync) or nameof(IContext.SavePairAtomicallyAsync))
            {
                this._gate.SaveCalls++;
                if (this._gate.ThrowUnclearOnce)
                {
                    this._gate.ThrowUnclearOnce = false;
                    return new ValueTask<bool>(Task.FromException<bool>(new TimeoutException("Unclear save.")));
                }

                if (this._gate.NextResults.Count > 0)
                {
                    return new ValueTask<bool>(this._gate.NextResults.Dequeue());
                }
            }

            if (targetMethod?.Name == nameof(IContext.CreateNew))
            {
                this._gate.OnCreateItem?.Invoke();
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    internal sealed class SaveGate
    {
        public Queue<bool> NextResults { get; } = [];

        public bool ThrowUnclearOnce { get; set; }

        public int SaveCalls { get; set; }

        public Action? OnCreateItem { get; set; }
    }

    private sealed class InterceptingPersistenceProvider(IPersistenceContextProvider inner, SaveGate gate) : IPersistenceContextProvider
    {
        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => InterceptingPlayerContext.Create(inner.CreateNewPlayerContext(gameConfiguration), gate);

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    private sealed class ReviewViews(PlayerViews inner) :
        ICustomPlugInContainer<IViewPlugIn>,
        IHnmoGiftCodesViewPlugIn,
        IHnmoMissionsViewPlugIn,
        IHnmoOnboardingViewPlugIn,
        IHnmoMarriageViewPlugIn,
        IHnmoResetsViewPlugIn
    {
        public List<string> GiftCodePayloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn => (this as T) ?? inner.GetPlugIn<T>();

        public ValueTask ShowGiftCodesAsync(string json, bool requested)
        {
            this.GiftCodePayloads.Add(json);
            return default;
        }

        public ValueTask ShowMissionsAsync(string json, bool requested) => default;

        public ValueTask ShowOnboardingAsync(string json, bool requested) => default;

        public ValueTask ShowMarriageAsync(string json, bool requested) => default;

        public ValueTask ShowResetsAsync(string json, bool requested = true) => default;
    }
}
