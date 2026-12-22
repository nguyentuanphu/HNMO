// <copyright file="ObservableExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests how something is shown to observers.</summary>
[TestFixture]
internal class ObservableExtensionsTests
{
    private readonly Func<IObjectMovedPlugIn, ValueTask> _show = x => x.ObjectMovedAsync(new TestObserver { Id = 600, Position = new Point(1, 2) }, MoveType.Walk);

    /// <summary>All observers are told; the object itself only if that's wanted.</summary>
    /// <param name="includeThis">Whether the object itself is told.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShowToAllAsync(bool includeThis)
    {
        var (observed, other) = (new TestObserver(), new TestObserver());
        await observed.AddObserverAsync(observed).ConfigureAwait(false);
        await observed.AddObserverAsync(other).ConfigureAwait(false);
        await observed.AddObserverAsync(other).ConfigureAwait(false);
        await observed.ForEachWorldObserverAsync(this._show, includeThis).ConfigureAwait(false);
        Assert.That(other.TakeLog(), Is.EqualTo(new[] { "moved 600 Walk 1/2" }));
        Assert.That(observed.TakeLog(), Has.Length.EqualTo(includeThis ? 1 : 0));
        await observed.RemoveObserverAsync(other).ConfigureAwait(false);
        await observed.ForEachWorldObserverAsync(this._show, false).ConfigureAwait(false);
        Assert.That(other.TakeLog(), Is.Empty);
    }

    /// <summary>One failing client doesn't keep the others from being told.</summary>
    [Test]
    public async Task ErrorsComeAfterAllWereToldAsync()
    {
        var (observed, other) = (new TestObserver { BeforeView = () => throw new InvalidOperationException("no connection") }, new TestObserver());
        await observed.AddObserverAsync(observed).ConfigureAwait(false);
        await observed.AddObserverAsync(other).ConfigureAwait(false);
        Assert.That(async () => await observed.ForEachWorldObserverAsync(this._show, true).ConfigureAwait(false), Throws.InstanceOf<AggregateException>());
        Assert.That(other.TakeLog(), Has.Length.EqualTo(1));
    }

    /// <summary>An observer with a log gets the error there, and the game goes on.</summary>
    [Test]
    public async Task ErrorsAreLoggedAsync()
    {
        var observer = new LoggingObserver();
        await observer.InvokeViewPlugInAsync(this._show).ConfigureAwait(false);
        Assert.That(observer.Errors.Single(), Is.InstanceOf<NotSupportedException>());
    }

    /// <summary>An observer with a log whose views fail.</summary>
    private sealed class LoggingObserver : IWorldObserver, ILoggerOwner, ILogger, HNMO.Core.PlugIns.ICustomPlugInContainer<IViewPlugIn>
    {
        public List<Exception?> Errors { get; } = [];

        public HNMO.Core.PlugIns.ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this;

        public ILogger Logger => this;

        public T GetPlugIn<T>()
            where T : class, IViewPlugIn => throw new NotSupportedException();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Errors.Add(exception);
    }
}
