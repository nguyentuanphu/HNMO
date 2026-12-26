// <copyright file="SpawnCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Pathfinding;

/// <summary>Tests for the command which lets monsters appear, in a real game.</summary>
[TestFixture]
internal sealed class SpawnCommandTests : GameContextTestBase
{
    /// <summary>Some monsters appear around the game master, and don't come back after their death.</summary>
    /// <param name="values">What stands behind the command.</param>
    /// <param name="count">How many appear.</param>
    /// <returns>The task.</returns>
    [TestCase("7", 1)]
    [TestCase("7 3", 3)]
    [TestCase("7 50", 50)]
    [TestCase("7 51", 0)]
    [TestCase("7 0", 0)]
    [TestCase("8", 0)]
    public async Task SpawnAsync(string values, int count)
    {
        var definition = Npc(7, (Stats.Level, 1));
        (definition.ObjectKind, definition.Designation) = (NpcObjectKind.Monster, "Spider");
        this.World.Configuration.Monsters.Add(definition);
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, SpawnMonsterChatCommandPlugIn>();
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        ((PlayerViews)player.ViewPlugIns).TakeLog();
        await new ChatMessageAction().ChatMessageAsync(player, player.Name, "/spawn " + values, false).ConfigureAwait(false);
        var monsters = player.CurrentMap!.GetObjects().OfType<Monster>().ToList();
        Assert.That(monsters.Select(x => (x.Definition.Number, x.Position)).ToList(), Has.Count.EqualTo(count).And.All.Matches<(short Number, Point Position)>(x => x.Number == 7 && Math.Abs(x.Position.X - player.Position.X) <= 3 && Math.Abs(x.Position.Y - player.Position.Y) <= 3));
        var log = ((PlayerViews)player.ViewPlugIns).TakeLog();
        Assert.That(log.Where(x => x.Contains("has been created", StringComparison.Ordinal)), Is.EquivalentTo(monsters.Select(x => $"BlueNormal: A monster of the kind 7 has been created. Its number is {x.Id}.")));
        Assert.That(log.Last(), count > 0 ? Does.EndWith(".") : Does.StartWith("BlueNormal: T"));
        if (count == 3)
        {
            await monsters[0].TakeHitAsync(new(new(1000, 0, 0)), player).ConfigureAwait(false);
            await this.PassAsync(3 * 3600 * 1000).ConfigureAwait(false);
            Assert.That(monsters.Count(x => x.IsAlive), Is.EqualTo(2));
        }
    }

    /// <summary>A created monster acts by itself unless that isn't wanted. Its death gives experience like that of any other.</summary>
    /// <param name="values">What stands behind the command.</param>
    /// <param name="acts">Whether it acts by itself.</param>
    /// <returns>The task.</returns>
    [TestCase("7", true)]
    [TestCase("7 true", true)]
    [TestCase("7 false", false)]
    public async Task CreateAsync(string values, bool acts)
    {
        var definition = Npc(7, (Stats.Level, 50), (Stats.MaximumHealth, 1000));
        (definition.ObjectKind, definition.Designation, definition.MoveRange, definition.ViewRange, definition.AttackRange) = (NpcObjectKind.Monster, "Spider", 3, 5, 1);
        (definition.MoveDelay, definition.AttackDelay) = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        this.World.Configuration.Monsters.Add(definition);
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, CreateMonsterChatCommand>();
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await new ChatMessageAction().ChatMessageAsync(player, player.Name, "/createmonster " + values, false).ConfigureAwait(false);
        var monster = player.CurrentMap!.GetObjects().OfType<Monster>().Single();
        this.World.Configuration.ExperienceRate = 1;
        player.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.ExperienceRate);
        var start = monster.Position;
        var hasActed = false;
        for (var i = 0; i < 60 && !hasActed; i++)
        {
            await this.PassAsync(1000).ConfigureAwait(false);

            // It can appear right beside the player. Then it hits, and doesn't go anywhere.
            hasActed = monster.Position != start || ((PlayerViews)player.ViewPlugIns).TakeLog().Any(x => x.StartsWith("me hit", StringComparison.Ordinal));
        }

        Assert.That(hasActed, Is.EqualTo(acts));
        var experience = player.SelectedCharacter.Experience;
        await monster.TakeHitAsync(new(new(100_000, 0, 0)), player).ConfigureAwait(false);
        await this.PassAsync(5000).ConfigureAwait(false);
        Assert.That(monster.IsAlive, Is.False);
        Assert.That(player.SelectedCharacter.Experience, Is.GreaterThan(experience));
    }

    /// <summary>A created monster without intelligence stays idle across one-minute intervals and ignores non-lethal hits.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreatedIdleMonsterIgnoresHitsAsync()
    {
        var definition = Npc(7, (Stats.Level, 50), (Stats.MaximumHealth, 1000));
        (definition.ObjectKind, definition.Designation, definition.MoveRange, definition.ViewRange, definition.AttackRange) = (NpcObjectKind.Monster, "Spider", 3, 5, 1);
        (definition.MoveDelay, definition.AttackDelay) = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        this.World.Configuration.Monsters.Add(definition);
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, CreateMonsterChatCommand>();
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await new ChatMessageAction().ChatMessageAsync(player, player.Name, "/createmonster 7 false", false).ConfigureAwait(false);
        var monster = player.CurrentMap!.GetObjects().OfType<Monster>().Single();
        var start = monster.Position;
        var health = player.Attributes![Stats.CurrentHealth];
        ((PlayerViews)player.ViewPlugIns).TakeLog();

        await monster.TakeHitAsync(new(new(1, 0, 0)), player).ConfigureAwait(false);
        for (var i = 0; i < 65; i++)
        {
            await this.PassAsync(1000).ConfigureAwait(false);
        }

        Assert.That(monster.IsAlive, Is.True);
        Assert.That(monster.Position, Is.EqualTo(start));
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(health));
        Assert.That(((PlayerViews)player.ViewPlugIns).TakeLog().Any(x => x.StartsWith("me hit", StringComparison.Ordinal)), Is.False);
    }
}
