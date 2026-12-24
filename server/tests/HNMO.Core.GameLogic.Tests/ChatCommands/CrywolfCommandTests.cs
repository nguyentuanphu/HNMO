// <copyright file="CrywolfCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Crywolf;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests for the command which lets the event of Crywolf go on.</summary>
[TestFixture]
internal sealed class CrywolfCommandTests : CrywolfTestBase
{
    /// <summary>Each command brings the event to its next state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ProceedAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, CrywolfChatCommandPlugIn>();
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        Assert.That(await WriteAsync(player).ConfigureAwait(false), Is.EqualTo("BlueNormal: Crywolf can't be started now."));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(this.PlugIn);
        Assert.That(await WriteAsync(player).ConfigureAwait(false), Is.EqualTo("BlueNormal: Crywolf can't be started now."), "Nobody has looked after it yet.");
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var state = this.Event.State;
        Assert.That(await WriteAsync(player).ConfigureAwait(false), Is.EqualTo($"BlueNormal: The event of Crywolf goes on. Its state was {state}."));
        Assert.That(this.Event.State, Is.EqualTo(state));
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Notify1));
        Assert.That(await WriteAsync(player).ConfigureAwait(false), Is.EqualTo("BlueNormal: The event of Crywolf goes on. Its state was Notify1."));
    }

    /// <summary>The event runs on one server, and in no old realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix, "The battle for Crywolf takes place on another server.")]
    [TestCase(RealmKind.Classic, "Crywolf can't be started now.")]
    public async Task ElsewhereAsync(RealmKind realm, string expected)
    {
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, CrywolfChatCommandPlugIn>();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(this.PlugIn);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new ServerGame(this.World, (byte)(this.Settings.GameServerId + 1), realm);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        Assert.That(await WriteAsync(player).ConfigureAwait(false), Is.EqualTo("BlueNormal: " + expected));
    }

    private static async Task<string> WriteAsync(Player player)
    {
        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        await new ChatMessageAction().ChatMessageAsync(player, player.Name, "/crywolf", false).ConfigureAwait(false);
        return string.Join('|', views.TakeLog());
    }
}
