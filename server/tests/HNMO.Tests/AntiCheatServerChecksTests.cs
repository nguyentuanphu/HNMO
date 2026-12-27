// <copyright file="AntiCheatServerChecksTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;
using Moq;
using Nito.AsyncEx;

/// <summary>Tests for the server checks which had none: the agility cap, safe zone attacks, the violation log and the client's device id (i224).</summary>
[TestFixture]
public class AntiCheatServerChecksTests
{
    private const string DeviceId = "0f8fad5b-d9cb-469f-a165-70867728950e";

    private string _statePath = string.Empty;

    /// <summary>Sets up the state file's path.</summary>
    [SetUp]
    public void SetUp() => this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-i224-checks-{Guid.NewGuid():N}.json");

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void TearDown() => File.Delete(this._statePath);

    /// <summary>An attack with more agility than the host allows is dropped and logged; one with ordinary agility isn't, and nobody is disconnected.</summary>
    /// <param name="agility">The agility.</param>
    /// <param name="isDropped">Whether the attack is dropped.</param>
    /// <returns>The task.</returns>
    [TestCase(29_000, false)]
    [TestCase(31_000, true)]
    public async Task AgilityOverTheCapDropsTheAttackAsync(int agility, bool isDropped)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(agility, AggregateType.AddRaw), Stats.TotalAgility);
        var plugIn = new AntiCheatPlugIn
        {
            Configuration = new AntiCheatConfiguration { Enabled = true, FileName = this._statePath, EnableHitHackAgilityCheck = true, HitHackMaxAgility = 30_000 },
        };

        var args = new SpeedHackCheckEventArgs();
        await plugIn.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);

        Assert.That(args.Severity, Is.EqualTo(isDropped ? SpeedHackViolationSeverity.Soft : SpeedHackViolationSeverity.None));
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent().Select(e => e.ViolationType), Is.EqualTo(isDropped ? new[] { "AgilityCap" } : []));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>An attack from inside the safe zone is refused and logged; with the setting off it's only refused.</summary>
    /// <param name="isLogged">Whether the host logs these attacks.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnAttackFromTheSafeZoneIsLoggedAsync(bool isLogged)
    {
        var context = GameContextTestHelper.CreateGameContext();
        ((GameContext)context).StopPeriodicTasks();
        UsePlugIn(context, new AntiCheatConfiguration { Enabled = true, FileName = this._statePath, LogSafeZoneAttempts = isLogged });
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var safeZone = player.CurrentMap!.Terrain.SafezoneMap;
        safeZone[player.Position.X, player.Position.Y] = true;
        Assert.That(player.IsAtSafezone(), Is.True);

        Assert.That(await AttackActionValidator.CanAttackAsync(player, new Skill()).ConfigureAwait(false), Is.False);

        var entries = AntiCheatAuditStore.Open(this._statePath).ListRecent();
        Assert.That(entries.Select(e => (e.ViolationType, e.ActionTaken)), Is.EqualTo(isLogged ? new[] { ("SafeZoneAttack", "Blocked") } : []));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await ((GameContext)context).DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Violations of a client which breaks a rule with every packet are saved together, not one file write each: the log
    /// shows them at once, keeps its limit, and the file has them a moment later.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ManyViolationsAreSavedTogetherAsync()
    {
        var store = AntiCheatAuditStore.Open(this._statePath);
        for (var i = 0; i < 500; i++)
        {
            store.Append(new AntiCheatViolationEntry { OccurredAtUtc = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc).AddSeconds(i), Details = i.ToString() }, 100);
        }

        Assert.That(File.Exists(this._statePath), Is.False, "the game doesn't wait for the file");
        await WaitUntilAsync(() => File.Exists(this._statePath)).ConfigureAwait(false);

        var entries = store.ListRecent();
        Assert.That(entries, Has.Count.EqualTo(100));
        Assert.That(entries[0].Details, Is.EqualTo("499"));
        Assert.That(entries[0].OccurredAtSydney, Is.Not.Empty);

        store.Append(new AntiCheatViolationEntry { Details = "one more" }, 100);
        store.Clear();
        Assert.That(store.ListRecent(), Is.Empty, "a cleared log stays empty");
    }

    /// <summary>
    /// The web game says which browser it is before the login. The first valid id counts, for the rest of the connection;
    /// anything else leaves the computer unknown.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheDeviceIdIsTakenOnceBeforeTheLoginAsync()
    {
        using var context = CreateServerContext();
        var handler = new HnmoClientDeviceHandlerPlugIn();
        var player = new RemotePlayer(context, new TestConnection(), new ClientVersion(106, 3, ClientLanguage.English));
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        foreach (var bad in new[] { string.Empty, "not a device id", Guid.Empty.ToString("D"), DeviceId[..^1] })
        {
            await handler.HandlePacketAsync(player, CreateDevicePacket(bad)).ConfigureAwait(false);
            Assert.That(player.ClientMachineId, Is.Null, $"'{bad}'");
        }

        await handler.HandlePacketAsync(player, CreateDevicePacket(DeviceId)[..20]).ConfigureAwait(false);
        Assert.That(player.ClientMachineId, Is.Null, "a cut packet");

        await handler.HandlePacketAsync(player, CreateDevicePacket(DeviceId.ToUpperInvariant())).ConfigureAwait(false);
        Assert.That(player.ClientMachineId, Is.EqualTo(DeviceId));
        await handler.HandlePacketAsync(player, CreateDevicePacket(Guid.NewGuid().ToString("D"))).ConfigureAwait(false);
        Assert.That(player.ClientMachineId, Is.EqualTo(DeviceId), "the first one stays");

        var loggedIn = new RemotePlayer(context, new TestConnection(), new ClientVersion(106, 3, ClientLanguage.English));
        await loggedIn.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await loggedIn.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await handler.HandlePacketAsync(loggedIn, CreateDevicePacket(DeviceId)).ConfigureAwait(false);
        Assert.That(loggedIn.ClientMachineId, Is.Null, "too late after the login");
    }

    /// <summary>Every packet of a logged-in player is counted for the flood check, and none before the login; the player stays connected.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PacketsOfTheConnectionReachTheFloodCheckAsync()
    {
        using var context = CreateServerContext();
        UsePlugIn(
            context,
            new AntiCheatConfiguration { Enabled = true, FileName = this._statePath, PacketFloodWindowSeconds = 1, PacketFloodMaxPacketsPerWindow = 10, PacketFloodSustainedWindows = 1 });
        var connection = new TestConnection();
        var player = new RemotePlayer(context, connection, new ClientVersion(106, 3, ClientLanguage.English)) { Account = new Persistence.BasicModel.Account { LoginName = "flood" } };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        // An unknown message: only the counting matters.
        async Task SendForAWindowAsync()
        {
            for (var i = 0; i < 40; i++)
            {
                await connection.ReceiveAsync([0xC1, 0x04, 0xFE, 0xFE]).ConfigureAwait(false);
            }

            await Task.Delay(1100).ConfigureAwait(false);
            await connection.ReceiveAsync([0xC1, 0x04, 0xFE, 0xFE]).ConfigureAwait(false);
        }

        await SendForAWindowAsync().ConfigureAwait(false);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty, "not logged in");

        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await SendForAWindowAsync().ConfigureAwait(false);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags().Select(f => (f.Account, f.Signal)), Is.EqualTo(new[] { ("flood", AntiCheatSignal.PacketFlood) }));
        Assert.That(connection.IsDisconnected, Is.False);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
    }

    /// <summary>A banned device can't log in, whatever the account; another device can try.</summary>
    /// <param name="isBannedDevice">Whether the player's device is the banned one.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABannedDeviceCantLogInAsync(bool isBannedDevice)
    {
        var bans = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());
        bans.Issue(BanTargetKind.DeviceBan, DeviceId, "Repeated abuse", "Vi phạm nhiều lần", "host", DateTime.UtcNow, null);
        using var context = CreateServerContext();
        var player = new DevicePlayer(context, isBannedDevice ? DeviceId : Guid.NewGuid().ToString("D"));
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        await new LoginAction(bans).LoginAsync(player, "someone", "password").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoBanNoticeViewPlugIn>()!)
            .Verify(v => v.SendBanNoticeAsync(It.IsAny<string>()), isBannedDevice ? Times.Once : Times.Never);
    }

    /// <summary>The login by ticket (web game, launcher) refuses a banned device too, without using up the ticket.</summary>
    /// <param name="isBannedDevice">Whether the player's device is the banned one.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABannedDeviceCantLogInByTicketAsync(bool isBannedDevice)
    {
        var bans = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());
        bans.Issue(BanTargetKind.DeviceBan, DeviceId, "Repeated abuse", "Vi phạm nhiều lần", "host", DateTime.UtcNow, null);
        using var context = CreateServerContext();
        var player = new DevicePlayer(context, isBannedDevice ? DeviceId : Guid.NewGuid().ToString("D"));
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        var redeemed = 0;

        await new LoginAction(bans).LoginWithTicketAsync(
            player,
            "someone",
            "ticket",
            () =>
            {
                redeemed++;
                return ValueTask.FromResult(false);
            }).ConfigureAwait(false);

        Assert.That(redeemed, Is.EqualTo(isBannedDevice ? 0 : 1));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoBanNoticeViewPlugIn>()!)
            .Verify(v => v.SendBanNoticeAsync(It.IsAny<string>()), isBannedDevice ? Times.Once : Times.Never);
    }

    private static byte[] CreateDevicePacket(string deviceId)
    {
        var data = new byte[HnmoClientDevice.Length];
        _ = new HnmoClientDevice(data) { DeviceId = deviceId };
        return data;
    }

    private static GameServer.GameServerContext CreateServerContext()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        return LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);
    }

    private static void UsePlugIn(IGameContext context, AntiCheatConfiguration configuration)
    {
        if (context.PlugInManager.GetActivePlugInsOf<IAttackSpeedCheckPlugIn>().OfType<AntiCheatPlugIn>().FirstOrDefault() is { } active)
        {
            active.Configuration = configuration;
        }
        else
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackSpeedCheckPlugIn>(new AntiCheatPlugIn { Configuration = configuration });
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    private sealed class DevicePlayer(IGameContext gameContext, string machineId) : Player(gameContext), IHasClientMachineId
    {
        public string? ClientMachineId => machineId;

        protected override HNMO.PlugIns.ICustomPlugInContainer<GameLogic.Views.IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class TestConnection : IConnection
    {
        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

        public event AsyncEventHandler? Disconnected
        {
            add { /* not raised */ }
            remove { /* not raised */ }
        }

        public Guid Id { get; } = Guid.NewGuid();

        public bool Connected => !this.IsDisconnected;

        public bool IsDisconnected { get; private set; }

        public EndPoint? EndPoint => null;

        public EndPoint? LocalEndPoint => null;

        public PipeWriter Output { get; } = PipeWriter.Create(Stream.Null);

        public AsyncLock OutputLock { get; } = new();

        public ValueTask ReceiveAsync(byte[] packet) => this.PacketReceived?.Invoke(new ReadOnlySequence<byte>(packet)) ?? ValueTask.CompletedTask;

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
            // nothing to capture
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
            // nothing to capture
        }

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public ValueTask DisconnectAsync()
        {
            this.IsDisconnected = true;
            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
            // nothing to free
        }
    }
}
