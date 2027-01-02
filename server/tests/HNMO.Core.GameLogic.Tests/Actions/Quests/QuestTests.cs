// <copyright file="QuestTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Quests;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Gens;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the quests. The player has level 300 and 500 of money.</summary>
[TestFixture]
internal class QuestTests : ActionTestBase
{
    private readonly Model.MonsterDefinition _monster = new() { Id = Guid.NewGuid(), Number = 90, Designation = "Hound" };
    private NonPlayerCharacter _npc = null!;

    private Model.MonsterDefinition Npcs => (Model.MonsterDefinition)this._npc.Definition;

    private CharacterQuestState State => this.Player.SelectedCharacter!.QuestStates.Single();

    [SetUp]
    public async Task SetUpAsync()
    {
        this.Player.Attributes!.AddElement(new SimpleElement(300, AggregateType.AddRaw), Stats.Level);
        this._npc = this.Npc(NpcWindow.NpcDialog);
        await this.TalkAsync().ConfigureAwait(false);
    }

    /// <summary>Selecting tells the step, but only if the quest is offered with another number than its own.</summary>
    [Test]
    public async Task SelectAsync()
    {
        this.Quest(5, 7, startingNumber: 6);
        this.Quest(5, 9, startingNumber: 9);
        Assert.That(await this.SelectAsync(5, 6).ConfigureAwait(false), Is.EqualTo(new[] { "step 5/6" }));
        foreach (var number in new short[] { 7, 8, 9 })
        {
            Assert.That(await this.SelectAsync(5, number).ConfigureAwait(false), Is.Empty);
        }

        Assert.That(await this.SelectAsync(4, 6).ConfigureAwait(false), Is.Empty);
        await this.StartAsync(5, 9).ConfigureAwait(false);
        Assert.That(await this.SelectAsync(5, 6).ConfigureAwait(false), Is.EqualTo(new[] { "progress 5/9 False" }));
        Assert.That(await this.StartAsync(5, 6).ConfigureAwait(false), Is.EqualTo(new[] { "progress 5/9 False" }));
    }

    /// <summary>The start takes the money. What was done before is forgotten.</summary>
    [Test]
    public async Task StartQuestAsync()
    {
        this.Quest(1, 2, 3).RequiredStartMoney = 500;
        Assert.That(await this.StartAsync(1, 3).ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "started 1/2" }));
        Assert.That((this.State.Group, this.State.ActiveQuest!.Number, this.State.ClientActionPerformed, this.State.LastFinishedQuest), Is.EqualTo(((short)1, (short)2, false, default(QuestDefinition))));
        await new QuestCancelAction().CancelQuestAsync(this.Player, 1, 2).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "cancelled 1/2" }));
        Assert.That((this.State.ActiveQuest, this.Player.Money), Is.EqualTo((default(QuestDefinition), 0)));
        Assert.That(await this.StartAsync(1, 2).ConfigureAwait(false), Is.EqualTo(new[] { "BlueNormal: You don't have enough Zen to go on." }));
        Assert.That(this.State.ActiveQuest, Is.Null);
    }

    /// <summary>The level has to fit, the class too, and the player has to talk with the NPC while it's alive.</summary>
    [Test]
    public async Task CantStartAsync()
    {
        (this.Quest(1, 1).MinimumCharacterLevel, this.Quest(1, 2).MaximumCharacterLevel) = (301, 299);
        this.Quest(1, 3).QualifiedCharacter = new Model.CharacterClass { Id = Guid.NewGuid() };
        this.Quest(1, 4).QualifiedCharacter = this.World.Class;
        foreach (var number in new short[] { 1, 2, 3 })
        {
            Assert.That(await this.StartAsync(1, number).ConfigureAwait(false), Is.Empty);
        }

        Assert.That(this.Player.GetAvailableQuestsOfOpenedNpc().Select(x => x.Number), Is.EqualTo(new short[] { 4 }));
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        this.Views.TakeLog();
        Assert.That(await this.StartAsync(1, 4).ConfigureAwait(false), Is.Empty);
        Assert.That(this.Player.GetAvailableQuestsOfOpenedNpc(), Is.Empty);
        await this.TalkAsync().ConfigureAwait(false);
        await this.KillAsync().ConfigureAwait(false);
        Assert.That(await this.StartAsync(1, 4).ConfigureAwait(false), Is.Empty);
        Assert.That(this.Player.SelectedCharacter!.QuestStates, Is.Empty);
    }

    /// <summary>Two quests with the same number for different classes: the own one is found.</summary>
    [Test]
    public async Task ClassesAsync()
    {
        this.Quest(0, 1, 11).QualifiedCharacter = new Model.CharacterClass { Id = Guid.NewGuid() };
        var own = this.Quest(0, 1, 12);
        own.QualifiedCharacter = this.World.Class;
        await this.StartAsync(0, 1).ConfigureAwait(false);
        Assert.That(this.State.ActiveQuest, Is.SameAs(own));
    }

    /// <summary>The own number of a quest comes before the one with which another quest is offered.</summary>
    [Test]
    public void SameNumber()
    {
        var other = this.Quest(1, 7, 6);
        Assert.That(this.Player.GetQuest(1, 6), Is.SameAs(other));
        var quest = this.Quest(1, 6);
        Assert.That(this.Player.GetQuest(1, 6), Is.SameAs(quest));
    }

    /// <summary>A finished quest can't be had again, unless it's repeatable. In the first group that also counts for earlier ones.</summary>
    /// <param name="group">The group.</param>
    /// <param name="isRepeatable">Whether they are repeatable.</param>
    /// <param name="expected">The numbers which are offered after the second one is finished.</param>
    [TestCase(0, false, "3")]
    [TestCase(1, false, "1 3")]
    [TestCase(0, true, "1 2 3")]
    public async Task FinishedAsync(int group, bool isRepeatable, string expected)
    {
        for (short number = 1; number <= 3; number++)
        {
            this.Quest((short)group, number).Repeatable = isRepeatable;
        }

        await this.StartAsync((short)group, 2).ConfigureAwait(false);
        Assert.That(this.Player.GetAvailableQuestsOfOpenedNpc(), Is.Empty);
        Assert.That(await this.CompleteAsync((short)group, 2).ConfigureAwait(false), Is.EqualTo(new[] { $"completed {group}/2" }));
        Assert.That((this.State.ActiveQuest, this.State.LastFinishedQuest!.Number), Is.EqualTo((default(QuestDefinition), (short)2)));
        Assert.That(string.Join(' ', this.Player.GetAvailableQuestsOfOpenedNpc().Select(x => x.Number)), Is.EqualTo(expected));
        Assert.That(await this.StartAsync((short)group, 2).ConfigureAwait(false), isRepeatable ? Is.EqualTo(new[] { $"started {group}/2" }) : Is.Empty);
    }

    /// <summary>Some quests wait until the client says that it did something.</summary>
    [Test]
    public async Task ClientActionAsync()
    {
        this.Quest(1, 1).RequiresClientAction = true;
        this.Quest(2, 1);
        await this.StartAsync(1, 1).ConfigureAwait(false);
        await this.StartAsync(2, 1).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        new QuestClientAction().ClientAction(this.Player, 1, 2);
        new QuestClientAction().ClientAction(this.Player, 2, 1);
        Assert.That(this.Player.SelectedCharacter!.QuestStates.Any(x => x.ClientActionPerformed), Is.False);
        new QuestClientAction().ClientAction(this.Player, 1, 1);
        Assert.That(() => this.Player.GetQuestState(1)!.ClientActionPerformed, Is.True.After(2000, 5));
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.EqualTo(new[] { "completed 1/1" }));
        Assert.That(this.Player.GetQuestState(1)!.ClientActionPerformed, Is.False);
    }

    /// <summary>Only the kills of the right monsters count, up to the needed number, also by a pet.</summary>
    [Test]
    public async Task KillsAsync()
    {
        var killed = new QuestMonsterKillCountPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(killed);
        var quest = this.Quest(1, 1);
        quest.Name = "Hunt";
        quest.RequiredMonsterKills.Add(new Model.QuestMonsterKillRequirement { Id = Guid.NewGuid(), Monster = this._monster, MinimumNumber = 2 });
        await this.KillMonsterAsync(this._monster, this.Player).ConfigureAwait(false);
        await this.StartAsync(1, 1).ConfigureAwait(false);
        await this.KillMonsterAsync(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 91 }, this.Player).ConfigureAwait(false);
        await this.KillMonsterAsync(this._monster, TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        await this.KillMonsterAsync(this._monster, this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: [Hunt] Defeat Hound - 1/2" }));
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        killed.Configuration!.Message = "{1}: {2} of {3}||vi={1}: {2}";
        await this.KillMonsterAsync(this._monster, new TestCombatant(CombatantKind.Pet) { Owner = this.Player }).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: Hound: 2 of 2" }));
        await this.KillMonsterAsync(this._monster, this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        var progress = this.State.RequirementStates.Single();
        Assert.That(progress.KillCount, Is.EqualTo(2));
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.EqualTo(new[] { "completed 1/1" }));
        Assert.That(this.State.RequirementStates, Is.Empty);
        Assert.That(await this.Player.PersistenceContext.GetByIdAsync<QuestMonsterKillRequirementState>(progress.GetId()).ConfigureAwait(false), Is.Null);
    }

    /// <summary>The needed items are taken, but no others. Worn ones don't count, and no item counts twice.</summary>
    [Test]
    public async Task ItemsAsync()
    {
        var kind = this.Kind(0);
        var quest = this.Quest(1, 1);
        quest.RequiredItems.Add(new Model.QuestItemRequirement { Id = Guid.NewGuid(), Item = kind, MinimumNumber = 1 });
        quest.RequiredItems.Add(new Model.QuestItemRequirement { Id = Guid.NewGuid(), Item = kind, MinimumNumber = 1 });
        await this.StartAsync(1, 1).ConfigureAwait(false);
        await this.AddAsync(0, kind).ConfigureAwait(false);
        await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);
        await this.AddAsync(20, kind).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(3));
        await this.AddAsync(15, kind).ConfigureAwait(false);
        var stored = this.Player.PersistenceContext.CreateNew<Item>();
        stored.Definition = kind;
        stored.ItemSlot = 14;
        stored.Durability = 1;
        await this.Player.Inventory!.AddItemAsync(14, stored).ConfigureAwait(false);
        await this.AddAsync(21, kind).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.EqualTo(new[] { "removed 14", "removed 15", "completed 1/1" }));
        Assert.That(this.Player.Inventory.Items.Select(x => x.ItemSlot).Order(), Is.EqualTo(new byte[] { 0, Bag, 20, 21 }));
        Assert.That(await this.Player.PersistenceContext.GetByIdAsync<Item>(stored.GetId()).ConfigureAwait(false), Is.Null);
    }

    /// <summary>All kinds of rewards which change neither the class nor an attribute.</summary>
    [Test]
    public async Task RewardsAsync()
    {
        var rules = new Rules();
        this.World.QuestRules = rules;
        var quest = this.Quest(1, 1);
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 77 };
        Reward(quest, QuestRewardType.Money, 100);
        Reward(quest, QuestRewardType.Item, 2).ItemReward = ModelBuilder.Item(this.Kind());
        Reward(quest, QuestRewardType.Item, 0).ItemReward = ModelBuilder.Item(this.Kind());
        Reward(quest, QuestRewardType.LevelUpPoints, 20);
        Reward(quest, QuestRewardType.GensAttribution, 2);
        Reward(quest, QuestRewardType.Skill, 0).SkillReward = skill;
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        this.Player.Attributes!.AddElement(new SimpleElement(50, AggregateType.AddRaw), Stats.Level);
        Assert.That(await GensRegister.JoinAsync(this.Player, GensType.Vanert).ConfigureAwait(false), Is.EqualTo(GensJoinResult.Success));
        this.Player.GensMember!.Contribution = 100;
        await this.StartAsync(1, 1).ConfigureAwait(false);
        var log = await this.CompleteAsync(1, 1).ConfigureAwait(false);
        Assert.That(this.Player.GensMember.Contribution, Is.EqualTo(102));
        Assert.That(log[..4], Is.EqualTo(new[] { "money 600", "new 12 x255", "new 13 x255", "new 14 x255" }));
        Assert.That(log[^1], Is.EqualTo("completed 1/1"));
        Assert.That((this.Player.SelectedCharacter!.LevelUpPoints, this.Player.SkillList!.ContainsSkill(77)), Is.EqualTo((20, true)));
        Assert.That(rules.Log, Is.EqualTo(new[] { "reward 0", "reward 0", "reward 0" }));
    }

    /// <summary>The experience comes too, and in the first group everybody nearby sees the rewards.</summary>
    [Test]
    public async Task LegacyRewardsAsync()
    {
        var (other, views) = await this.EnterAsync("B").ConfigureAwait(false);
        var quest = this.Quest(0, 1);
        Reward(quest, QuestRewardType.LevelUpPoints, 20);
        Reward(quest, QuestRewardType.Experience, 1000);
        this.Views.TakeLog();
        views.TakeLog();
        await this.StartAsync(0, 1).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(0, 1).ConfigureAwait(false), Is.EqualTo(new[] { "reward A LevelUpPoints 20", "Normal +1000", "reward A Experience 1000", "completed 0/1" }));
        Assert.That(this.Player.SelectedCharacter!.Experience, Is.EqualTo(1000));
        Assert.That(() => views.TakeLog(), Is.EqualTo(new[] { "reward A LevelUpPoints 20", "reward A Experience 1000" }).After(500));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>QUEST-MARLON-RETRO-001: one more point for each level counts for the levels since the quest was possible.</summary>
    /// <param name="isHeroQuest">Whether the attribute of the finished hero quest is raised, and not the points for each level.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MorePointsAsync(bool isHeroQuest)
    {
        var quest = this.Quest(0, 2);
        var attribute = isHeroQuest ? Stats.GainHeroStatusQuestCompleted : Stats.PointsPerLevelUp;
        (quest.MinimumCharacterLevel, this.Player.SelectedCharacter!.LevelUpPoints) = (220, 15);
        Reward(quest, QuestRewardType.Attribute, 1).AttributeReward = ModelBuilder.Stored(attribute);
        Reward(quest, QuestRewardType.Attribute, 4).AttributeReward = ModelBuilder.Stored(Stats.CurrentHealth);
        await this.StartAsync(0, 2).ConfigureAwait(false);
        await this.CompleteAsync(0, 2).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.EqualTo(95));
        Assert.That((this.Player.Attributes![attribute], this.Player.Attributes[Stats.CurrentHealth]), Is.EqualTo((1f, 54f)));
        Assert.That(this.Player.SelectedCharacter.Attributes.Single(x => x.Definition == attribute).Value, Is.EqualTo(1));
    }

    /// <summary>If something doesn't fit, nothing is taken and nothing is given.</summary>
    /// <param name="type">The kind of reward.</param>
    /// <param name="value">Its value.</param>
    /// <param name="message">What the player is told.</param>
    [TestCase(QuestRewardType.Item, 65, "Your inventory is full.")]
    [TestCase(QuestRewardType.Money, 501, "You can't receive all of the Zen because you already carry too much.")]
    public async Task NoSpaceAsync(QuestRewardType type, int value, string message)
    {
        var quest = this.Quest(1, 1);
        var reward = Reward(quest, type, value);
        reward.ItemReward = ModelBuilder.Item(this.Kind());
        await this.StartAsync(1, 1).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.EqualTo(new[] { $"BlueNormal: {message}" }));
        Assert.That((this.Player.Inventory!.Items.Any(), this.State.ActiveQuest), Is.EqualTo((false, quest)));
        reward.Value--;
        Assert.That((await this.CompleteAsync(1, 1).ConfigureAwait(false))[^1], Is.EqualTo("completed 1/1"));
        Assert.That((this.Player.Inventory.Items.Count(), this.Player.Money), Is.EqualTo(type == QuestRewardType.Item ? (64, 500) : (0, 1000)));
    }

    /// <summary>The next class comes with its own values. What the character has stays.</summary>
    [Test]
    public async Task EvolutionAsync()
    {
        var next = this.NextClass(2);
        next.IsMasterClass = true;
        next.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.CurrentHealth), 1, false) { Id = Guid.NewGuid() });
        next.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.MasterLevel), 7, false) { Id = Guid.NewGuid() });
        Reward(this.Quest(0, 1), QuestRewardType.CharacterEvolutionFirstToSecond, 2);
        await this.StartAsync(0, 1).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(0, 1).ConfigureAwait(false), Is.EqualTo(new[] { "reward A CharacterEvolutionFirstToSecond 2", "stats", "completed 0/1" }));
        var character = this.Player.SelectedCharacter!;
        Assert.That(character.CharacterClass, Is.SameAs(next));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.CurrentHealth).Value, Is.EqualTo(50));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.MasterLevel).Value, Is.EqualTo(7));

        // The player still fights with the values of the class with which it came, so it doesn't gain the experience of the new one yet.
        this.Player.Attributes!.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.Level);
        await this.Player.AddExperienceAsync(1000).ConfigureAwait(false);
        Assert.That(character.MasterExperience, Is.Zero);
    }

    /// <summary>Batch 71 #4: class evolution outside group 0 still sends the evolution reward and immediate stats refresh without re-login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EvolutionOutsideGroupZeroNotifiesClientImmediatelyAsync()
    {
        var next = this.NextClass(2);
        next.IsActive = true;
        Reward(this.Quest(1, 7), QuestRewardType.CharacterEvolutionFirstToSecond, 2);
        await this.StartAsync(1, 7).ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 7).ConfigureAwait(false), Is.EqualTo(new[] { "reward A CharacterEvolutionFirstToSecond 2", "stats", "completed 1/7" }));
        Assert.That(this.Player.SelectedCharacter!.CharacterClass, Is.SameAs(next));
    }

    /// <summary>QUEST-CLASSIC-GATE-001, and other classes which can't be played.</summary>
    /// <param name="realm">The season.</param>
    /// <param name="type">Which change of the class it is.</param>
    /// <param name="number">The number of the next class; -1 if there is none.</param>
    /// <param name="isActive">Whether that class is active.</param>
    /// <param name="expected">Whether the player can have the quest.</param>
    [TestCase(RealmKind.Classic, QuestRewardType.CharacterEvolutionSecondToThird, 3, true, false)]
    [TestCase(RealmKind.Classic, QuestRewardType.CharacterEvolutionSecondToThird, 2, true, false)]
    [TestCase(RealmKind.Classic, QuestRewardType.CharacterEvolutionFirstToSecond, 3, true, false)]
    [TestCase(RealmKind.Classic, QuestRewardType.CharacterEvolutionFirstToSecond, 2, true, true)]
    [TestCase(RealmKind.SeasonSix, QuestRewardType.CharacterEvolutionSecondToThird, 3, true, true)]
    [TestCase(RealmKind.SeasonNine, QuestRewardType.CharacterEvolutionSecondToThird, 3, true, true)]
    [TestCase(RealmKind.Arena, QuestRewardType.CharacterEvolutionSecondToThird, 3, true, true)]
    [TestCase(RealmKind.SeasonSix, QuestRewardType.CharacterEvolutionSecondToThird, 3, false, false)]
    [TestCase(RealmKind.SeasonSix, QuestRewardType.CharacterEvolutionSecondToThird, -1, true, false)]
    public async Task ClassLimitAsync(RealmKind realm, QuestRewardType type, int number, bool isActive, bool expected)
    {
        if (number >= 0)
        {
            this.NextClass(number).IsActive = isActive;
        }

        Reward(this.Quest(0, 1), type, 1);
        this.World.Realm = realm;
        Assert.That(this.Player.GetAvailableQuestsOfOpenedNpc().Any(), Is.EqualTo(expected));
        Assert.That((await this.StartAsync(0, 1).ConfigureAwait(false)).Length, Is.EqualTo(expected ? 1 : 0));

        // It was begun before the class was closed.
        this.World.Realm = RealmKind.SeasonSix;
        if (number >= 0)
        {
            this.World.Class.NextGenerationClass!.IsActive = true;
            await this.StartAsync(0, 1).ConfigureAwait(false);
            this.World.Class.NextGenerationClass.IsActive = isActive;
            this.World.Realm = realm;
            var log = await this.CompleteAsync(0, 1).ConfigureAwait(false);
            if (expected && type == QuestRewardType.CharacterEvolutionSecondToThird)
            {
                Assert.That(log.TakeLast(2), Is.EqualTo(new[] { "completed 0/1", "logout BackToCharacterSelection" }));
            }
            else
            {
                Assert.That(log.LastOrDefault(), Is.EqualTo(expected ? "completed 0/1" : null));
            }
        }
    }

    /// <summary>A quest is only finished at its own NPC, and giving up works everywhere.</summary>
    [Test]
    public async Task OtherNpcAsync()
    {
        this.Quest(1, 1);
        await this.StartAsync(1, 1).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        this.Views.TakeLog();
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        this._npc = this.Npc(NpcWindow.NpcDialog, 8);
        await this.TalkAsync().ConfigureAwait(false);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        await new QuestCancelAction().CancelQuestAsync(this.Player, 1, 2).ConfigureAwait(false);
        Assert.That(this.State.ActiveQuest, Is.Not.Null);
        await new QuestCancelAction().CancelQuestAsync(this.Player, 1, 1).ConfigureAwait(false);
        Assert.That((this.State.ActiveQuest, this.State.LastFinishedQuest), Is.EqualTo((default(QuestDefinition), default(QuestDefinition))));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "cancelled 1/1" }));
    }

    /// <summary>While items lie in a crafting window, nothing is finished.</summary>
    [Test]
    public async Task OpenWindowAsync()
    {
        this.Quest(1, 1);
        await this.StartAsync(1, 1).ConfigureAwait(false);
        this.Player.BackupInventory = new(this.Player.Inventory!);
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.Empty);
        this.Player.BackupInventory = null;
        Assert.That(await this.CompleteAsync(1, 1).ConfigureAwait(false), Is.EqualTo(new[] { "completed 1/1" }));
    }

    /// <summary>The dead get no effects.</summary>
    [Test]
    public async Task NoEffectForDeadAsync()
    {
        var rules = new Rules();
        this.World.QuestRules = rules;
        await this.KillAsync().ConfigureAwait(false);
        await new NpcBuffRequestAction().RequestBuffAsync(this.Player).ConfigureAwait(false);
        Assert.That(rules.Log, Is.Empty);
    }

    /// <summary>The effects of an NPC depend on the level. Other rules can take their place.</summary>
    [Test]
    public async Task EffectsAsync()
    {
        foreach (var (number, minimum, maximum) in new (short, int?, int?)[] { (1, null, null), (2, 300, 300), (3, 301, null), (4, null, 299) })
        {
            var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, Duration = ModelBuilder.PowerUp(Stats.Level, 60).Boost };
            this.Npcs.Buffs.Add(new Model.Buff { Id = Guid.NewGuid(), MagicEffectDefinition = effect, MinimumLevel = minimum, MaximumLevel = maximum });
        }

        var rules = new Rules { IsGiving = true };
        this.World.QuestRules = rules;
        await new NpcBuffRequestAction().RequestBuffAsync(this.Player).ConfigureAwait(false);
        Assert.That((this.Player.HasEffect(1), rules.Log.Single()), Is.EqualTo((false, "effects 7")));
        rules.IsGiving = false;
        await new NpcBuffRequestAction().RequestBuffAsync(this.Player).ConfigureAwait(false);
        Assert.That(new short[] { 1, 2, 3, 4 }.Where(this.Player.HasEffect), Is.EqualTo(new short[] { 1, 2 }));
        rules.Log.Clear();
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await new NpcBuffRequestAction().RequestBuffAsync(this.Player).ConfigureAwait(false);
        Assert.That(rules.Log, Is.Empty);
    }

    /// <summary>The way to the maps of the third class: the quest, the level, the money and the season.</summary>
    /// <param name="map">The number of the map.</param>
    /// <param name="active">The active quest.</param>
    /// <param name="finished">The last finished quest.</param>
    /// <param name="level">The level.</param>
    /// <param name="money">The money.</param>
    /// <param name="realm">The season.</param>
    /// <param name="expected">What the client is told.</param>
    [TestCase(41, 5, 4, 350, 3000000, RealmKind.SeasonSix, "money 0,closed 7,map")]
    [TestCase(41, 0, 5, 350, 3000001, RealmKind.SeasonNine, "money 1,closed 7,map")]
    [TestCase(41, 6, 5, 400, 3000000, RealmKind.SeasonSix, "money 0,closed 7,map")]
    [TestCase(41, 4, 3, 400, 3000000, RealmKind.SeasonSix, "")]
    [TestCase(41, 0, 0, 400, 3000000, RealmKind.SeasonSix, "")]
    [TestCase(41, 5, 4, 349, 3000000, RealmKind.SeasonSix, "BlueNormal: Your level is too low to enter this map.")]
    [TestCase(41, 5, 4, 350, 2999999, RealmKind.SeasonSix, "BlueNormal: You don't have enough Zen to enter Barracks.")]
    [TestCase(41, 5, 4, 350, 3000000, RealmKind.Classic, "BlueNormal: This map isn't available here.")]
    [TestCase(42, 6, 5, 400, 0, RealmKind.SeasonSix, "closed 7,map")]
    [TestCase(42, 5, 4, 400, 0, RealmKind.SeasonSix, "")]
    [TestCase(42, 6, 5, 399, 0, RealmKind.SeasonSix, "BlueNormal: Your level is too low to enter this map.")]
    public async Task QuestMapAsync(int map, int active, int finished, int level, int money, RealmKind realm, string expected)
    {
        this.World.Realm = realm;
        this.World.Configuration.MaximumInventoryMoney = 4000000;
        var gate = this.AddQuestMap((short)map);
        gate.Map!.Name = "Barracks";
        await this.TalkAsync().ConfigureAwait(false);
        this.Money = money;
        this.Player.Attributes!.AddElement(new SimpleElement(level - 300, AggregateType.AddRaw), Stats.Level);
        this.Player.SelectedCharacter!.QuestStates.Add(new Model.CharacterQuestState
        {
            Id = Guid.NewGuid(),
            ActiveQuest = active == 0 ? null : new Model.QuestDefinition { Id = Guid.NewGuid(), Number = (short)active },
            LastFinishedQuest = finished == 0 ? null : new Model.QuestDefinition { Id = Guid.NewGuid(), Number = (short)finished },
        });
        EnterQuestMapAction action = map == 41 ? new EnterBarracksOfBalgassAction() : new EnterBalgassRefugeeAction();
        await action.TryEnterQuestMapAsync(this.Player).ConfigureAwait(false);
        Assert.That(string.Join(',', this.Views.TakeLog()), Is.EqualTo(expected));
        if (expected.EndsWith("map", StringComparison.Ordinal))
        {
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That((this.Player.CurrentMap!.Definition.Number, this.Player.Position.X), Is.EqualTo(((short)map, gate.X1)));
        }
    }

    /// <summary>An NPC brings the player from the town to the market, and back.</summary>
    /// <param name="from">The map.</param>
    /// <param name="target">The other map.</param>
    /// <param name="case">What is different.</param>
    /// <param name="expected">What the client is told.</param>
    [TestCase(0, 79, "", "closed 7,map")]
    [TestCase(79, 0, "", "closed 7,map")]
    [TestCase(1, 79, "", "")]
    [TestCase(1, 0, "", "")]
    [TestCase(0, 79, "closed", "")]
    [TestCase(0, 79, "realm", "BlueNormal: realm")]
    [TestCase(0, 79, "classic", "BlueNormal: This map isn't available here.")]
    public async Task MarketAsync(int from, int target, string @case, string expected)
    {
        this.World.Realm = @case == "classic" ? RealmKind.Classic : RealmKind.SeasonSix;
        this.World.FirstMap.Definition.Number = (short)from;
        var gate = this.AddQuestMap((short)target);
        await this.TalkAsync().ConfigureAwait(false);
        if (@case == "closed")
        {
            await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        }
        else if (@case == "realm")
        {
            this.Restrictions.Refused.Add(RestrictedAction.Warp);
        }

        this.Views.TakeLog();
        await new EnterMarketPlaceAction().WarpToMarketPlaceAsync(this.Player).ConfigureAwait(false);
        Assert.That(string.Join(',', this.Views.TakeLog()), Is.EqualTo(expected));
        if (expected == "closed 7,map")
        {
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That((this.Player.CurrentMap!.Definition.Number, this.Player.Position.X), Is.EqualTo(((short)target, gate.X1)));
        }
    }

    /// <summary>Where the realm doesn't allow it nobody gets there, without a dialog too, and if there is no free tile, the money comes back.</summary>
    [Test]
    public async Task NoWayToQuestMapAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 4000000;
        this.Money = 3000000;
        this.Player.Attributes!.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.Level);
        this.Player.SelectedCharacter!.QuestStates.Add(new Model.CharacterQuestState { Id = Guid.NewGuid(), ActiveQuest = new Model.QuestDefinition { Id = Guid.NewGuid(), Number = 5 } });
        var gate = this.AddQuestMap(41);
        this.Restrictions.Refused.Add(RestrictedAction.Warp);
        await new EnterBarracksOfBalgassAction().TryEnterQuestMapAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: realm" }));
        this.Restrictions.Refused.Clear();
        (gate.X1, gate.X2) = (50, 50);
        await new EnterBarracksOfBalgassAction().TryEnterQuestMapAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "money 0", "money 3000000" }));
        (gate.X1, gate.X2) = (60, 60);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        this.Views.TakeLog();
        await new EnterBarracksOfBalgassAction().TryEnterQuestMapAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.FirstMap));
    }

    private static Model.QuestReward Reward(Model.QuestDefinition quest, QuestRewardType type, int value)
    {
        var result = new Model.QuestReward { Id = Guid.NewGuid(), RewardType = type, Value = value };
        quest.Rewards.Add(result);
        return result;
    }

    private ExitGate AddQuestMap(short number)
    {
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = number, TerrainData = this.World.FirstMap.Definition.TerrainData }, logger: this.World.Logger);
        this.World.AddMap(map);
        this.World.Configuration.Maps.Add(map.Definition);
        var other = PlayerWorld.Gate(map, 70, 60, 70, 60);
        var gate = PlayerWorld.Gate(map, 60, 60, 60, 60);
        gate.IsSpawnGate = true;
        map.Definition.ExitGates.Add(other);
        map.Definition.ExitGates.Add(gate);
        return gate;
    }

    private Model.CharacterClass NextClass(int number)
    {
        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = (byte)number };
        this.World.Class.NextGenerationClass = result;
        return result;
    }

    private Model.QuestDefinition Quest(short group, short number, short startingNumber = 100)
    {
        var result = new Model.QuestDefinition { Id = Guid.NewGuid(), Group = group, Number = number, StartingNumber = startingNumber, MaximumCharacterLevel = 400 };
        this.Npcs.Quests.Add(result);
        return result;
    }

    private async Task TalkAsync()
    {
        await new TalkNpcAction().TalkToNpcAsync(this.Player, this._npc).ConfigureAwait(false);
        this.Views.TakeLog();
    }

    private async Task KillMonsterAsync(MonsterDefinition definition, ICombatant killer)
    {
        using var monster = new Monster(new Model.MonsterSpawnArea(), definition, this.World.FirstMap, this.World.Realm, clock: this.World.Clock);
        await this.World.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!.AttackableGotKilledAsync(monster, killer).ConfigureAwait(false);
    }

    private async Task<string[]> SelectAsync(short group, short number)
    {
        await new QuestSelectAction().SelectQuestAsync(this.Player, group, number).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    private async Task<string[]> StartAsync(short group, short number)
    {
        await new QuestStartAction().StartQuestAsync(this.Player, group, number).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    private async Task<string[]> CompleteAsync(short group, short number)
    {
        await new QuestCompletionAction().CompleteQuestAsync(this.Player, group, number).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    /// <summary>Rules which log what they are asked.</summary>
    private sealed class Rules : IQuestRules
    {
        public List<string> Log { get; } = [];

        public bool IsGiving { get; set; }

        public void MarkReward(Player player, Item item) => this.Log.Add($"reward {item.ItemSlot}");

        public ValueTask<bool> TryGiveEffectsAsync(Player player, NonPlayerCharacter npc)
        {
            this.Log.Add($"effects {npc.Definition.Number}");
            return new(this.IsGiving);
        }
    }
}
