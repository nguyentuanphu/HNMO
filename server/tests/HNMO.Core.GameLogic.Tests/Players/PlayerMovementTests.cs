// <copyright file="PlayerMovementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;

/// <summary>Tests how a player walks, stops and is moved.</summary>
[TestFixture]
internal class PlayerMovementTests
{
    // 100 ms * 40 / speed 12.
    private const double StepDelay = 4000.0 / 12;

    private PlayerWorld _world = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;
    private PlayerViews _otherViews = null!;
    private WalkPlugIn _plugIn = null!;

    /// <summary>Brings two players to the map.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._plugIn = new();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IWalkStepPlugIn>(this._plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IWalkRequestValidationPlugIn>(this._plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IMovementStateResetPlugIn>(this._plugIn);
        (_, this._otherViews) = await this._world.EnterAsync().ConfigureAwait(false);
        (this._player, this._views) = await this._world.EnterAsync().ConfigureAwait(false);
        this._otherViews.TakeLog();
    }

    /// <summary>No test may cause an error in the log.</summary>
    [TearDown]
    public void TearDown() => Assert.That(this._world.Logger.Errors, Is.Empty);

    /// <summary>The first step is taken at once, the next ones after their delay. Others are told at the start.</summary>
    [Test]
    public async Task WalksAsync()
    {
        await this.WalkAsync(100, 102).ConfigureAwait(false);
        this.ExpectPosition(101);
        Assert.That((this._player.IsWalking, this._player.WalkTarget), Is.EqualTo((true, new Point(102, 100))));
        Assert.That(this._otherViews.TakeLog(), Has.Length.EqualTo(1).And.All.StartsWith("other Walk"));
        this._world.Clock.Advance(StepDelay + 1);
        this.ExpectPosition(102);
        this._world.Clock.Advance(StepDelay + 1);
        Assert.That(() => this._player.IsWalking, Is.False.After(2000, 5));
        Assert.That(this._views.TakeLog(), Is.Empty);
        Assert.That(this._plugIn.Steps, Is.EqualTo(new[] { "100-101 333", "101-102 333" }));
        Assert.That(this._player.Rotation, Is.EqualTo(new Point(101, 100).GetDirectionTo(new(102, 100))));
    }

    /// <summary>A new walk doesn't make the player faster.</summary>
    [Test]
    public async Task NewWalkIsPacedAsync()
    {
        await this.WalkAsync(100, 101).ConfigureAwait(false);
        this.ExpectPosition(101);
        this._world.Clock.Advance(100);
        await this.WalkAsync(101, 102).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        this.ExpectPosition(101);
        this._world.Clock.Advance(StepDelay - 99);
        this.ExpectPosition(102);
    }

    /// <summary>A walk without steps is refused, and the client goes back.</summary>
    [Test]
    public async Task NoStepsAsync()
    {
        await this._player.WalkToAsync(new(105, 100), default).ConfigureAwait(false);
        this.ExpectRejected();
    }

    /// <summary>Whoever can't move is put back.</summary>
    /// <param name="effect">What holds the player.</param>
    [TestCase("IsFrozen")]
    [TestCase("IsStunned")]
    [TestCase("IsAsleep")]
    public async Task HeldAsync(string effect)
    {
        await this.WalkAsync(100, 103).ConfigureAwait(false);
        this.ExpectPosition(101);
        var attribute = (AttributeDefinition)typeof(Stats).GetProperty(effect)!.GetValue(null)!;
        this._player.Attributes![attribute] = 1;
        await this.WalkAsync(101, 103).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, string.Join(",", this._views.TakeLog())), Is.EqualTo((false, "me Instant 101/100")));
        await this._player.MoveByClientRequestAsync(new(105, 100)).ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Is.EqualTo(new[] { "me Instant 101/100" }));
        this._player.Attributes[attribute] = 0;
        await this._player.MoveByClientRequestAsync(new(105, 100)).ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Is.EqualTo(new[] { "me Instant 101/100" }), "Without a debugger, nobody can jump.");
    }

    /// <summary>A plug-in can refuse a walk.</summary>
    [Test]
    public async Task RefusedByPlugInAsync()
    {
        this._plugIn.Refuses = true;
        await this.WalkAsync(100, 102).ConfigureAwait(false);
        this.ExpectRejected();
    }

    /// <summary>A walk ends in front of a wall. Without any free step, it's refused.</summary>
    [Test]
    public async Task WallAsync()
    {
        await this._player.MoveAsync(new(47, 100)).ConfigureAwait(false);
        await this.WalkAsync(47, 52).ConfigureAwait(false);
        Assert.That(this._player.WalkTarget, Is.EqualTo(new Point(49, 100)));
        await this._player.MoveAsync(new(49, 100)).ConfigureAwait(false);
        this._views.TakeLog();
        await this.WalkAsync(49, 52).ConfigureAwait(false);
        this.ExpectRejected(49);
    }

    /// <summary>The client may start up to five tiles from the position of the server.</summary>
    [Test]
    public async Task StartsElsewhereAsync()
    {
        await this.WalkAsync(105, 106).ConfigureAwait(false);
        this.ExpectPosition(106);
        Assert.That(this._plugIn.Steps[0], Is.EqualTo("100-105 333"));
        await this._player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        this._views.TakeLog();
        await this.WalkAsync(106, 107).ConfigureAwait(false);
        this.ExpectRejected();
    }

    /// <summary>On the running walk, the client may only be as far ahead as the time allows.</summary>
    [Test]
    public async Task StartsAheadOnTheWalkAsync()
    {
        await this.WalkAsync(100, 108).ConfigureAwait(false);
        this.ExpectPosition(101);
        await this.WalkAsync(104, 108).ConfigureAwait(false);
        this.ExpectRejected(101);
        await this.WalkAsync(101, 108).ConfigureAwait(false);
        await this.WalkAsync(103, 108).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X), Is.EqualTo((true, 103)));
    }

    /// <summary>Small corrections are free until there are too many of them.</summary>
    [Test]
    public async Task SmallCorrectionsAsync()
    {
        await this.WalkAsync(100, 108).ConfigureAwait(false);
        this.ExpectPosition(101);
        for (var x = 101; x < 105; x++)
        {
            await this.WalkAsync(x, 108).ConfigureAwait(false);
            await this._player.StopWalkAtAsync(new((byte)(x + 1), 100)).ConfigureAwait(false);
        }

        Assert.That(this._plugIn.Steps, Is.EqualTo(new[] { "100-101 333", "104-105 333" }));
    }

    /// <summary>A stop on the walk is taken over. Only the others are told.</summary>
    [Test]
    public async Task StopsAsync()
    {
        await this.WalkAsync(100, 105).ConfigureAwait(false);
        this.ExpectPosition(101);
        this._otherViews.TakeLog();
        await this._player.StopWalkAtAsync(new(102, 100)).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X), Is.EqualTo((false, 102)));
        Assert.That((this._views.TakeLog().Length, string.Join(",", this._otherViews.TakeLog())), Is.EqualTo((0, "other Instant 102/100")));
    }

    /// <summary>A stop far away isn't believed. Everybody gets the position of the server.</summary>
    [Test]
    public async Task StopsFarAwayAsync()
    {
        await this.WalkAsync(100, 105).ConfigureAwait(false);
        this.ExpectPosition(101);
        this._otherViews.TakeLog();
        await this._player.StopWalkAtAsync(new(105, 100)).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X), Is.EqualTo((false, 101)));
        Assert.That((this._views.TakeLog().Single(), this._otherViews.TakeLog().Single()), Is.EqualTo(("me Instant 101/100", "other Instant 101/100")));
    }

    /// <summary>While standing, a small difference doesn't matter. A large one is corrected.</summary>
    [Test]
    public async Task StopsWhileStandingAsync()
    {
        await this._player.StopWalkAtAsync(new(101, 101)).ConfigureAwait(false);
        Assert.That(((int)this._player.Position.X, this._views.TakeLog().Length), Is.EqualTo((100, 0)));
        await this._player.StopWalkAtAsync(new(102, 100)).ConfigureAwait(false);
        Assert.That((this._views.TakeLog().Single(), this._otherViews.TakeLog().Single()), Is.EqualTo(("me Instant 100/100", "other Instant 100/100")));
    }

    /// <summary>A warp and a disconnect end the walk.</summary>
    /// <param name="leaves">Whether the player leaves the game.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LeavesTheWalkAsync(bool leaves)
    {
        await this.WalkAsync(100, 108).ConfigureAwait(false);
        this.ExpectPosition(101);
        await (leaves ? this._player.DisconnectAsync() : new ValueTask(this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).AsTask())).ConfigureAwait(false);
        Assert.That(this._player.IsWalking, Is.False);
        this._world.Clock.Advance(StepDelay + 1);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X), Is.EqualTo((false, leaves ? 101 : 20)));
    }

    /// <summary>A warp while the walk is checked counts more than the walk.</summary>
    [Test]
    public async Task WarpDuringTheCheckAsync()
    {
        this._plugIn.OnValidate = async () =>
        {
            await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
            await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        };
        await this.WalkAsync(100, 105).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X, this._player.CurrentMap), Is.EqualTo((false, 100, this._world.SecondMap)));
    }

    /// <summary>After a move by the server, small corrections are free again.</summary>
    /// <param name="isMoved">Whether the server moves the player in between.</param>
    /// <param name="charged">The number of corrections which count as a step.</param>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task MoveForgetsCorrectionsAsync(bool isMoved, int charged)
    {
        for (var x = 101; x < 105; x++)
        {
            if (x == 104 && isMoved)
            {
                await this._player.MoveAsync(this._player.Position).ConfigureAwait(false);
            }

            await this.WalkAsync(x, 108).ConfigureAwait(false);
            await this._player.StopWalkAtAsync(new((byte)x, 100)).ConfigureAwait(false);
        }

        Assert.That(this._plugIn.Steps.Count(x => x.StartsWith("103-104")), Is.EqualTo(charged));
    }

    /// <summary>In a safezone everybody walks at the lowest speed.</summary>
    /// <param name="isInSafezone">Whether it's a safezone.</param>
    /// <param name="delay">The time of a step.</param>
    [TestCase(true, 333)]
    [TestCase(false, 166)]
    public async Task SafezoneSpeedAsync(bool isInSafezone, int delay)
    {
        this._player.Attributes![Stats.MovementSpeed] = 24;
        this._player.CurrentMap!.Terrain.SafezoneMap[100, 100] = isInSafezone;
        await this.WalkAsync(100, 101).ConfigureAwait(false);
        Assert.That(() => this._plugIn.Steps.ToArray(), Is.EqualTo(new[] { $"100-101 {delay}" }).After(2000, 5));
    }

    /// <summary>Under water another speed counts, and the factor always does.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">Its value.</param>
    /// <param name="delay">The time of a step.</param>
    [TestCase("IsUnderwater", 1, 166)]
    [TestCase("MovementSpeedFactor", 2, 166)]
    public async Task OtherSpeedsAsync(string attribute, float value, int delay)
    {
        this._player.Attributes!.AddElement(new SimpleElement(24, AggregateType.AddRaw), Stats.MovementSpeedUnderwater);
        if (attribute == "IsUnderwater")
        {
            this._player.Attributes.AddElement(new SimpleElement(value, AggregateType.AddRaw), Stats.IsUnderwater);
        }
        else
        {
            this._player.Attributes[Stats.MovementSpeedFactor] = value;
        }

        await this.WalkAsync(100, 101).ConfigureAwait(false);
        Assert.That(() => this._plugIn.Steps.ToArray(), Is.EqualTo(new[] { $"100-101 {delay}" }).After(2000, 5));
    }

    /// <summary>Whoever is between two places doesn't go on.</summary>
    [Test]
    public async Task TeleportingAsync()
    {
        typeof(Player).GetProperty(nameof(Player.IsTeleporting))!.SetValue(this._player, true);
        await this.WalkAsync(100, 108).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((this._player.IsWalking, (int)this._player.Position.X), Is.EqualTo((false, 100)));
    }

    /// <summary>Whoever comes near by walking is seen, but not as somebody new in the world. Whoever walks away is gone.</summary>
    [Test]
    public async Task WalksIntoViewAsync()
    {
        await this._player.MoveAsync(new(128, 100)).ConfigureAwait(false);
        this._otherViews.TakeLog();
        this._otherViews.Spawned.Clear();
        await this.WalkBackAsync(128, 118).ConfigureAwait(false);
        Assert.That(() => this._otherViews.TakeLog(), Does.Contain("other here").After(2000, 5));
        Assert.That(this._otherViews.Spawned, Is.EqualTo(new[] { false }));
        await this.PassStepsAsync(12).ConfigureAwait(false);
        this._otherViews.TakeLog();
        await this.WalkAsync(118, 128).ConfigureAwait(false);
        await this.PassStepsAsync(12).ConfigureAwait(false);
        Assert.That(this._otherViews.TakeLog(), Does.Contain("1 gone"));
    }

    /// <summary>After a warp or a refused walk, small corrections are free again.</summary>
    /// <param name="isWarp">Whether it's a warp.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ForgetsCorrectionsAsync(bool isWarp)
    {
        for (var x = 101; x < 105; x++)
        {
            if (x == 104 && isWarp)
            {
                await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 103, 100, 103, 100)).ConfigureAwait(false);
                await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
            else if (x == 104)
            {
                await this.WalkAsync(120, 121).ConfigureAwait(false);
            }

            await this.WalkAsync(x, 108).ConfigureAwait(false);
            await this._player.StopWalkAtAsync(new((byte)x, 100)).ConfigureAwait(false);
        }

        Assert.That(this._plugIn.Steps.Count(x => x.StartsWith("103-104", StringComparison.Ordinal)), Is.Zero);
    }

    /// <summary>If the map changed while the walk was checked, the client is put back when it arrives.</summary>
    /// <param name="arrives">Whether it even arrives during the check.</param>
    [Test]
    public async Task ResynchronizesAfterAWarpDuringTheCheckAsync([Values] bool arrives)
    {
        this._plugIn.OnValidate = async () =>
        {
            await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
            if (arrives)
            {
                await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        };
        await this.WalkAsync(100, 105).ConfigureAwait(false);
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Does.Contain("me Instant 20/20"));
        Assert.That(this._plugIn.Resets, Is.Zero);
    }

    /// <summary>A walk with too many steps is refused.</summary>
    [Test]
    public async Task TooManyStepsAsync()
    {
        await this.WalkAsync(100, 117).ConfigureAwait(false);
        this.ExpectRejected();
    }

    /// <summary>A plug-in which fails doesn't stop the walk before it began.</summary>
    [Test]
    public async Task FailingStepPlugInAsync()
    {
        this._plugIn.OnStep = step => throw new InvalidOperationException();
        await this.WalkAsync(105, 106).ConfigureAwait(false);
        this.ExpectPosition(106);
        await this.PassStepsAsync(1).ConfigureAwait(false);
        Assert.That(this._player.IsWalking, Is.False);
    }

    /// <summary>Before the player is in the world, there is nothing to move.</summary>
    [Test]
    public async Task MovesBeforeTheWorldAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        await player.MoveByClientRequestAsync(new(1, 1)).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);
    }

    /// <summary>A dead player doesn't go on.</summary>
    [Test]
    public async Task DeadAsync()
    {
        await this.WalkAsync(100, 108).ConfigureAwait(false);
        this.ExpectPosition(101);
        this._player.Attributes![Stats.CurrentHealth] = 0;
        this._world.Clock.Advance(StepDelay + 1);
        Assert.That(() => this._player.IsWalking, Is.False.After(2000, 5));
        Assert.That((int)this._player.Position.X, Is.EqualTo(101));
    }

    private static WalkingStep[] Steps(params Point[] points) => [.. points.Zip(points.Skip(1), (from, to) => new WalkingStep(from, to, from.GetDirectionTo(to)))];

    private ValueTask WalkAsync(int from, int to)
        => this._player.WalkToAsync(new((byte)to, 100), Steps([.. Enumerable.Range(from, to - from + 1).Select(x => new Point((byte)x, 100))]));

    private ValueTask WalkBackAsync(int from, int to)
        => this._player.WalkToAsync(new((byte)to, 100), Steps([.. Enumerable.Range(to, from - to + 1).Reverse().Select(x => new Point((byte)x, 100))]));

    private async Task PassStepsAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Delay(15).ConfigureAwait(false);
            this._world.Clock.Advance(StepDelay + 1);
        }

        await Task.Delay(15).ConfigureAwait(false);
    }

    private void ExpectPosition(int x) => Assert.That(() => (int)this._player.Position.X, Is.EqualTo(x).After(2000, 5));

    private void ExpectRejected(int x = 100)
    {
        Assert.That((this._player.IsWalking, (int)this._player.Position.X, this._plugIn.Resets), Is.EqualTo((false, x, 1)));
        Assert.That(this._views.TakeLog(), Is.EqualTo(new[] { $"me Instant {x}/100" }));
    }

    [Guid("3E3B1C8E-6C0B-4B0C-9A4B-6B7C0F6E2D11")]
    private sealed class WalkPlugIn : IWalkStepPlugIn, IWalkRequestValidationPlugIn, IMovementStateResetPlugIn
    {
        public List<string> Steps { get; } = [];

        public int Resets { get; private set; }

        public bool Refuses { get; set; }

        public Func<ValueTask>? OnValidate { get; set; }

        public Action<WalkingStep>? OnStep { get; set; }

        public void WalkStepPerformed(Player player, WalkingStep step, TimeSpan stepDelay)
        {
            this.Steps.Add(FormattableString.Invariant($"{step.From.X}-{step.To.X} {(int)stepDelay.TotalMilliseconds}"));
            this.OnStep?.Invoke(step);
        }

        public ValueTask ValidateWalkRequestAsync(Player player, Point target, ReadOnlyMemory<WalkingStep> steps, CancelEventArgs args)
        {
            args.Cancel = this.Refuses;
            return this.OnValidate?.Invoke() ?? default;
        }

        public ValueTask ResetMovementStateAsync(Player player)
        {
            this.Resets++;
            return default;
        }
    }
}
