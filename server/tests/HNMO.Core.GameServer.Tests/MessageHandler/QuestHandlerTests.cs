// <copyright file="QuestHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about quests.</summary>
[TestFixture]
internal class QuestHandlerTests : HandlerTestBase
{
    /// <summary>The client selects, accepts, refuses, completes and cancels a quest.</summary>
    [Test]
    public async Task QuestAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var quest = new Model.QuestDefinition { Id = Guid.NewGuid(), Group = 0x0102, Number = 0x0304, StartingNumber = 0x0506, RefuseNumber = 0x0708, MaximumCharacterLevel = 400, RequiresClientAction = true };
        await this.TalkAsync(quest).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C1 F6 30").ConfigureAwait(false)).Single(), Is.EqualTo(Hex("C1 0C F6 0A 03 01 01 00 06 05 02 01")));

        // The number with which it's offered comes back.
        Assert.That(await this.SendAsync("C1 F6 0A 0605 02").ConfigureAwait(false), Is.Empty);
        Assert.That(CodesOf(await this.SendAsync("C1 F6 0A 0605 0201").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 0B" }));

        // The step after a no.
        var refused = await this.SendAsync("C1 F6 0B 0605 0201 02").ConfigureAwait(false);
        Assert.That((CodesOf(refused).Single(), Convert.ToHexString(refused[0], 4, 4)), Is.EqualTo(("F6 0B", "08070201")));
        await this.SendAsync("C1 F6 0B 0605 0201 00").ConfigureAwait(false);
        await this.SendAsync("C1 F6 0B 0605 0201").ConfigureAwait(false);
        Assert.That(this.Character.QuestStates, Is.Empty);

        // Twice yes: it starts only once, but the client is told again.
        Assert.That(CodesOf(await this.SendAsync("C1 F6 0B 0605 0201 01").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 0B", "F6 0C" }));
        var state = this.Character.QuestStates.Single();
        Assert.That((state.Group, state.ActiveQuest), Is.EqualTo(((short)0x0102, quest)));
        Assert.That(CodesOf(await this.SendAsync("C1 F6 0B 0605 0201 01").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 0B", "F6 0C" }));

        // Its state.
        Assert.That((await this.SendAsync("C1 F6 1A").ConfigureAwait(false)).Single(), Is.EqualTo(Hex("C1 09 F6 1A 01 04 03 02 01")));
        Assert.That(CodesOf(await this.SendAsync("C1 F6 1B 0403 0201").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 1B" }));
        Assert.That(await this.SendAsync("C1 F6 1B 0403 02").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 F6 1B 0503 0201").ConfigureAwait(false), Is.Empty);
        this.ExpectProblem();

        // What the client has to do.
        await this.SendAsync("C1 F6 10 0403 02").ConfigureAwait(false);
        Assert.That(state.ClientActionPerformed, Is.False);
        await this.SendAsync("C1 F6 10 0403 0201").ConfigureAwait(false);
        Assert.That(() => state.ClientActionPerformed, Is.True.After(1000, 5));

        // The end.
        await this.SendAsync("C1 F6 0F 0403 02").ConfigureAwait(false);
        await this.SendAsync("C1 F6 0D 0403 02").ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.SameAs(quest));
        Assert.That(CodesOf(await this.SendAsync("C1 F6 0D 0403 0201").ConfigureAwait(false)), Does.Contain("F6 0D"));
        Assert.That((state.ActiveQuest, state.LastFinishedQuest), Is.EqualTo(((QuestDefinition?)null, quest)));
    }

    /// <summary>The client cancels a quest.</summary>
    [Test]
    public async Task CancelAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var state = this.Start(new() { Id = Guid.NewGuid(), Group = 0x0102, Number = 0x0304, StartingNumber = 0x0506 });
        Assert.That(CodesOf(await this.SendAsync("C1 F6 0F 0403 0201").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 0F" }));
        Assert.That(state.ActiveQuest, Is.Null);
    }

    /// <summary>Quests of old clients.</summary>
    [Test]
    public async Task LegacyAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C1 A0").ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "A0" }));
        var quest = new Model.QuestDefinition { Id = Guid.NewGuid(), Number = 2, StartingNumber = 2, MaximumCharacterLevel = 400, Repeatable = true };
        await this.TalkAsync(quest).ConfigureAwait(false);
        await this.SendAsync("C1 A2 02").ConfigureAwait(false);
        Assert.That(this.Character.QuestStates, Is.Empty);
        await this.SendAsync("C1 A2 02 01").ConfigureAwait(false);
        var state = this.Character.QuestStates.Single();
        Assert.That(state.ActiveQuest, Is.SameAs(quest));
        await this.SendAsync("C1 A2 02 01").ConfigureAwait(false);
        Assert.That((state.ActiveQuest, state.LastFinishedQuest), Is.EqualTo(((QuestDefinition?)null, quest)));
        foreach (var end in new[] { "02", "03" })
        {
            state.LastFinishedQuest = null;
            await this.SendAsync("C1 A2 02 01").ConfigureAwait(false);
            Assert.That(state.ActiveQuest, Is.SameAs(quest));
            await this.SendAsync($"C1 A2 02 {end}").ConfigureAwait(false);
            Assert.That((state.ActiveQuest, state.LastFinishedQuest), Is.EqualTo(((QuestDefinition?)null, end == "02" ? quest : null)));
        }

        await this.SendAsync("C1 A2 02 00").ConfigureAwait(false);
        this.ExpectProblem();
    }

    /// <summary>Quests of events.</summary>
    [Test]
    public async Task EventQuestsAsync()
    {
        this.World.Class.LevelRequirementByCreation = 0;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(CodesOf(await this.SendAsync("C1 F6 21").ConfigureAwait(false)), Is.EqualTo(new[] { "F6 03" }));
    }

    /// <summary>The NPC helps.</summary>
    [Test]
    public async Task BuffAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 3, Duration = GameLogic.Tests.Bridge.ModelBuilder.PowerUp(GameLogic.Attributes.Stats.Level, 60).Boost };
        var npc = await this.TalkAsync().ConfigureAwait(false);
        npc.Buffs.Add(new Model.Buff { Id = Guid.NewGuid(), MagicEffectDefinition = effect });
        await this.SendAsync("C1 F6 31").ConfigureAwait(false);
        Assert.That(this.Player.MagicEffectList.ActiveEffects.Select(x => x.Id), Does.Contain(3));
    }

    /// <summary>Two NPCs bring the player to the maps of the quests, for money.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="quest">The quest which the player needs.</param>
    /// <param name="map">The number of the map.</param>
    [TestCase("C1 D0 07", 5, 41)]
    [TestCase("C1 D0 08", 6, 42)]
    public async Task EnterQuestMapAsync(string packet, int quest, int map)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync().ConfigureAwait(false);
        this.Start(new() { Id = Guid.NewGuid(), Number = (short)quest });
        var target = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = (short)map, Name = "Target" };
        target.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = target, IsSpawnGate = true });
        this.World.Configuration.Maps.Add(target);

        // The level is too low, and the client is told so.
        Assert.That((await this.SendAsync(packet).ConfigureAwait(false)).Select(CodeOf), Is.EqualTo(new[] { "0D" }));
    }

    private static string[] CodesOf(IEnumerable<byte[]> packets) => [.. packets.Select(x => $"{x[2]:X2} {x[3]:X2}")];

    private Model.CharacterQuestState Start(Model.QuestDefinition quest)
    {
        var result = new Model.CharacterQuestState { Id = Guid.NewGuid(), Group = quest.Group, ActiveQuest = quest };
        this.Character.QuestStates.Add(result);
        return result;
    }

    private async Task<Model.MonsterDefinition> TalkAsync(params Model.QuestDefinition[] quests)
    {
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.NpcDialog, Number = 0x0103, Designation = "Smith" };
        foreach (var quest in quests)
        {
            definition.Quests.Add(quest);
        }

        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, this.World.FirstMap) { Position = new Point(101, 110) };
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        return definition;
    }
}
