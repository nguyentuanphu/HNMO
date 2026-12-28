// <copyright file="ConnectionPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Globalization;
using System.Reflection;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Tests for the plug-ins about connections, the regular save, and messages to all.</summary>
[TestFixture]
internal sealed class ConnectionPlugInTests : GameContextTestBase
{
    /// <summary>Only who doesn't log in for the whole time has to go.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginTimeoutAsync()
    {
        var plugIn = new LoginTimeoutPlugIn();
        Assert.That(((LoginTimeoutPlugInConfiguration)plugIn.CreateDefaultConfig()).Timeout, Is.EqualTo(TimeSpan.FromMinutes(5)));
        var waiting = await this.ConnectAsync("1.2.3.4").ConfigureAwait(false);
        var playing = await this.EnterAsync().ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(299_999);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((IsGone(waiting), IsGone(playing)), Is.EqualTo((false, false)));
        this.World.Clock.Advance(1);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((IsGone(waiting), IsGone(playing)), Is.EqualTo((true, false)));
    }

    /// <summary>Whoever is logged in and doesn't report any more has to go, but no bot, and nobody if it's switched off.</summary>
    /// <param name="seconds">The time of the settings.</param>
    /// <param name="isBot">Whether it's a bot.</param>
    /// <param name="isGone">Whether the player has to go.</param>
    /// <returns>The task.</returns>
    [TestCase(120, false, true)]
    [TestCase(120, true, false)]
    [TestCase(0, false, false)]
    [TestCase(-5, false, false)]
    public async Task LostConnectionAsync(int seconds, bool isBot, bool isGone)
    {
        var plugIn = new LostConnectionDetectionPlugIn();
        Assert.That(((LostConnectionDetectionConfiguration)plugIn.CreateDefaultConfig()).Timeout, Is.EqualTo(TimeSpan.FromMinutes(2)));
        plugIn.Configuration = new() { Timeout = TimeSpan.FromSeconds(seconds) };
        var waiting = await this.ConnectAsync("1.2.3.4").ConfigureAwait(false);
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.Account!.IsBot = isBot;
        this.World.Clock.Advance(100_000);
        player.ReportAlive();
        this.World.Clock.Advance(120_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(IsGone(player), Is.False);
        this.World.Clock.Advance(1);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((IsGone(player), IsGone(waiting)), Is.EqualTo((isGone, false)));
        Assert.That(waiting.LastSignOfLife, Is.EqualTo(this.World.Clock.UtcNow), "Its time begins with the login.");
    }

    /// <summary>One more connection than allowed from the same address has to go; those of the own computer don't count.</summary>
    /// <param name="address">The address.</param>
    /// <param name="isAllowed">Whether the third one may stay.</param>
    /// <returns>The task.</returns>
    [TestCase("1.2.3.4", false)]
    [TestCase("1.2.3.5", true)]
    [TestCase("127.0.0.1", true)]
    [TestCase("::1", true)]
    [TestCase(null, true)]
    public async Task MaximumConnectionsAsync(string? address, bool isAllowed)
    {
        var plugIn = new MaximumConnectionsPerIpPlugIn();
        Assert.That(((MaximumConnectionsPerIpPlugInConfiguration)plugIn.CreateDefaultConfig()).MaximumConnectionsPerIp, Is.EqualTo(3));
        plugIn.Configuration = new() { MaximumConnectionsPerIp = 2 };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);
        var others = new[] { await this.ConnectAsync("1.2.3.4").ConfigureAwait(false), await this.ConnectAsync("1.2.3.4").ConfigureAwait(false), await this.ConnectAsync("127.0.0.1").ConfigureAwait(false), await this.ConnectAsync("127.0.0.1").ConfigureAwait(false), await this.ConnectAsync("::1").ConfigureAwait(false), await this.ConnectAsync("::1").ConfigureAwait(false) };
        var player = await this.ConnectAsync(address).ConfigureAwait(false);
        Assert.That(() => IsGone(player), Is.EqualTo(!isAllowed).After(1000, isAllowed ? 1000 : 5));
        Assert.That(others.Select(x => IsGone(x)), Has.All.False);

        // Only the beginning of a connection counts.
        plugIn.Configuration = new() { MaximumConnectionsPerIp = 1 };
        await plugIn.PlayerStateChangedAsync(others[0], PlayerState.Authenticated, PlayerState.LoginScreen).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(others[0], PlayerState.Initial, PlayerState.Finished).ConfigureAwait(false);
        Assert.That(IsGone(others[0]), Is.False);
    }

    /// <summary>Each player in the world is saved once per interval.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveAsync()
    {
        var plugIn = new PeriodicSaveProgressPlugIn();
        Assert.That(((PeriodicSaveProgressPlugInConfiguration)plugIn.CreateDefaultConfig()).Interval, Is.EqualTo(TimeSpan.FromMinutes(1)));
        var provider = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var saves = 0;
        var proxy = (FailingProvider)(object)provider;
        (proxy.Root, proxy.Inner, proxy.Saving) = (proxy, this.World.PersistenceContextProvider, () => saves++);
        this.World.PersistenceContextProvider = provider;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        var restrictions = new TestRestrictions();
        this.Game = new(this.World.Configuration, provider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { Restrictions = restrictions };
        var player = await this.EnterAsync().ConfigureAwait(false);
        saves = 0;
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(59_999);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(saves, Is.Zero);
        this.World.Clock.Advance(1);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(saves, Is.EqualTo(1));
        this.World.Clock.Advance(60_000);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((saves, restrictions.Settled.Single()), Is.EqualTo((1, player)), "Nothing is saved or settled in a dialog.");
    }

    /// <summary>The messages come in turn, never faster than each 10 seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnnouncementsAsync()
    {
        var plugIn = new ServerAnnouncementsPlugIn();
        var defaults = (ServerAnnouncementsConfiguration)plugIn.CreateDefaultConfig();
        Assert.That((defaults.Interval, defaults.Messages.Single().Type), Is.EqualTo((TimeSpan.FromMinutes(15), MessageType.GoldenCenter)));
        Assert.That(defaults.Messages.Single().Text.Value, Does.StartWith("Our team will never ask you for your password."));
        plugIn.Configuration = new() { Interval = TimeSpan.FromSeconds(1), Messages = [new() { Text = "One" }, new() { Text = " " }, new() { Text = "Two", Type = MessageType.BlueNormal }] };
        var player = await this.EnterAsync().ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await AdvanceAsync(9_999).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "GoldenCenter: One" }), "The first one comes at once.");
        await AdvanceAsync(1).ConfigureAwait(false);
        await AdvanceAsync(10_000).ConfigureAwait(false);
        plugIn.ForceStart();
        await AdvanceAsync(1).ConfigureAwait(false);
        await AdvanceAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: Two", "GoldenCenter: One", "BlueNormal: Two" }));
        plugIn.Configuration.Messages = [new() { Text = "Three||vi=Ba" }];
        this.World.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, ChangeLanguageChatCommandPlugIn>();
        await new ChatMessageAction().ChatMessageAsync(player, player.Name, "/language vi", false).ConfigureAwait(false);
        views.TakeLog();
        await AdvanceAsync(10_000).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "GoldenCenter: Ba" }));
        plugIn.Configuration.Messages.Clear();
        await AdvanceAsync(10_000).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);

        async Task AdvanceAsync(int milliseconds)
        {
            this.World.Clock.Advance(milliseconds);
            await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            await Task.Delay(30).ConfigureAwait(false);
        }
    }

    /// <summary>All hear of somebody who comes into the world, but not after a revival, and not of a bot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnteredWorldAsync()
    {
        var plugIn = new ShowMessageToAllWhenPlayerEnteredWorldPlugIn();
        var (first, second) = (await this.EnterAsync().ConfigureAwait(false), await this.EnterAsync("Second").ConfigureAwait(false));
        await plugIn.PlayerStateChangedAsync(second, PlayerState.Dead, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(second, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        second.Account!.IsBot = true;
        await plugIn.PlayerStateChangedAsync(second, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        foreach (var player in new[] { first, second })
        {
            Assert.That(((PlayerViews)player.ViewPlugIns).TakeLog(), Has.One.EqualTo($"BlueNormal: {string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerEnteredGameMessage, "Second")}"));
        }
    }

    private static bool IsGone(Player player) => player.PlayerState.CurrentState.IsDisconnectedOrFinished();

    private async Task<Player> ConnectAsync(string? address)
    {
        var player = new AddressPlayer(this.Game, address);
        Assert.That(this.Game.TryAddPlayer(player), Is.True);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private sealed class AddressPlayer(IGameContext gameContext, string? address) : Player(gameContext, new PlayerViews()), IHasIpAddress
    {
        public string? IpAddress => address;
    }
}
