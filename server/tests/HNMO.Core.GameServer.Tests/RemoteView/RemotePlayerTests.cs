// <copyright file="RemotePlayerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Net;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;

/// <summary>Tests the player whose client is connected over the network.</summary>
[TestFixture]
internal class RemotePlayerTests
{
    private static readonly ClientVersion SeasonSix = new(6, 3, ClientLanguage.English);
    private static readonly ClientVersion Classic = new(0, 97, ClientLanguage.English);
    private static readonly ClientVersion Extended = new(106, 3, ClientLanguage.English);

    private PlayerWorld _world = null!;
    private TestConnection _connection = null!;
    private RemotePlayer _player = null!;

    private TestView? View => this._player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>() as TestView;

    /// <summary>Connects a client.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        var plugIns = this._world.PlugInManager;
        plugIns.RegisterPlugIn<IPacketHandlerPlugIn, TestPacketHandler>();
        plugIns.RegisterPlugIn<IPacketHandlerPlugIn, TestGroupHandler>();
        plugIns.RegisterPlugIn<IPacketHandlerPlugIn, PingHandlerPlugIn>();
        plugIns.RegisterPlugIn<IPacketHandlerPlugIn, PingResponseHandlerPlugIn>();
        plugIns.RegisterPlugIn<Core.PlugIns.IViewPlugIn, TestView>();
        plugIns.RegisterPlugIn<Core.PlugIns.IViewPlugIn, ItemSerializer>();
        plugIns.RegisterPlugIn<Core.PlugIns.IViewPlugIn, ItemSerializerExtended>();
        this._connection = new();
        this._player = new(this._world, this._connection, SeasonSix, this._world.Random);
    }

    /// <summary>Ends the player.</summary>
    [TearDown]
    public async Task TearDownAsync() => await this._player.DisposeAsync().ConfigureAwait(false);

    /// <summary>The address is the one of the client; IPv4 addresses never appear as IPv6.</summary>
    /// <param name="address">The address of the connection.</param>
    /// <param name="expected">The expected address.</param>
    [TestCase("192.0.2.7", "192.0.2.7")]
    [TestCase("::ffff:192.0.2.7", "192.0.2.7")]
    [TestCase("2001:db8::7", "2001:db8::7")]
    [TestCase(null, null)]
    public async Task AddressAsync(string? address, string? expected)
    {
        var player = new RemotePlayer(this._world, new TestConnection(address is null ? null : new IPEndPoint(IPAddress.Parse(address), 4000)), SeasonSix);
        await using (player.ConfigureAwait(false))
        {
            Assert.That((player.IpAddress, player.ClientMachineId), Is.EqualTo((expected, "machine")));
        }
    }

    /// <summary>The views get their player, and making them ends nothing which belongs to the whole server.</summary>
    [Test]
    public void Views()
    {
        Assert.That(this.View?.Player, Is.SameAs(this._player));
        Assert.That(this._world.IsDisposed, Is.False);
        Assert.That(this._player.GameServerContext, Is.SameAs(this._world));
    }

    /// <summary>The views and handlers follow the version of the client.</summary>
    [Test]
    public async Task VersionAsync()
    {
        var changes = 0;
        this._player.ClientVersionChanged += (_, _) => changes++;
        var view = this.View;
        Assert.That(this._player.ViewPlugIns.GetPlugIn<IItemSerializer>(), Is.TypeOf<ItemSerializer>());
        this._player.ClientVersion = SeasonSix;
        Assert.That((changes, this._player.IsPlayerStoreOpeningAfterEnterSupported), Is.EqualTo((0, false)));

        this._player.ClientVersion = Extended;
        Assert.That(this._player.ViewPlugIns.GetPlugIn<IItemSerializer>(), Is.TypeOf<ItemSerializerExtended>());
        Assert.That((changes, this._player.IsPlayerStoreOpeningAfterEnterSupported, this.View), Is.EqualTo((1, true, view)));
        Assert.That(TestGroupHandler.Owners.ContainsKey(this._player), Is.True);

        this._player.ClientVersion = Classic;
        Assert.That(this._player.ViewPlugIns.GetPlugIn<IItemSerializer>(), Is.Null);
        Assert.That((TestGroupHandler.Owners.ContainsKey(this._player), changes), Is.EqualTo((false, 2)));
        var packets = this.Listen();
        await this._connection.ReceiveAsync(0xC1, 4, 0x90, 1).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(1));
    }

    /// <summary>A packet is handled without what is behind its end, whatever its size is.</summary>
    /// <param name="length">The length in the header.</param>
    /// <param name="surplus">What is behind it.</param>
    [TestCase(4, 0)]
    [TestCase(4, 3)]
    [TestCase(255, 0)]
    [TestCase(256, 0)]
    [TestCase(1000, 5)]
    public async Task PacketsAsync(int length, int surplus)
    {
        var packets = this.Listen();
        var packet = Enumerable.Range(0, length + surplus).Select(x => (byte)x).ToArray();
        (packet[0], packet[1], packet[2], packet[3]) = (0xC2, (byte)(length >> 8), (byte)length, 0x90);
        await this._connection.ReceiveAsync(packet).ConfigureAwait(false);
        Assert.That(packets.Single(), Is.EqualTo(packet[..length]));
    }

    /// <summary>A packet nobody handles does nothing, and one whose handler fails is only logged.</summary>
    [Test]
    public async Task FailureAsync()
    {
        TestPacketHandler.Actions.Add(this._player, _ => throw new InvalidOperationException("test"));
        await this._connection.ReceiveAsync(0xC1, 4, 0x92, 1).ConfigureAwait(false);
        Assert.That(this._world.Logger.Errors, Is.Empty);
        await this._connection.ReceiveAsync(0xC1, 4, 0x90, 1).ConfigureAwait(false);
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(1));
        Assert.That(this._connection.Connected, Is.True);
        TestPacketHandler.Actions.Remove(this._player);
        var packets = this.Listen();
        await this._connection.ReceiveAsync(0xC1, 4, 0x90, 2).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(1));
    }

    /// <summary>A packet waits until nothing else changes the player.</summary>
    [Test]
    public async Task TurnAsync()
    {
        var packets = this.Listen();
        TaskCompletionSource end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource begin = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = Task.Run(() => this._player.RunPersistenceExclusiveAsync(async () =>
        {
            begin.SetResult();
            await end.Task.ConfigureAwait(false);
        }).AsTask());
        await begin.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        var packet = this._connection.ReceiveAsync(0xC1, 4, 0x90, 1);
        Assert.That((packet.IsCompleted, packets.Count), Is.EqualTo((false, 0)));
        end.SetResult();
        await Task.WhenAll(work, packet).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(1));
    }

    /// <summary>The vectors VP-PING-01 and VP-PING-02, and that the report of the client has to be encrypted.</summary>
    [Test]
    public async Task PingAsync()
    {
        PingCheck check = new();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPingCheckPlugIn>(check);
        var start = this._player.LastSignOfLife;
        this._world.Clock.Advance(1);
        await this._connection.ReceiveAsync(0xC1, 4, 0x0E, 0).ConfigureAwait(false);
        Assert.That(this._player.LastSignOfLife, Is.EqualTo(start));
        await this._connection.ReceiveAsync(0xC3, 4, 0x0E, 0).ConfigureAwait(false);
        Assert.That((this._player.LastSignOfLife, check.Reports.Count), Is.EqualTo((this._world.Clock.UtcNow, 0)));

        this._world.Clock.Advance(1);
        await this._connection.ReceiveAsync(0xC3, 12, 0x0E, 0, 1, 2, 3, 4, 5, 6, 0, 0).ConfigureAwait(false);
        Assert.That(this._player.LastSignOfLife, Is.EqualTo(this._world.Clock.UtcNow));
        Assert.That(check.Reports, Is.EqualTo(new[] { (0x04030201u, (ushort)0x0605) }));

        this._world.Clock.Advance(1);
        await this._connection.ReceiveAsync(0xC1, 3, 0x71).ConfigureAwait(false);
        Assert.That((this._player.LastSignOfLife, check.Reports.Count), Is.EqualTo((this._world.Clock.UtcNow, 1)));
    }

    /// <summary>When the client goes, nothing is handled any more, and what belongs to the player ends with it.</summary>
    /// <param name="isByClient">Whether the client goes; otherwise the server ends the player.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EndAsync(bool isByClient)
    {
        var view = this.View!;
        await this._player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        Assert.That(TestGroupHandler.Owners.ContainsKey(this._player), Is.True);
        if (isByClient)
        {
            await this._connection.DisconnectAsync().ConfigureAwait(false);
            Assert.That((this._player.PlayerState.CurrentState, this._connection.IsHeard), Is.EqualTo((PlayerState.Finished, false)));
            Assert.That(view.IsDisposed, Is.False);
        }

        await this._player.DisposeAsync().ConfigureAwait(false);
        Assert.That((this._connection.Connected, this._connection.IsDisposed, this._connection.IsHeard), Is.EqualTo((false, true, false)));
        Assert.That((view.IsDisposed, TestGroupHandler.Owners.ContainsKey(this._player)), Is.EqualTo((true, false)));
        this._player.ClientVersion = Extended;
        Assert.That(this._player.ViewPlugIns.GetPlugIn<IItemSerializer>(), Is.Not.TypeOf<ItemSerializerExtended>());
    }

    private List<byte[]> Listen()
    {
        List<byte[]> packets = [];
        TestPacketHandler.Actions.Add(this._player, packet =>
        {
            packets.Add(packet);
            return default;
        });
        return packets;
    }

    [Guid("A0E5B6D1-7A0C-4B0F-8E7E-2B9C5D7F6E44")]
    private sealed class PingCheck : IPingCheckPlugIn
    {
        public List<(uint Time, ushort Speed)> Reports { get; } = [];

        public ValueTask PingCheatCheckAsync(Player player, uint tickCount, ushort attackSpeed)
        {
            this.Reports.Add((tickCount, attackSpeed));
            return default;
        }
    }
}
