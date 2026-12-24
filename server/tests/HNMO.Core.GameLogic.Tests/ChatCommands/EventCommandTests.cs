// <copyright file="EventCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests for the commands which start events, and which end the waiting.</summary>
[TestFixture]
internal sealed class EventCommandTests : MiniGameRunTestBase
{
    private readonly ChatMessageAction _action = new();

    /// <summary>An event starts, and with the command again it starts anew.</summary>
    /// <param name="command">The command.</param>
    /// <param name="type">The event.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The task.</returns>
    [TestCase("/startbc", MiniGameType.BloodCastle, "Blood Castle")]
    [TestCase("/startcc", MiniGameType.ChaosCastle, "Chaos Castle")]
    [TestCase("/startds", MiniGameType.DevilSquare, "Devil Square")]
    [TestCase("/startit", MiniGameType.IllusionTemple, "Illusion Temple")]
    [TestCase("/startkanturu", MiniGameType.Kanturu, "Kanturu")]
    [TestCase("/startevent bc", MiniGameType.BloodCastle, "Blood Castle")]
    [TestCase("/startevent CC", MiniGameType.ChaosCastle, "Chaos Castle")]
    [TestCase("/startevent ds", MiniGameType.DevilSquare, "Devil Square")]
    [TestCase("/startevent it", MiniGameType.IllusionTemple, "Illusion Temple")]
    [TestCase("/startevent kanturu", MiniGameType.Kanturu, "Kanturu")]
    public async Task StartAsync(string command, MiniGameType type, string name)
    {
        this.AddCommands();
        var player = await this.EnterGameMasterAsync().ConfigureAwait(false);
        Assert.That(await this.WriteAsync(player, command).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {name} can't be started now."));

        var plugIn = this.AddEvents().Single(x => x.Key == type);
        this.World.Configuration.MiniGameDefinitions.Add(this.Define(type, x => (x.MapCreationPolicy, x.EnterDuration) = (MiniGameMapCreationPolicy.OnePerPlayer, TimeSpan.FromMinutes(3))));
        Assert.That(await this.WriteAsync(player, command).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {name} can't be started now."), "None is for everybody.");
        this.World.Configuration.MiniGameDefinitions.Add(this.Define(type, x => (x.MapCreationPolicy, x.EnterDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(3))));
        this.World.Clock.Advance(7 * Minute);
        await this.TickAsync(plugIn).ConfigureAwait(false);
        Assert.That(plugIn.IsEventActive(this.Game), Is.False);

        Assert.That(await this.WriteAsync(player, command).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {name} is being started."));
        await this.TickAsync(plugIn).ConfigureAwait(false);
        var first = this.Game.MiniGames.GetRunningMiniGames(type).Single();
        ((PlayerViews)player.ViewPlugIns).TakeLog();

        Assert.That(await this.WriteAsync(player, command).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {name} has been stopped and starts again."));
        Assert.That(first.State, Is.EqualTo(MiniGameState.Disposed));
        await this.TickAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.Game.MiniGames.GetRunningMiniGames(type).Single(), Is.Not.SameAs(first));
    }

    /// <summary>There is no event with another name, and nothing starts on a server which is left out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedStartAsync()
    {
        this.AddCommands();
        var game = new ServerGame(this.World, 3, RealmKind.SeasonSix);
        await using var _ = game.ConfigureAwait(false);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = game;
        var plugIn = new DevilSquareStartPlugIn { Configuration = DevilSquareStartConfiguration.Default };
        plugIn.Configuration.AllowedServerIds.Add(4);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(plugIn);
        this.World.Configuration.MiniGameDefinitions.Add(this.Define(MiniGameType.DevilSquare, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared));
        var player = await this.EnterGameMasterAsync().ConfigureAwait(false);
        Assert.That(await this.WriteAsync(player, "/startds").ConfigureAwait(false), Is.EqualTo("BlueNormal: Devil Square can't be started now."));
        Assert.That(await this.WriteAsync(player, "/startevent xy").ConfigureAwait(false), Is.EqualTo("BlueNormal: The value of event has the wrong form. It needs: bc|cc|ds|it|kanturu"));
    }

    /// <summary>The waiting ends for everybody in the game, and only as long as there is some.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkipWaitAsync()
    {
        this.AddCommands();
        var definition = this.Define(MiniGameType.BloodCastle, x => (x.EnterDuration, x.MapCreationPolicy) = (TimeSpan.FromMinutes(5), MiniGameMapCreationPolicy.Shared));
        var (player, _, game) = await this.JoinAsync(definition, "Admin").ConfigureAwait(false);
        var (_, views, _) = await this.JoinAsync(definition, "Bob").ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        ((PlayerViews)player.ViewPlugIns).TakeLog();
        Assert.That(await this.WriteAsync(player, "/skipwait").ConfigureAwait(false), Is.EqualTo("BlueNormal: You have asked to skip the wait."));
        Assert.That(views.TakeLog(), Does.Contain("BlueNormal: Admin has skipped the wait."));
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(player, "/skipwait").ConfigureAwait(false), Is.EqualTo("BlueNormal: You have asked to skip the wait."));
        await this.UntilWaitingAsync(20 * Minute).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        views.TakeLog();
        Assert.That(await this.WriteAsync(player, "/skipwait").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is nothing to wait for now."));
        Assert.That(views.TakeLog(), Has.None.Contains("skipped"));

        var other = await this.EnterGameMasterAsync().ConfigureAwait(false);
        Assert.That(await this.WriteAsync(other, "/skipwait").ConfigureAwait(false), Is.EqualTo("BlueNormal: You are not in an event."));
    }

    private async Task<Player> EnterGameMasterAsync()
    {
        var player = await this.EnterAsync("Master").ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        ((PlayerViews)player.ViewPlugIns).TakeLog();
        return player;
    }

    private void AddCommands()
    {
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartBloodCastleEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartChaosCastleEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartDevilSquareEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartIllusionTempleEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartKanturuEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, StartEventChatCommandPlugIn>();
        plugIns.RegisterPlugIn<IChatCommandPlugIn, SkipMiniGameWaitChatCommandPlugIn>();
    }

    private IReadOnlyList<IPeriodicMiniGameStartPlugIn> AddEvents()
    {
        IReadOnlyList<IPeriodicMiniGameStartPlugIn> result =
        [
            new BloodCastleStartPlugIn(), new ChaosCastleStartPlugIn(), new DevilSquareStartPlugIn(), new IllusionTempleStartPlugIn(), new KanturuStartPlugIn(),
        ];
        foreach (var plugIn in result)
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint(plugIn);
        }

        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
        return result;
    }

    private async Task<string> WriteAsync(Player player, string message)
    {
        await this._action.ChatMessageAsync(player, player.Name, message, false).ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        var lines = new List<string>();
        await this.UntilAsync(() =>
        {
            lines.AddRange(views.TakeLog().Where(x => x.StartsWith("BlueNormal: ", StringComparison.Ordinal)));
            return lines.Count > 0;
        }).ConfigureAwait(false);
        return string.Join('|', lines);
    }

    private async Task TickAsync(IPeriodicMiniGameStartPlugIn plugIn)
    {
        for (var i = 0; i < 3; i++)
        {
            await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }
    }
}
