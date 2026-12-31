// <copyright file="CharacterMoveTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.Pathfinding;

/// <summary>
/// Tests for the <see cref="CharacterWalkHandlerPlugIn"/>.
/// </summary>
[TestFixture]
public class CharacterMoveTest
{
    private static readonly Point StartPoint = new(147, 120);
    private static readonly Point EndPoint = new(151, 122);

    /// <summary>
    /// Tests if handling a walk packet results in the correct target coordinates.
    /// </summary>
    [Test]
    public async ValueTask TestWalkTargetIsCorrectAsync()
    {
        var player = await this.DoTheWalkAsync().ConfigureAwait(false);
        Assert.That(player.WalkTarget, Is.EqualTo(EndPoint));
    }

    /// <summary>
    /// Tests if handling a walk packet results in the correct walk directions.
    /// </summary>
    [Test]
    public async ValueTask TestWalkStepsAreCorrectAsync()
    {
        var player = await this.DoTheWalkAsync().ConfigureAwait(false);

        // the next check is questionable - there is a timer which is removing a direction every 500ms. If the test runs "too slow", the count is 3 ;-)
        Memory<WalkingStep> steps = new WalkingStep[16];
        var count = await player.GetStepsAsync(steps).ConfigureAwait(false);
        Assert.That(count, Is.EqualTo(4));

        steps = steps.Slice(0, count);
        Assert.That(steps.Span[0].From, Is.EqualTo(StartPoint));
        Assert.That(steps.Span[steps.Length - 1].To, Is.EqualTo(EndPoint));
        for (var index = 0; index < steps.Span.Length; index++)
        {
            var direction = steps.Span[index];
            Assert.That(direction.From, Is.Not.EqualTo(direction.To));
        }
    }

    /// <summary>
    /// Tests if the walk directions are returned in the order in which they are walked.
    /// </summary>
    [Test]
    public async ValueTask TestWalkDirectionsAreInWalkingOrderAsync()
    {
        var player = await this.DoTheWalkAsync().ConfigureAwait(false);

        Memory<Direction> directions = new Direction[16];
        var count = await player.GetDirectionsAsync(directions).ConfigureAwait(false);

        Assert.That(
            directions[..count].ToArray(),
            Is.EqualTo(new[] { Direction.SouthEast, Direction.SouthEast, Direction.East, Direction.East }));
    }

    /// <summary>
    /// Tests if a walk packet without steps - the way the client reports that it stopped a walk by
    /// itself - ends the walk at the position the client reports.
    /// </summary>
    [Test]
    public async ValueTask TestWalkWithoutStepsEndsTheWalkAsync()
    {
        var player = await this.DoTheWalkAsync().ConfigureAwait(false);
        var stopPoint = (await GetWalkPointsAsync(player).ConfigureAwait(false))[1];
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, stopPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(stopPoint));
        });
    }

    /// <summary>
    /// Tests if the end of a walk is reported to the other players in view, but not to the player which
    /// stopped. Its client already placed the character and started the attack animation; telling it
    /// again would pull the character onto the tile centre and drop that animation.
    /// </summary>
    [Test]
    public async ValueTask TestEndOfWalkIsReportedToObserversOnlyAsync()
    {
        var player = await this.DoTheWalkAsync().ConfigureAwait(false);
        var observer = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        await player.AddObserverAsync(observer).ConfigureAwait(false);
        var stopPoint = (await GetWalkPointsAsync(player).ConfigureAwait(false))[1];
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, stopPoint).ConfigureAwait(false);

        Mock.Get(observer.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Never);
    }

    /// <summary>
    /// Tests if the other players in view only get the walk, when the walk starts at a position which
    /// differs from the server position. An instant move before it would make their clients glide the
    /// character instead of letting it walk.
    /// </summary>
    [Test]
    public async ValueTask TestWalkStartSynchronizationIsNotSentToObserversAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var observer = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        await player.AddObserverAsync(observer).ConfigureAwait(false);
        player.Position = new Point((byte)(StartPoint.X - 2), StartPoint.Y);

        var packet = new byte[] { 0xC1, 0x08, (byte)PacketType.Walk, StartPoint.X, StartPoint.Y, 0x44, 0x33, 0x44 };
        await new CharacterWalkHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(player.WalkTarget, Is.EqualTo(EndPoint));
        var observerView = Mock.Get(observer.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!);
        observerView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Never);
        observerView.Verify(p => p.ObjectMovedAsync(player, MoveType.Walk), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Never);
    }

    /// <summary>
    /// Tests if a reported stop position which the current walk doesn't pass through, and which
    /// is further away than a walk may start from us, ends the walk where we are and tells the player,
    /// so it can't be used to leave the path and the client doesn't stay apart from us.
    /// </summary>
    [Test]
    public async ValueTask TestStopPositionOutsideOfTheWalkEndsTheWalkAndResynchronizesAsync()
    {
        var player = await this.DoTheSlowWalkAsync().ConfigureAwait(false);
        var walkPoints = await GetWalkPointsAsync(player).ConfigureAwait(false);
        var position = player.Position;
        var offPathPoint = new Point(position.X, (byte)(position.Y - 6));
        Assert.That(walkPoints, Does.Not.Contain(offPathPoint), "The test needs a position the walk doesn't pass through.");

        await HandleStopPacketAsync(player, offPathPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(position));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);
    }

    /// <summary>
    /// Tests if a reported stop position which the current walk doesn't pass through, and which is
    /// within the offset a walk may start from us, ends the walk where we are without pulling the
    /// player back: the difference is plausible with some network lag, and everybody in view would see
    /// the character slide.
    /// </summary>
    [Test]
    public async ValueTask TestStopPositionOutsideOfTheWalkWithinTheStartOffsetIsToleratedAsync()
    {
        var player = await this.DoTheSlowWalkAsync().ConfigureAwait(false);
        var walkPoints = await GetWalkPointsAsync(player).ConfigureAwait(false);
        var position = player.Position;
        var offPathPoint = new Point(position.X, (byte)(position.Y - 3));
        Assert.That(walkPoints, Does.Not.Contain(offPathPoint), "The test needs a position the walk doesn't pass through.");

        await HandleStopPacketAsync(player, offPathPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(position));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Never);
    }

    /// <summary>
    /// Tests if a player standing still isn't told anything when its client reports a position
    /// up to the offset a walk may start from us: every swing reports the position, and a correction
    /// would drop the attack animation.
    /// </summary>
    [Test]
    public async ValueTask TestStandingPlayerReportingAPositionWithinTheStartOffsetIsLeftAloneAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 3), StartPoint.Y)).ConfigureAwait(false);
        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 5), StartPoint.Y)).ConfigureAwait(false);

        Assert.That(player.Position, Is.EqualTo(StartPoint));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, It.IsAny<MoveType>()), Times.Never);
    }

    /// <summary>
    /// Tests if a reported stop position next to ours is taken even when the walk doesn't pass
    /// through it: it's the client rounding a position between two tiles. The player isn't told again.
    /// </summary>
    [Test]
    public async ValueTask TestStopPositionNextToUsIsTakenAsync()
    {
        var player = await this.DoTheSlowWalkAsync().ConfigureAwait(false);
        var walkPoints = await GetWalkPointsAsync(player).ConfigureAwait(false);
        var position = player.Position;
        var nextPoint = new Point(position.X, (byte)(position.Y - 1));
        Assert.That(walkPoints, Does.Not.Contain(nextPoint), "The test needs a position the walk doesn't pass through.");
        Assert.That(player.CurrentMap!.Terrain.WalkMap[nextPoint.X, nextPoint.Y], Is.True, "The test needs a walkable position.");

        await HandleStopPacketAsync(player, nextPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(nextPoint));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Never);
    }

    /// <summary>
    /// Tests that a reported stop position one step ahead is accepted while the server position
    /// is behind it, because the client may legitimately be ahead by the time since the last step.
    /// </summary>
    [Test]
    public async ValueTask TestStopPositionOneStepAheadIsAcceptedAsync()
    {
        var player = await this.DoTheSlowWalkAsync().ConfigureAwait(false);
        var walkPoints = await GetWalkPointsAsync(player).ConfigureAwait(false);
        var stopPoint = walkPoints[2];
        await HandleStopPacketAsync(player, stopPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(stopPoint));
        });
    }

    /// <summary>
    /// Tests if a reported stop position further away than a walk may start away from us isn't taken, so
    /// the request can't be used to travel the rest of the path at once.
    /// the walk ends where we are and the player is told about it.
    /// </summary>
    [Test]
    public async ValueTask TestStopPositionTooFarAwayIsNotTakenAsync()
    {
        var player = await this.DoTheSlowWalkAsync().ConfigureAwait(false);
        var farAway = new Point((byte)(StartPoint.X + 10), StartPoint.Y);
        player.Position = farAway;

        await HandleStopPacketAsync(player, EndPoint).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(farAway));
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);
    }

    /// <summary>
    /// Tests if a player standing still is told where we have it, when its client reports a
    /// position further away than a walk may start from us.
    /// </summary>
    [Test]
    public async ValueTask TestStandingPlayerReportingAnotherPositionIsResynchronizedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 6), StartPoint.Y)).ConfigureAwait(false);

        Assert.That(player.Position, Is.EqualTo(StartPoint));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);
    }

    /// <summary>
    /// Tests if a player standing still isn't told anything when its client reports our
    /// position or the next tile: every swing reports the position, and a correction would drop the
    /// attack animation.
    /// </summary>
    [Test]
    public async ValueTask TestStandingPlayerReportingTheNextTileIsLeftAloneAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, StartPoint).ConfigureAwait(false);
        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 1), (byte)(StartPoint.Y + 1))).ConfigureAwait(false);

        Assert.That(player.Position, Is.EqualTo(StartPoint));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, It.IsAny<MoveType>()), Times.Never);
    }

    /// <summary>
    /// Tests that a client which restarts its walk on every request can't execute steps faster
    /// than the character's step delay.
    /// </summary>
    [Test]
    public async ValueTask TestRapidWalkRestartsCannotExceedStepPaceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = StartPoint;
        player.Attributes![Stats.MovementSpeed] = 40;

        var startPosition = player.Position;
        var stepDelay = player.StepDelay;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromMilliseconds(500))
        {
            var from = player.Position;
            var to = new Point((byte)(from.X + 1), from.Y);
            WalkingStep[] steps = [new() { From = from, To = to, Direction = Direction.East }];
            await player.WalkToAsync(to, steps).ConfigureAwait(false);
            await Task.Delay(20).ConfigureAwait(false);
        }

        stopwatch.Stop();
        await player.StopWalkingAsync().ConfigureAwait(false);
        var distance = player.Position.EuclideanDistanceTo(startPosition);
        var maxSteps = (stopwatch.Elapsed.TotalMilliseconds / stepDelay.TotalMilliseconds) + 2;

        Assert.That(distance, Is.LessThanOrEqualTo(maxSteps), "Walk restarts granted more steps than the step delay allows.");
    }

    /// <summary>
    /// Tests if a walk packet without steps still applies the rotation it carries, which is what it was
    /// used for before it also ended the walk.
    /// </summary>
    [Test]
    public async ValueTask TestWalkWithoutStepsAppliesTheRotationAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = StartPoint;

        await HandleStopPacketAsync(player, StartPoint, rotation: 3).ConfigureAwait(false);

        Assert.That(player.Rotation, Is.EqualTo(Direction.SouthEast));
    }

    /// <summary>
    /// Tests that a walk which is requested during a teleport is ignored, so that the player arrives exactly at the target.
    /// </summary>
    [Test]
    public async ValueTask WalkDuringTeleportIsIgnoredAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.MoveAsync(StartPoint).ConfigureAwait(false);
        var teleportTarget = new Point(140, 125);

        var teleport = player.TeleportAsync(teleportTarget, new HNMO.Persistence.BasicModel.Skill { Number = 6 });
        Assert.That(player.IsTeleporting, Is.True);
        Assert.That(player.Position, Is.EqualTo(teleportTarget));

        foreach (var from in new[] { StartPoint, teleportTarget })
        {
            var to = new Point((byte)(from.X + 1), from.Y);
            await player.WalkToAsync(to, new WalkingStep[] { new() { From = from, To = to, Direction = from.GetDirectionTo(to) } }).ConfigureAwait(false);
            Assert.That(player.IsWalking, Is.False);
            Assert.That(player.Position, Is.EqualTo(teleportTarget));
        }

        await teleport.ConfigureAwait(false);

        Assert.That(player.IsTeleporting, Is.False);
        Assert.That(player.Position, Is.EqualTo(teleportTarget));
    }

    /// <summary>
    /// Tests that an area skill during a teleport finds the player at the target, and not anymore at the place which it left.
    /// </summary>
    [Test]
    public async ValueTask AreaDuringTeleportFindsThePlayerAtTheTargetAsync()
    {
        const int range = 4;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.MoveAsync(StartPoint).ConfigureAwait(false);
        var map = player.CurrentMap!;
        var teleportTarget = new Point(140, 125);
        Assert.That(map.GetAttackablesInRange(StartPoint, range), Does.Contain(player));
        Assert.That(map.GetAttackablesInRange(teleportTarget, range), Does.Not.Contain(player));

        var teleport = player.TeleportAsync(teleportTarget, new HNMO.Persistence.BasicModel.Skill { Number = 6 });

        Assert.That(player.IsTeleporting, Is.True);
        Assert.That(map.GetAttackablesInRange(StartPoint, range), Does.Not.Contain(player));
        Assert.That(map.GetAttackablesInRange(teleportTarget, range), Does.Contain(player));

        await teleport.ConfigureAwait(false);

        Assert.That(map.GetAttackablesInRange(StartPoint, range), Does.Not.Contain(player));
        Assert.That(map.GetAttackablesInRange(teleportTarget, range), Does.Contain(player));
    }

    /// <summary>
    /// Gets every position the player's current walk passes through, from its start to its target.
    /// </summary>
    /// <param name="player">The walking player.</param>
    /// <returns>The positions of the walk.</returns>
    private static async ValueTask<IList<Point>> GetWalkPointsAsync(Player player)
    {
        Memory<WalkingStep> steps = new WalkingStep[16];
        var count = await player.GetStepsAsync(steps).ConfigureAwait(false);
        steps = steps[..count];

        var points = new List<Point> { steps.Span[0].From };
        foreach (var step in steps.Span)
        {
            points.Add(step.To);
        }

        return points;
    }

    /// <summary>
    /// Handles a walk packet without any steps, the way the client reports that it stopped a walk.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="stopPoint">The position the client reports it stopped at.</param>
    /// <param name="rotation">The rotation the client reports.</param>
    private static ValueTask HandleStopPacketAsync(Player player, Point stopPoint, byte rotation = 4)
    {
        var packet = new byte[] { 0xC1, 0x06, (byte)PacketType.Walk, stopPoint.X, stopPoint.Y, (byte)(rotation << 4) };

        return new CharacterWalkHandlerPlugIn().HandlePacketAsync(player, packet);
    }

    /// <summary>
    /// Performs the example walk slowed down, and waits until its first step is done: the
    /// walker takes it right away in the background, and the player stays there for the test.
    /// </summary>
    /// <returns>The player which walks.</returns>
    private async ValueTask<Player> DoTheSlowWalkAsync()
    {
        var player = await this.DoTheWalkAsync(movementSpeedFactor: 0.0001f).ConfigureAwait(false);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (player.Position == StartPoint && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(player.Position, Is.Not.EqualTo(StartPoint), "The walker didn't take its first step.");
        return player;
    }

    /// <summary>
    /// Creates the player and performs the example walk.
    /// By example: walking from 147, 120 to 151, 122: C1 08 D4 93 78 44 33 44
    /// The packet contains the starting coordinates and the target is determined by the given path.
    /// </summary>
    /// <param name="movementSpeedFactor">The movement speed factor of the player, if it should differ from the default.</param>
    /// <returns>The player which walked.</returns>
    private async ValueTask<Player> DoTheWalkAsync(float? movementSpeedFactor = null)
    {
        var packet = new byte[] { 0xC1, 0x08, (byte)PacketType.Walk, 0x93, 0x78, 0x44, 0x33, 0x44 };
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        if (movementSpeedFactor is { } factor)
        {
            player.Attributes!.AddElement(new SimpleElement(factor, AggregateType.AddRaw), Stats.MovementSpeedFactor);
        }

        player.SelectedCharacter!.PositionX = StartPoint.X;
        player.SelectedCharacter.PositionY = StartPoint.Y;
        var moveHandler = new CharacterWalkHandlerPlugIn();
        await moveHandler.HandlePacketAsync(player, packet).ConfigureAwait(false);

        return player;
    }

    /// <summary>
    /// Tests that a stopped player whose position stayed 4 tiles behind a tolerated stop offset still lands a melee hit.
    /// </summary>
    [Test]
    public async ValueTask MeleeHitAfterToleratedStopOffsetCountsAsync()
    {
        var (player, monster) = await CreatePlayerAndMonsterFourTilesApartAsync().ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(50, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(new SimpleElement(60, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        player.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.AttackRatePvm);
        player.Attributes.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.AttackDamageIncrease);
        var beforeHp = monster.Health;

        var hitAction = new HitAction();
        await hitAction.HitAsync(player, monster, 0, Direction.East).ConfigureAwait(false);

        Assert.That(monster.Health, Is.LessThan(beforeHp));
    }

    /// <summary>
    /// Tests that a stopped player whose position stayed 4 tiles behind a tolerated stop offset is put right at the first short-skill hit.
    /// </summary>
    [Test]
    public async ValueTask ShortSkillAfterToleratedStopOffsetPutsPlayerRightAsync()
    {
        var (player, monster) = await CreatePlayerAndMonsterFourTilesApartAsync().ConfigureAwait(false);
        var skill = new Skill { Number = 19, Range = 1, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var plugIn = new TargetedSkillDefaultPlugin();
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!)
            .Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);
    }

    /// <summary>
    /// Tests that an out-of-range skill resync is sent at most once a second per player and not repeated without moving.
    /// </summary>
    [Test]
    public async ValueTask OutOfRangeSkillResyncIsThrottledAndNotRepeatedWithoutMovingAsync()
    {
        var (player, monster) = await CreatePlayerAndMonsterFourTilesApartAsync().ConfigureAwait(false);
        var skill = new Skill { Number = 19, Range = 1, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var clock = new SteppingTimeProvider(TimeSpan.FromSeconds(10));
        var plugIn = new TargetedSkillDefaultPlugin { TimeProvider = clock };
        var movedView = Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!);

        // First out-of-range hit at t=10s sends the player's position.
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);
        movedView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);

        // Even after >1 second (t=12s), if the player has not moved, it is not sent again.
        clock.Advance(TimeSpan.FromSeconds(2));
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);
        movedView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Once);

        // After a new move (>1s since t=10s), it sends once at t=12s.
        var walkNext = new Point((byte)(StartPoint.X + 1), StartPoint.Y);
        await player.WalkToAsync(walkNext, new WalkingStep[] { new() { From = StartPoint, To = walkNext, Direction = Direction.East } }).ConfigureAwait(false);
        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 4), StartPoint.Y)).ConfigureAwait(false);

        // The walker takes the first step in the background; whether it was done before the stop is left to chance.
        player.Position = StartPoint;
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);
        movedView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Exactly(2));

        // After another tolerated stop within 1 second (t=12.5s), the 1-second throttle prevents sending again.
        await player.WalkToAsync(walkNext, new WalkingStep[] { new() { From = StartPoint, To = walkNext, Direction = Direction.East } }).ConfigureAwait(false);
        await HandleStopPacketAsync(player, new Point((byte)(StartPoint.X + 4), StartPoint.Y)).ConfigureAwait(false);

        // The walker takes the first step in the background; whether it was done before the stop is left to chance.
        player.Position = StartPoint;
        clock.Advance(TimeSpan.FromMilliseconds(500));
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);
        movedView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Exactly(2));

        // Once 1 second has elapsed since the previous send (t=13.1s), the new move's position is sent.
        clock.Advance(TimeSpan.FromMilliseconds(600));
        await plugIn.PerformSkillAsync(player, monster, 19).ConfigureAwait(false);
        movedView.Verify(p => p.ObjectMovedAsync(player, MoveType.Instant), Times.Exactly(3));
    }

    private sealed class SteppingTimeProvider(TimeSpan initial) : TimeProvider
    {
        private long _ticks = initial.Ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => this._ticks;

        public void Advance(TimeSpan delta) => this._ticks += delta.Ticks;
    }

    private static async ValueTask<(Player Player, Monster Monster)> CreatePlayerAndMonsterFourTilesApartAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.MoveAsync(StartPoint).ConfigureAwait(false);
        var walkTarget = new Point((byte)(StartPoint.X + 1), StartPoint.Y);
        await player.WalkToAsync(walkTarget, new WalkingStep[] { new() { From = StartPoint, To = walkTarget, Direction = Direction.East } }).ConfigureAwait(false);
        var stopAt = new Point((byte)(StartPoint.X + 4), StartPoint.Y);
        await HandleStopPacketAsync(player, stopAt).ConfigureAwait(false);

        // The walker takes the first step in the background; whether it was done before the stop is left to chance.
        player.Position = StartPoint;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!).Invocations.Clear();

        var map = player.CurrentMap!;
        var definition = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 0, Designation = "Bull", AttackDelay = TimeSpan.FromMilliseconds(400), MoveDelay = TimeSpan.FromMilliseconds(400) };
        definition.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var monsterPoint = new Point((byte)(StartPoint.X + 4), StartPoint.Y);
        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = monsterPoint.X, X2 = monsterPoint.X, Y1 = monsterPoint.Y, Y2 = monsterPoint.Y, Quantity = 1 };
        var monster = new Monster(area, definition, map, NullDropGenerator.Instance, new NullMonsterIntelligence(), player.GameContext.PlugInManager, player.GameContext.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();
        await map.AddAsync(monster).ConfigureAwait(false);
        await monster.AddObserverAsync(player).ConfigureAwait(false);
        return (player, monster);
    }
}