// <copyright file="WalkerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Pathfinding;

/// <summary>
/// Tests when the steps of a walk happen, and what ends a walk.
/// </summary>
[TestFixture]
internal class WalkerTests
{
    private static readonly Point NoTarget = default;

    [Test]
    public void EachStepTakesEffectBeforeItsDelay()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        var announced = new List<Point>();
        subject.Performed = () => announced.Add(subject.Position);
        Walk(walker, 10, 3);
        Assert.That(announced, Is.EqualTo(new[] { new Point(11, 10) }), "The position changes before the step is announced");

        clock.Advance(399);
        Assert.That(subject.Position.X, Is.EqualTo(11));
        clock.Advance(1);
        Assert.That(subject.Position.X, Is.EqualTo(12));
        clock.Advance(400);
        Assert.That(subject.Position.X, Is.EqualTo(13));
        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 400, 400 }));
    }

    [Test]
    public void WalkEndsAfterTheDelayOfItsLastStep()
    {
        var (walker, _, clock) = Create(isPaced: false);
        Walk(walker, 10, 1);
        clock.Advance(399);
        Assert.That(walker.IsWalking, Is.True);
        Assert.That(walker.WalkTarget, Is.EqualTo(new Point(11, 10)));

        clock.Advance(1);
        Assert.That(walker.IsWalking, Is.False);
        Assert.That(walker.WalkTarget, Is.EqualTo(NoTarget));
        Assert.That(walker.Steps, Is.Empty);
        Assert.That(clock.RunningDelays, Is.Zero);
    }

    /// <summary>A walk to the default point can't be told apart from no walk, but its steps happen.</summary>
    [Test]
    public void WalkToTheDefaultPointDoesNotCountAsWalking()
    {
        var (walker, subject, _) = Create(isPaced: false);
        walker.Start(walker.Prepare(NoTarget, new[] { new WalkingStep(new(1, 0), NoTarget, Direction.NorthWest) }));

        Assert.That(walker.IsWalking, Is.False);
        Assert.That(walker.Steps, Has.Count.EqualTo(1));
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
    }

    [Test]
    public void SpeedCountsAtTheMomentOfTheStep()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        subject.StepDelay = 100;
        clock.Advance(399);
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
        clock.Advance(1);
        clock.Advance(100);

        Assert.That(subject.Taken, Has.Count.EqualTo(3));
        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 100, 100 }));
    }

    /// <summary>A late timer shortens the next wait, or drops it; the wait after a shortened one is longer again.</summary>
    [Test]
    public void LateTimersAreMadeUpFor()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 6);
        clock.Advance(410);
        Assert.That(clock.Delays[^1], Is.EqualTo(390));
        clock.Advance(390);
        Assert.That(clock.Delays[^1], Is.EqualTo(410));
        clock.Advance(910);
        Assert.That(subject.Taken, Has.Count.EqualTo(5), "Two steps at once: 510 ms late, so 110 ms remain to make up for");
        Assert.That(clock.Delays[^1], Is.EqualTo(290));
    }

    [Test]
    public void SlowObserversCountAsPartOfTheDelay()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        subject.Performed = () => clock.Advance(50);
        Walk(walker, 10, 2);
        clock.Advance(400);

        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 350 }));
    }

    [Test]
    public void FirstStepOfAPacedWalkKeepsItsDistanceToTheLastStep()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        Walk(walker, 10, 3);
        Assert.That(subject.Taken, Has.Count.EqualTo(1), "The very first step is immediate");

        clock.Advance(100);
        walker.Stop();
        subject.StepDelay = 250;
        Walk(walker, 50, 2);
        Assert.That(clock.Delays[^1], Is.EqualTo(150), "The delay of the new step counts, not that of the last one");
        clock.Advance(149);
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
        clock.Advance(1);
        Assert.That(subject.Position, Is.EqualTo(new Point(51, 10)));
    }

    [TestCase(true, 400, 2)]
    [TestCase(true, 399, 1)]
    [TestCase(false, 0, 2)]
    public void FirstStepIsImmediateWithoutPaceOrAfterTheDelay(bool isPaced, int pause, int expectedSteps)
    {
        var (walker, subject, clock) = Create(isPaced);
        Walk(walker, 10, 1);
        walker.Stop();
        clock.Advance(pause);
        Walk(walker, 20, 1);

        Assert.That(subject.Taken, Has.Count.EqualTo(expectedSteps));
    }

    /// <summary>Whatever is started and stopped, the pace of the steps stays the same.</summary>
    [Test]
    public void PacedStepsNeverComeTooEarly()
    {
        var input = new Random(21);
        var (walker, subject, clock) = Create(isPaced: true);
        var times = new List<DateTime>();
        subject.Performed = () => times.Add(clock.UtcNow);
        for (var i = 0; i < 3000; i++)
        {
            clock.Advance(input.Next(0, 60));
            switch (input.Next(4))
            {
                case 0:
                    Walk(walker, 10, input.Next(1, 5));
                    break;
                case 1:
                    walker.Stop();
                    break;
            }
        }

        // Within a walk a late timer is made up for; between walks nothing is.
        Assert.That(times, Has.Count.GreaterThan(100));
        Assert.That((times[^1] - times[0]).TotalMilliseconds, Is.GreaterThanOrEqualTo((times.Count - 1) * 340));
    }

    [Test]
    public void NewWalkReplacesTheOldOne()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 5);
        clock.Advance(100);
        Walk(walker, 50, 2);
        Assert.That(subject.Position, Is.EqualTo(new Point(51, 10)));
        Assert.That(clock.RunningDelays, Is.EqualTo(2), "The old wait isn't cut short");

        clock.Advance(300);
        Assert.That(subject.Taken, Has.Count.EqualTo(2), "The old walk woke up and did nothing");
        Assert.That(walker.WalkTarget, Is.EqualTo(new Point(52, 10)));
        clock.Advance(100);
        Assert.That(subject.Position, Is.EqualTo(new Point(52, 10)));
    }

    [Test]
    public void OnlyTheNewestTicketStarts()
    {
        var (walker, subject, _) = Create(isPaced: false);
        var old = walker.Prepare(new(11, 10), Path(10, 1));
        var newest = walker.Prepare(new(51, 10), Path(50, 1));
        walker.Start(old);
        walker.Start(default);
        Assert.That(subject.Taken, Is.Empty);
        Assert.That(walker.IsWalking, Is.True);

        walker.Start(newest);
        walker.Start(newest);
        Assert.That(subject.Taken, Is.EqualTo(Path(50, 1).ToArray()));
    }

    [Test]
    public void StopBeforeTheStartHasNoEffect()
    {
        var (walker, subject, _) = Create(isPaced: false);
        var ticket = walker.Prepare(new(11, 10), Path(10, 1));
        walker.Stop();
        Assert.That(walker.IsWalking, Is.True);
        walker.Start(ticket);

        Assert.That(subject.Taken, Has.Count.EqualTo(1));
    }

    [Test]
    public void StopEndsTheWalkAtOnce()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        walker.Stop();
        Assert.That(walker.IsWalking, Is.False);
        Assert.That(walker.Steps, Is.Empty);
        clock.Advance(5000);

        Assert.That(subject.Taken, Has.Count.EqualTo(1));
    }

    [Test]
    public void StopEndsTheWaitForTheFirstStep()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        Walk(walker, 10, 1);
        clock.Advance(100);
        Walk(walker, 20, 1);
        Assert.That(clock.RunningDelays, Is.EqualTo(2));
        walker.Stop();

        Assert.That(clock.RunningDelays, Is.EqualTo(1));
        Assert.That(subject.Errors, Is.Empty);
    }

    [Test]
    public void TooManyStepsLeaveTheOldWalkAlone()
    {
        var (walker, _, _) = Create(isPaced: false);
        Walk(walker, 10, 16);

        Assert.That(() => walker.Prepare(new(67, 10), Path(50, 17)), Throws.ArgumentException);
        Assert.That(walker.WalkTarget, Is.EqualTo(new Point(26, 10)));
    }

    [Test]
    public void WalkRemembersAllItsStepsWithTheLastOneFirst()
    {
        var (walker, _, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        clock.Advance(400);

        Assert.That(walker.Steps, Is.EqualTo(Path(10, 3).ToArray().Reverse()));
        Assert.That(Enumerable.Range(8, 8).Where(x => walker.IsPointOfWalk(new((byte)x, 10))), Is.EqualTo(new[] { 10, 11, 12, 13 }));
        walker.Stop();
        Assert.That(walker.IsPointOfWalk(new(11, 10)), Is.False);
        Assert.That(walker.IsPointOfWalk(NoTarget), Is.False);
    }

    [Test]
    public void InactiveObjectStopsWithoutAStep()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        subject.IsActive = false;
        Assert.That(walker.IsWalking, Is.True);
        clock.Advance(400);

        Assert.That(subject.Taken, Has.Count.EqualTo(1));
        Assert.That(walker.IsWalking, Is.False);
    }

    [Test]
    public void ErrorEndsTheWalkButKeepsThePosition()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        var error = new InvalidOperationException();
        subject.Performed = () => throw error;
        Walk(walker, 10, 3);

        Assert.That(subject.Errors, Is.EqualTo(new[] { error }));
        Assert.That(subject.Position, Is.EqualTo(new Point(11, 10)));
        Assert.That(walker.IsWalking, Is.False);
        clock.Advance(100);
        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.FromMilliseconds(100)));
    }

    /// <summary>Observers of a step may start another walk. The old one must not end it.</summary>
    /// <param name="fails">Whether the old walk ends by an error.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void OldWalkNeverEndsANewerOne(bool fails)
    {
        var (walker, subject, clock) = Create(isPaced: false);
        subject.Performed = () =>
        {
            subject.Performed = null;
            Walk(walker, 50, 3);
            if (fails)
            {
                throw new InvalidOperationException();
            }
        };
        Walk(walker, 10, 1);
        clock.Advance(400);

        Assert.That(walker.WalkTarget, Is.EqualTo(new Point(53, 10)));
        Assert.That(subject.Position, Is.EqualTo(new Point(52, 10)));
    }

    [Test]
    public void TimeOfTheLastStepIsKept()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Assert.That(walker.TimeSinceLastStep, Is.Null);
        subject.Performed = () => Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.Zero));
        Walk(walker, 10, 1);
        Assert.That(subject.Errors, Is.Empty);
        clock.Advance(150);
        walker.Stop();
        walker.Prepare(new(21, 10), Path(20, 1));

        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.FromMilliseconds(150)));
    }

    [Test]
    public void DisposedWalkerStandsStill()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        walker.Dispose();
        clock.Advance(400);
        var ticket = walker.Prepare(new(21, 10), Path(20, 1));
        walker.Start(ticket);

        Assert.That(ticket, Is.EqualTo(default(WalkTicket)));
        Assert.That(walker.IsWalking, Is.False);
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
    }

    /// <summary>With the real clock and calls from many threads, a stopped walker takes no further step.</summary>
    /// <returns>The task of the test.</returns>
    [Test]
    public async Task NoStepFollowsAStopAsync()
    {
        for (var round = 0; round < 200; round++)
        {
            var subject = new Subject { StepDelay = 0.2 };
            using var walker = new Walker(subject, isPaced: round % 2 == 0);
            var starts = Enumerable.Range(0, 4).Select(i => Task.Run(() => Walk(walker, i * 20, 16)));
            await Task.WhenAll(starts).ConfigureAwait(false);
            walker.Stop();
            var count = subject.Taken.Count;
            await Task.Delay(2).ConfigureAwait(false);

            Assert.That(subject.Taken, Has.Count.EqualTo(count));
            Assert.That(subject.Errors, Is.Empty);
            Assert.That(walker.IsWalking, Is.False);
        }
    }

    private static (Walker Walker, Subject Subject, ManualClock Clock) Create(bool isPaced)
    {
        var subject = new Subject();
        var clock = new ManualClock();
        return (new Walker(subject, isPaced, clock), subject, clock);
    }

    private static void Walk(Walker walker, int startX, int length)
    {
        walker.Start(walker.Prepare(new((byte)(startX + length), 10), Path(startX, length)));
    }

    private static ReadOnlyMemory<WalkingStep> Path(int startX, int length)
    {
        return Enumerable.Range(startX, length).Select(x => new WalkingStep(new((byte)x, 10), new((byte)(x + 1), 10), Direction.SouthEast)).ToArray();
    }

    private sealed class Subject : IWalkerSubject
    {
        public bool IsActive { get; set; } = true;

        public double StepDelay { get; set; } = 400;

        public Point Position { get; private set; }

        public List<WalkingStep> Taken { get; } = [];

        public List<Exception> Errors { get; } = [];

        public Action? Performed { get; set; }

        public void TakeStep(WalkingStep step)
        {
            this.Position = step.To;
            this.Taken.Add(step);
        }

        public TimeSpan GetStepDelay(WalkingStep step) => TimeSpan.FromMilliseconds(this.StepDelay);

        public ValueTask OnStepPerformedAsync(WalkingStep step, TimeSpan delay)
        {
            Assert.That(delay, Is.EqualTo(this.GetStepDelay(step)));
            this.Performed?.Invoke();
            return ValueTask.CompletedTask;
        }

        public void OnWalkFailed(Exception exception) => this.Errors.Add(exception);
    }
}
