// <copyright file="Batch22BlockersP0Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #22 P0 blockers (QuestRequest, Werewolf Quarrel/Barracks/3rd class, quest stacks &amp; locks, and Lord Mix/CastleSeniorNPC).</summary>
[TestFixture]
internal sealed class Batch22BlockersP0Tests
{
    /// <summary>QuestRequest treats MaximumLevel &lt;= 0 as unlimited in both selection and start, while preserving positive caps.</summary>
    [Test]
    public void QuestRequestTreatsNonPositiveMaximumLevelAsUnlimited()
    {
        var unlimited = new QuestRequest
        {
            Exists = true,
            Level = 400,
            MinimumLevel = 150,
            MaximumLevel = 0,
            Money = 1_000_000,
            RequiredMoney = 100_000,
        };
        var negative = unlimited with { MaximumLevel = -1 };
        var capped = unlimited with { MaximumLevel = 399 };

        Assert.Multiple(() =>
        {
            Assert.That(unlimited.CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
            Assert.That(unlimited.CheckStart(), Is.EqualTo(QuestRequestResult.Allowed));
            Assert.That(negative.CheckSelection(), Is.EqualTo(QuestRequestResult.Allowed));
            Assert.That(negative.CheckStart(), Is.EqualTo(QuestRequestResult.Allowed));
            Assert.That(capped.CheckSelection(), Is.EqualTo(QuestRequestResult.Refused));
            Assert.That(capped.CheckStart(), Is.EqualTo(QuestRequestResult.Refused));
        });
    }

    /// <summary>QuestCompletionAction deducts exact stack pieces, refuses locked quest items, and binds rewards when bound quest items are consumed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QuestCompletionHandlesStacksLocksAndBoundRewardsAsync()
    {
        var world = new PlayerWorld();
        var stackDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 21,
            Name = "Sign of Lord",
            Width = 1,
            Height = 1,
            Durability = 255,
            IsActive = true,
        };
        var rewardDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
        };
        world.Configuration.Items.Add(stackDef);
        world.Configuration.Items.Add(rewardDef);

        var quest = new Model.QuestDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 5,
            Name = "Stack Quest",
            MinimumCharacterLevel = 150,
            MaximumCharacterLevel = 0,
        };
        quest.RequiredItems.Add(new Model.QuestItemRequirement
        {
            Id = Guid.NewGuid(),
            Item = stackDef,
            MinimumNumber = 3,
        });
        var rewardItemTemplate = new Model.Item { Id = Guid.NewGuid(), Definition = rewardDef, Durability = 1 };
        quest.Rewards.Add(new Model.QuestReward
        {
            Id = Guid.NewGuid(),
            RewardType = QuestRewardType.Item,
            Value = 1,
            ItemReward = rewardItemTemplate,
        });

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 406, ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.NpcDialog, Designation = "Priest Devin" };
        npcDef.Quests.Add(quest);
        world.Configuration.Monsters.Add(npcDef);

        var safety = new AccountSafetyPlugIn { Configuration = new AccountSafetyConfiguration { ItemLockEnabled = true, UnlockWaitHours = 0 } };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.SelectedCharacter!.CharacterClass = world.Class;
            var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef, X1 = 10, Y1 = 10, X2 = 10, Y2 = 10 }, npcDef, world.FirstMap);
            await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
            player.Position = npc.Position;
            await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
            Assert.That(player.OpenedNpc, Is.SameAs(npc));

            var state = player.PersistenceContext.CreateNew<CharacterQuestState>();
            state.Group = 0;
            state.ActiveQuest = quest;
            player.SelectedCharacter.QuestStates.Add(state);

            var stack = player.PersistenceContext.CreateNew<Item>();
            stack.Definition = stackDef;
            stack.ItemSlot = 12;
            stack.Durability = 5;
            Assert.That(await player.Inventory!.AddItemAsync(12, stack).ConfigureAwait(false), Is.True);

            // Locked stack must refuse completion.
            Assert.That(safety.TryLockItem(player, "inventory", stack, out _), Is.True);
            await new QuestCompletionAction().CompleteQuestAsync(player, 0, 5).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(state.ActiveQuest, Is.Not.Null, "Locked quest item must prevent completion.");
                Assert.That(stack.Durability, Is.EqualTo(5));
            });

            // Unlock and bind stack: completion takes 3 pieces (leaving 2) and binds the reward item.
            Assert.That(safety.TryUnlockItem(player, "inventory", stack.ItemSlot, string.Empty, out _), Is.True);
            GiftItemRegistry.Instance.Bind(stack);
            await new QuestCompletionAction().CompleteQuestAsync(player, 0, 5).ConfigureAwait(false);

            var reward = player.Inventory.Items.FirstOrDefault(i => i.Definition == rewardDef);
            Assert.Multiple(() =>
            {
                Assert.That(state.LastFinishedQuest, Is.EqualTo(quest));
                Assert.That(stack.Durability, Is.EqualTo(2), "Only 3 of 5 stack pieces should be consumed.");
                Assert.That(reward, Is.Not.Null, "Reward item should be added.");
                Assert.That(player.GameContext.Restrictions.IsBound(reward!), Is.True, "Reward from bound quest item must be bound.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Completing a 3rd class evolution quest invokes BackToCharacterSelection logout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThirdClassQuestCompletionReturnsToCharacterSelectionAsync()
    {
        var world = new PlayerWorld();
        var nextClass = new Model.CharacterClass { Id = Guid.NewGuid(), Name = "Blade Master", Number = 18, IsActive = true };
        world.Class.NextGenerationClass = nextClass;
        world.Configuration.CharacterClasses.Add(nextClass);

        var quest = new Model.QuestDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 6,
            Name = "3rd Class",
            MinimumCharacterLevel = 400,
            MaximumCharacterLevel = 0,
        };
        quest.Rewards.Add(new Model.QuestReward { Id = Guid.NewGuid(), RewardType = QuestRewardType.CharacterEvolutionSecondToThird });

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 406, ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.NpcDialog, Designation = "Priest Devin" };
        npcDef.Quests.Add(quest);
        world.Configuration.Monsters.Add(npcDef);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var character = player.SelectedCharacter!;
            var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef, X1 = 10, Y1 = 10, X2 = 10, Y2 = 10 }, npcDef, world.FirstMap);
            await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
            player.Position = npc.Position;
            await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

            var state = player.PersistenceContext.CreateNew<CharacterQuestState>();
            state.Group = 0;
            state.ActiveQuest = quest;
            character.QuestStates.Add(state);

            await new QuestCompletionAction().CompleteQuestAsync(player, 0, 6).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(character.CharacterClass, Is.EqualTo(nextClass));
                Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Werewolf Quarrel (NPC 407) warps eligible quest players and nearby party members into Barracks of Balgass.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WerewolfQuarrelWarpsPlayerAndNearbyPartyToBarracksAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = int.MaxValue;
        world.StoredValues.Add((Stats.Level, 380));

        var barracksDef = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 41, Discriminator = 0, Name = "Barracks", TerrainData = new byte[3 + (256 * 256)], ExpMultiplier = 1 };
        var barracksGate = new Model.ExitGate { Id = Guid.NewGuid(), Map = barracksDef, IsSpawnGate = true, X1 = 10, Y1 = 10, X2 = 12, Y2 = 12 };
        barracksDef.ExitGates.Add(barracksGate);
        world.Configuration.Maps.Add(barracksDef);
        world.AddMap(new GameMap(barracksDef, logger: world.Logger));

        var quest5 = new Model.QuestDefinition { Id = Guid.NewGuid(), Group = 0, Number = 5, Name = "Barracks Quest", MinimumCharacterLevel = 350, MaximumCharacterLevel = 0 };
        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = WerewolfQuarrelNpcPlugIn.NpcNumber, ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.NpcDialog, Designation = "Werewolf Quarrel" };
        world.Configuration.Monsters.Add(npcDef);
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new WerewolfQuarrelNpcPlugIn());

        var (leader, leaderViews) = await world.EnterAsync().ConfigureAwait(false);
        var (member, memberViews) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            leader.TryAddMoney(5_000_000);
            member.TryAddMoney(5_000_000);
            leader.Position = new Point(100, 100);
            member.Position = new Point(105, 100);

            var qState = leader.PersistenceContext.CreateNew<CharacterQuestState>();
            qState.Group = 0;
            qState.ActiveQuest = quest5;
            leader.SelectedCharacter!.QuestStates.Add(qState);

            Assert.That(world.PartyManager.CreateParty(leader, member), Is.Not.Null);

            var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef, X1 = 100, Y1 = 100, X2 = 100, Y2 = 100 }, npcDef, world.FirstMap);
            npc.Position = new Point(100, 100);
            await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
            await new TalkNpcAction().TalkToNpcAsync(leader, npc).ConfigureAwait(false);
            await leader.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await member.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            var leaderLog = string.Join(" | ", leaderViews.TakeLog());
            var memberLog = string.Join(" | ", memberViews.TakeLog());

            Assert.Multiple(() =>
            {
                Assert.That(leader.CurrentMap?.Definition, Is.EqualTo(barracksDef), $"Leader log: {leaderLog}; state={leader.PlayerState.CurrentState}; level={leader.Attributes![Stats.Level]}; opened={leader.OpenedNpc?.Definition.Number}");
                Assert.That(member.CurrentMap?.Definition, Is.EqualTo(barracksDef), $"Member log: {memberLog}");
                Assert.That(leader.Money, Is.EqualTo(2_000_000), $"Leader log: {leaderLog}");
                Assert.That(member.Money, Is.EqualTo(2_000_000), $"Member log: {memberLog}");
            });
        }
        finally
        {
            await member.DisposeAsync().ConfigureAwait(false);
            await leader.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>NpcWindows.IsCrafting includes CastleSeniorNPC, and LordsMixCrafting.IsPeriodExpired uses server-time day boundaries.</summary>
    [Test]
    public void CastleSeniorIsCraftingAndLordsMixUsesServerTimeZoneDayBoundary()
    {
        Assert.That(NpcWindows.IsCrafting(NpcWindow.CastleSeniorNPC), Is.True);

        var utcPlus7 = TimeZoneInfo.CreateCustomTimeZone("UTC+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");

        // 23:30 UTC (06:30 UTC+7) -> 00:30 UTC next day (07:30 UTC+7): SAME local day in UTC+7!
        var t1 = new DateTime(2026, 12, 1, 23, 30, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 12, 2, 0, 30, 0, DateTimeKind.Utc);
        Assert.That(LordsMixCrafting.IsPeriodExpired(t1, t2, LordsMixLimitPeriod.Day, utcPlus7), Is.False);
        Assert.That(LordsMixCrafting.IsPeriodExpired(t1, t2, LordsMixLimitPeriod.Day, TimeZoneInfo.Utc), Is.True);

        // 16:30 UTC (23:30 UTC+7) -> 17:30 UTC (00:30 UTC+7 next day): NEW local day in UTC+7!
        var t3 = new DateTime(2026, 12, 1, 16, 30, 0, DateTimeKind.Utc);
        var t4 = new DateTime(2026, 12, 1, 17, 30, 0, DateTimeKind.Utc);
        Assert.That(LordsMixCrafting.IsPeriodExpired(t3, t4, LordsMixLimitPeriod.Day, utcPlus7), Is.True);
        Assert.That(LordsMixCrafting.IsPeriodExpired(t3, t4, LordsMixLimitPeriod.Day, TimeZoneInfo.Utc), Is.False);
    }
}
