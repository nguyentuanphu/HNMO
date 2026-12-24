// <copyright file="SpawnCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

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
        Assert.That(monsters.Select(x => (x.Definition.Number, x.Position)), Is.EqualTo(Enumerable.Repeat(((short)7, player.Position), count)));
        Assert.That(((PlayerViews)player.ViewPlugIns).TakeLog().Last(), count > 0 ? Is.EqualTo($"BlueNormal: {count} x Spider appeared at {player.Position.X}, {player.Position.Y}.") : Does.StartWith("BlueNormal: T"));
        if (count == 3)
        {
            await monsters[0].TakeHitAsync(new(new(1000, 0, 0)), player).ConfigureAwait(false);
            await this.PassAsync(3 * 3600 * 1000).ConfigureAwait(false);
            Assert.That(monsters.Count(x => x.IsAlive), Is.EqualTo(2));
        }
    }
}
