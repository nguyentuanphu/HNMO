// <copyright file="WalkerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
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

    /// <summary>The default point stands for no walk, also when it is the target of one.</summary>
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

    [Test]
    public void SpeedChangeByAnObserverCountsFromTheNextStep()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        subject.Performed = () => subject.StepDelay = 100;
        Walk(walker, 10, 2);
        clock.Advance(400);

        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 100 }));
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
    public void SlowMoveCountsAsPartOfTheDelay()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        subject.Moving = () => clock.Advance(50);
        Walk(walker, 10, 2);
        clock.Advance(400);

        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 350 }));
    }

    [Test]
    public void DelayBeginsWhenTheObserversAreDone()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        var observers = new TaskCompletionSource();
        subject.Observers = observers.Task;
        Walk(walker, 10, 2);
        clock.Advance(1000);
        Assert.That(clock.Delays, Is.Empty);
        Assert.That(walker.IsWalking, Is.True);

        observers.SetResult();
        Assert.That(clock.Delays, Is.EqualTo(new[] { 400 }));
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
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

    [Test]
    public void FirstStepOfAPacedWalkWaitsForItsOwnDelay()
    {
        var (walker, _, clock) = Create(isPaced: true);
        Walk(walker, 10, 1);
        walker.Stop();
        var straight = new WalkingStep(new(20, 10), new(21, 10), Direction.SouthEast);
        var diagonal = new WalkingStep(new(21, 10), new(22, 11), Direction.East);
        walker.Start(walker.Prepare(diagonal.To, new[] { straight, diagonal }));
        Assert.That(clock.Delays[^1], Is.EqualTo(400));

        walker.Start(walker.Prepare(straight.To, new[] { diagonal, straight }));
        Assert.That(clock.Delays[^1], Is.EqualTo(600));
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
        var steps = new List<(DateTime Time, bool IsFirst)>();
        subject.Performed = () => steps.Add((clock.UtcNow, subject.Taken[^1].From.X == 10));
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

        // Timers are up to 59 ms late here. Within a walk that is made up for; between walks it isn't.
        Assert.That(steps, Has.Count.GreaterThan(100));
        foreach (var (step, next) in steps.Zip(steps.Skip(1)))
        {
            Assert.That((next.Time - step.Time).TotalMilliseconds, Is.GreaterThanOrEqualTo(next.IsFirst ? 400 : 341));
        }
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
    public void WaitForTheFirstStepEndsAtOnce()
    {
        Action<Walker>[] endings = [walker => walker.Stop(), walker => walker.Dispose(), walker => walker.Prepare(new(31, 10), Path(30, 1))];
        foreach (var end in endings)
        {
            var (walker, subject, clock) = Create(isPaced: true);
            Walk(walker, 10, 1);
            clock.Advance(100);
            Walk(walker, 20, 1);
            Assert.That(clock.RunningDelays, Is.EqualTo(2));
            end(walker);

            Assert.That(clock.RunningDelays, Is.EqualTo(1), "Only the wait after the step before goes on");
            Assert.That(subject.Taken, Has.Count.EqualTo(1));
            Assert.That(subject.Errors, Is.Empty);
        }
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
    public void InactiveObjectDoesNotBeginToWalk()
    {
        var (walker, subject, _) = Create(isPaced: false);
        subject.IsActive = false;
        Walk(walker, 10, 3);

        Assert.That(subject.Taken, Is.Empty);
        Assert.That(walker.IsWalking, Is.False);
    }

    /// <summary>Whether the object is active is asked before each step. If the answer ends the walk, the step isn't taken.</summary>
    [Test]
    public void QuestionForActivityCanEndTheWalk()
    {
        var (walker, subject, clock) = Create(isPaced: false);
        subject.Asked = walker.Stop;
        Walk(walker, 10, 2);
        Assert.That(subject.Taken, Is.Empty);

        subject.Asked = () =>
        {
            subject.Asked = null;
            Walk(walker, 50, 2);
        };
        Walk(walker, 10, 2);
        clock.Advance(400);
        Assert.That(subject.Taken, Is.EqualTo(Path(50, 2).ToArray()));
    }

    [Test]
    public void ErrorEndsTheWalkButKeepsThePosition()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        var error = new InvalidOperationException();
        subject.Performed = () => throw error;
        subject.Failed = () => Assert.That(walker.IsWalking, Is.False, "The walk ends before its error is reported");
        Walk(walker, 10, 3);

        Assert.That(subject.Errors, Is.EqualTo(new[] { error }));
        Assert.That(subject.Position, Is.EqualTo(new Point(11, 10)));
        Assert.That(walker.IsWalking, Is.False);
        clock.Advance(100);
        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.FromMilliseconds(100)));
    }

    [Test]
    public void LateErrorOfAnObserverIsReported()
    {
        var (walker, subject, _) = Create(isPaced: false);
        var error = new InvalidOperationException();
        var observers = new TaskCompletionSource();
        subject.Observers = observers.Task;
        Walk(walker, 10, 3);
        observers.SetException(error);

        Assert.That(subject.Errors, Is.EqualTo(new[] { error }));
        Assert.That(walker.IsWalking, Is.False);
    }

    /// <summary>Only the end of the walk itself is no error.</summary>
    /// <param name="stops">Whether the walk is stopped before.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void CancellationInsideOfAStepIsAnError(bool stops)
    {
        var (walker, subject, _) = Create(isPaced: false);
        var error = new OperationCanceledException();
        subject.Performed = () =>
        {
            if (stops)
            {
                walker.Stop();
            }

            throw error;
        };
        Walk(walker, 10, 3);

        Assert.That(subject.Errors, Is.EqualTo(new[] { error }));
    }

    [Test]
    public void ErrorOfTheErrorHandlerDoesNotReachTheCaller()
    {
        var (walker, subject, _) = Create(isPaced: false);
        subject.Performed = () => throw new InvalidOperationException();
        subject.Failed = () => throw new InvalidOperationException();
        Assert.That(() => Walk(walker, 10, 3), Throws.Nothing);
        Assert.That(walker.IsWalking, Is.False);

        subject.Performed = null;
        Walk(walker, 50, 1);
        Assert.That(subject.Position, Is.EqualTo(new Point(51, 10)));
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
        subject.Moving = () => clock.Advance(50);
        subject.Performed = () => Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.Zero));
        Walk(walker, 10, 1);
        Assert.That(subject.Errors, Is.Empty);
        clock.Advance(150);
        walker.Stop();
        walker.Prepare(new(21, 10), Path(20, 1));

        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.FromMilliseconds(150)));
    }

    /// <summary>GL-LIFE-023.</summary>
    [Test]
    public void LateTimerAndEarlyNewWalkKeepTheDistanceOfSteps()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        Walk(walker, 10, 3);
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
        clock.Advance(430);
        clock.Advance(150);
        Walk(walker, 30, 1);
        Assert.That(clock.Delays, Is.EqualTo(new[] { 400, 370, 250 }));

        (walker, subject, clock) = Create(isPaced: false);
        Walk(walker, 10, 3);
        clock.Advance(150);
        Walk(walker, 30, 1);
        Assert.That(subject.Position.X, Is.EqualTo(31));
    }

    /// <summary>GL-LIFE-024, with <see cref="TooManyStepsLeaveTheOldWalkAlone"/> and <see cref="DisposedWalkerStandsStill"/>.</summary>
    [Test]
    public void StepsOfTheWalkAreGoneAtItsEnd()
    {
        var (walker, _, clock) = Create(isPaced: false);
        Walk(walker, 10, 2);
        Assert.That((walker.IsWalking, walker.WalkTarget), Is.EqualTo((true, new Point(12, 10))));
        Assert.That(walker.Steps.Select(step => step.To), Is.EqualTo(new Point[] { new(12, 10), new(11, 10) }));

        clock.Advance(400);
        clock.Advance(400);
        Assert.That((walker.IsWalking, walker.WalkTarget), Is.EqualTo((false, new Point(0, 0))));
    }

    /// <summary>GL-LIFE-025.</summary>
    [Test]
    public void InactiveObjectAnnouncesNoStepAndKeepsTheTimeOfTheLastOne()
    {
        var (walker, subject, clock) = Create(isPaced: true);
        var announced = 0;
        subject.Performed = () => announced++;
        Walk(walker, 10, 3);
        subject.IsActive = false;
        clock.Advance(400);
        walker.Stop();

        Assert.That((announced, walker.IsWalking), Is.EqualTo((1, false)));
        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(TimeSpan.FromMilliseconds(400)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FailedStepCountsOnlyWhenThePositionHasChanged(bool failsBefore)
    {
        var (walker, subject, _) = Create(isPaced: true);
        Action fail = () => throw new InvalidOperationException();
        subject.Moving = failsBefore ? fail : null;
        subject.Performed = failsBefore ? null : fail;
        Walk(walker, 10, 2);

        Assert.That(subject.Errors, Has.Count.EqualTo(1));
        Assert.That(walker.TimeSinceLastStep, Is.EqualTo(failsBefore ? null : (TimeSpan?)TimeSpan.Zero));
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
        Assert.That(walker.Prepare(new(67, 10), Path(50, 17)), Is.EqualTo(default(WalkTicket)), "Even with too many steps");
        Assert.That(walker.IsWalking, Is.False);
        Assert.That(subject.Taken, Has.Count.EqualTo(1));
    }

    /// <summary>With the real clock and calls from many threads, a stopped walker takes no further step.</summary>
    /// <returns>The task of the test.</returns>
    [Test]
    public async Task NoStepFollowsAStopAsync()
    {
        // Rounds in which the walk was over before the stop prove nothing, so they don't count.
        var interrupted = 0;
        for (var round = 0; round < 5000 && interrupted < 200; round++)
        {
            var subject = new Subject { StepDelay = 2 };
            using var walker = new Walker(subject, isPaced: round % 2 == 0);
            var starts = Enumerable.Range(0, 4).Select(i => Task.Run(() => Walk(walker, i * 20, 16)));
            await Task.WhenAll(starts).ConfigureAwait(false);
            var target = walker.WalkTarget;
            walker.Stop();
            var count = subject.Taken.Count;
            interrupted += target != NoTarget && subject.Position != target ? 1 : 0;
            await Task.Delay(5).ConfigureAwait(false);

            Assert.That(subject.Taken, Has.Count.EqualTo(count));
            Assert.That(subject.Errors, Is.Empty);
            Assert.That(walker.IsWalking, Is.False);
        }

        Assert.That(interrupted, Is.EqualTo(200));
    }

    /// <summary>A stop from another thread returns after the running step, not in the middle of it.</summary>
    /// <returns>The task of the test.</returns>
    [Test]
    public async Task StopWaitsForTheRunningStepAsync()
    {
        var (walker, subject, _) = Create(isPaced: false);
        using var isMoving = new ManualResetEventSlim();
        using var isStopped = new ManualResetEventSlim();
        subject.Moving = () =>
        {
            isMoving.Set();
            isStopped.Wait(300);
        };
        var stop = Task.Run(() =>
        {
            isMoving.Wait();
            walker.Stop();
            var count = subject.Taken.Count;
            isStopped.Set();
            return count;
        });
        Walk(walker, 10, 3);

        Assert.That(await stop.ConfigureAwait(false), Is.EqualTo(1), "The step was done when the stop returned");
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
        private bool _isActive = true;

        public bool IsActive
        {
            get
            {
                this.Asked?.Invoke();
                return this._isActive;
            }

            set => this._isActive = value;
        }

        /// <summary>Gets or sets the time of a straight step in milliseconds. A diagonal one takes half as much again.</summary>
        public double StepDelay { get; set; } = 400;

        public Point Position { get; private set; }

        public List<WalkingStep> Taken { get; } = [];

        public List<Exception> Errors { get; } = [];

        public Action? Asked { get; set; }

        public Action? Moving { get; set; }

        public Action? Performed { get; set; }

        public Action? Failed { get; set; }

        /// <summary>Gets or sets the task of the observers.</summary>
        public Task Observers { get; set; } = Task.CompletedTask;

        public void TakeStep(WalkingStep step)
        {
            this.Moving?.Invoke();
            this.Position = step.To;
            this.Taken.Add(step);
        }

        public TimeSpan GetStepDelay(WalkingStep step)
        {
            return TimeSpan.FromMilliseconds(step.From.X != step.To.X && step.From.Y != step.To.Y ? this.StepDelay * 1.5 : this.StepDelay);
        }

        public ValueTask OnStepPerformedAsync(WalkingStep step, TimeSpan delay)
        {
            Assert.That(delay, Is.EqualTo(this.GetStepDelay(step)));
            this.Performed?.Invoke();
            return new ValueTask(this.Observers);
        }

        public void OnWalkFailed(Exception exception)
        {
            this.Errors.Add(exception);
            this.Failed?.Invoke();
        }
    }
}
