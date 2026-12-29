// <copyright file="Batch14AntiFloodBoundsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.Vault;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Verifies anti-flood rate limiter resilience and fail-closed packet bounds across walk, F5 group, item move, and vault money handlers.</summary>
[TestFixture]
internal class Batch14AntiFloodBoundsTests : ViewTestBase
{
    /// <summary>HnmoPacketRateLimiter handles backward clock jumps and invalid constructor arguments without locking out or throwing.</summary>
    [Test]
    public void RateLimiterHandlesBackwardClockAndInvalidBounds()
    {
        var clock = new JumpingTimeProvider();
        var limiter = new HnmoPacketRateLimiter(2, 1.0, clock);
        var world = new PlayerWorld();
        var player = new Player(world, new PlayerViews());

        Assert.That(limiter.TryTake(player), Is.True);
        Assert.That(limiter.TryTake(player), Is.True);
        Assert.That(limiter.TryTake(player), Is.False);

        // Backward clock jump must not subtract tokens or push bucket deeply negative.
        clock.JumpMs(-60_000);
        Assert.That(limiter.TryTake(player), Is.False);

        // Advancing 1 second from the prior timestamp refills 1 token cleanly.
        clock.JumpMs(61_000);
        Assert.That(limiter.TryTake(player), Is.True);
        Assert.That(limiter.TryTake(player), Is.False);

        // Invalid constructor bounds fail closed or degrade safely without NaN.
        Assert.That(new HnmoPacketRateLimiter(0, 5.0, clock).TryTake(player), Is.False);
        Assert.That(new HnmoPacketRateLimiter(-5, 5.0, clock).TryTake(player), Is.False);
        var negativeRate = new HnmoPacketRateLimiter(1, -10.0, clock);
        Assert.That(negativeRate.TryTake(player), Is.True);
        clock.JumpMs(5_000);
        Assert.That(negativeRate.TryTake(player), Is.False);
        var nanRate = new HnmoPacketRateLimiter(1, double.NaN, clock);
        Assert.That(nanRate.TryTake(player), Is.True);
        Assert.That(nanRate.TryTake(player), Is.False);
    }

    /// <summary>ChatCommandGroupHandlerPlugIn ignores empty and truncated packets without throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChatCommandGroupHandlerIgnoresEmptyAndTruncatedPacketsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var handler = new ChatCommandGroupHandlerPlugIn(this.Player, this.Player.GameContext.PlugInManager, NullLoggerFactory.Instance);

        await handler.HandlePacketAsync(this.Player, Memory<byte>.Empty).ConfigureAwait(false);
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1 }.AsMemory()).ConfigureAwait(false);
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC2, 0x00 }.AsMemory()).ConfigureAwait(false);
        Assert.Pass();
    }

    /// <summary>CharacterWalkHandlerPlugIn rejects oversized step counts and map-edge wraparound steps.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WalkHandlerRejectsOversizedAndWraparoundPacketsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var start = new HNMO.Pathfinding.Point(0, 10);
        this.Player.Position = start;
        var handler = new CharacterWalkHandlerPlugIn();

        // StepCount = 20 (> Walker.MaximumSteps = 16) with 10 packed direction bytes.
        var oversized = new byte[6 + 10];
        oversized[0] = 0xC1;
        oversized[1] = (byte)oversized.Length;
        oversized[2] = WalkRequest.Code;
        oversized[3] = start.X;
        oversized[4] = start.Y;
        oversized[5] = 20;
        await handler.HandlePacketAsync(this.Player, oversized.AsMemory()).ConfigureAwait(false);
        Assert.That(this.Player.Position, Is.EqualTo(start));

        // Wraparound from (0, 10) stepping West (-1, -1) -> (255, 9).
        var wrap = new byte[] { 0xC1, 7, WalkRequest.Code, 0, 10, 1, (byte)(Direction.West.ToPacketByte() << 4) };
        await handler.HandlePacketAsync(this.Player, wrap.AsMemory()).ConfigureAwait(false);
        Assert.That(this.Player.Position, Is.EqualTo(start));

        // Truncated packet ignored cleanly.
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 3, WalkRequest.Code }.AsMemory()).ConfigureAwait(false);
        Assert.That(this.Player.Position, Is.EqualTo(start));
    }

    /// <summary>ItemMoveHandlerPlugIn and ItemMoveExtendedHandlerPlugIn fail closed on burst truncated and invalid-storage packets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemMoveHandlersIgnoreBurstMalformedPacketsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var standard = new ItemMoveHandlerPlugIn();
        var extended = new ItemMoveExtendedHandlerPlugIn();

        for (var i = 0; i < 20; i++)
        {
            await standard.HandlePacketAsync(this.Player, new byte[] { 0xC1, 5, ItemMoveRequest.Code, 0xFF, 0xFE }.AsMemory()).ConfigureAwait(false);
            await extended.HandlePacketAsync(this.Player, new byte[] { 0xC1, 3, ItemMoveRequestExtended.Code }.AsMemory()).ConfigureAwait(false);
            await extended.HandlePacketAsync(this.Player, new byte[] { 0xC1, 7, ItemMoveRequestExtended.Code, 0xFF, 0xFE, 0xFE, 0xFF }.AsMemory()).ConfigureAwait(false);
        }

        Assert.Pass();
    }

    /// <summary>VaultMoneyHandlerPlugIn rejects amounts above int.MaxValue without mutating inventory money.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultMoneyHandlerRejectsAmountsAboveIntMaxValueAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.TryAddMoney(500);
        var startMoney = this.Player.Money;
        var handler = new VaultMoneyHandlerPlugIn();

        var packet = new byte[VaultMoveMoneyRequest.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = VaultMoveMoneyRequest.Code;
        packet[3] = (byte)VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault;
        BitConverter.GetBytes(0x8000_0001u).CopyTo(packet, 4);

        await handler.HandlePacketAsync(this.Player, packet.AsMemory()).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.EqualTo(startMoney));
    }

    private sealed class JumpingTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => this._ticks;

        public void JumpMs(long milliseconds) => this._ticks += milliseconds * TimeSpan.TicksPerMillisecond;
    }
}
