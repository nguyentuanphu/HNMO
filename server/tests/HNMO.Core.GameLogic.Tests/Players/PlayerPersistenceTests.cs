// <copyright file="PlayerPersistenceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Tests.Map;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>Tests that changes and saves of a player follow each other.</summary>
[TestFixture]
internal class PlayerPersistenceTests
{
    private readonly TestLogger _logger = new();
    private IPlayerContext _context = null!;
    private PlayerPersistence _persistence = null!;

    /// <summary>Makes a new context.</summary>
    [SetUp]
    public void SetUp()
    {
        this._logger.Errors.Clear();
        this._context = new InMemoryPersistenceContextProvider().CreateNewPlayerContext(new HNMO.Persistence.BasicModel.GameConfiguration());
        this._persistence = new(this._context, this._logger);
    }

    /// <summary>Releases the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>Only one work runs at a time.</summary>
    [Test]
    public async Task OneAtATimeAsync()
    {
        var running = 0;
        var most = 0;
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => this._persistence.RunExclusiveAsync(async () =>
        {
            most = Math.Max(most, ++running);
            await Task.Yield();
            running--;
        }).AsTask()))).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That((running, most), Is.EqualTo((0, 1)));
    }

    /// <summary>Work can contain further work and a save without waiting for itself.</summary>
    [Test]
    public async Task NestedAsync()
    {
        var result = await this._persistence.RunExclusiveAsync(async () =>
        {
            await Task.Yield();
            return await this._persistence.RunExclusiveAsync(() => this._persistence.SaveAsync()).ConfigureAwait(false);
        }).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(result, Is.True);
    }

    /// <summary>A task which was started by some work, but runs on after it, has to wait like others.</summary>
    [Test]
    public async Task StartedInsideAsync()
    {
        var firstEnded = new TaskCompletionSource();
        var otherRuns = new TaskCompletionSource();
        Task? started = null;
        var hasRun = false;
        await this._persistence.RunExclusiveAsync(() =>
        {
            started = Task.Run(async () =>
            {
                await firstEnded.Task.ConfigureAwait(false);
                await this._persistence.RunExclusiveAsync(() =>
                {
                    hasRun = true;
                    return default;
                }).ConfigureAwait(false);
            });
            return default;
        }).ConfigureAwait(false);
        var other = this._persistence.RunExclusiveAsync(() => new ValueTask(otherRuns.Task));
        firstEnded.SetResult();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(hasRun, Is.False);
        otherRuns.SetResult();
        await other.ConfigureAwait(false);
        await started!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(hasRun, Is.True);
    }

    /// <summary>Others wait for work which was started inside and runs on when the outer work has ended.</summary>
    [Test]
    public async Task OutlivesTheOuterWorkAsync()
    {
        var goOn = new TaskCompletionSource();
        Task? started = null;
        await this._persistence.RunExclusiveAsync(() =>
        {
            started = this._persistence.RunExclusiveAsync(() => new ValueTask(goOn.Task)).AsTask();
            return default;
        }).ConfigureAwait(false);
        var other = this._persistence.SaveAsync().AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(other.IsCompleted, Is.False);
        goOn.SetResult();
        await started!.ConfigureAwait(false);
        Assert.That(await other.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
    }

    /// <summary>The result says whether the data was really saved. What wasn't is logged.</summary>
    /// <param name="isSaved">Whether the data can be saved.</param>
    [Test]
    public async Task ResultAsync([Values] bool isSaved)
    {
        var context = DispatchProxy.Create<IPlayerContext, SavingContext>();
        ((SavingContext)(object)context).IsSaved = isSaved;
        using var persistence = new PlayerPersistence(context, this._logger);
        Assert.That(await persistence.SaveAsync().ConfigureAwait(false), Is.EqualTo(isSaved));
        Assert.That(((SavingContext)(object)context).Saves, Is.EqualTo(1));
        Assert.That(this._logger.Errors, Has.Count.EqualTo(isSaved ? 0 : 1));
    }

    /// <summary>After an error, the next one can work.</summary>
    [Test]
    public async Task AfterAnErrorAsync()
    {
        Assert.That(async () => await this._persistence.RunExclusiveAsync(() => throw new InvalidOperationException()).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(await this._persistence.SaveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);
    }

    /// <summary>Once saves are blocked, nothing is saved any more. Only the first caller blocks them.</summary>
    [Test]
    public async Task BlockedAsync()
    {
        Assert.That((this._persistence.TryBlockSaves(), this._persistence.TryBlockSaves()), Is.EqualTo((true, false)));
        Assert.That((this._persistence.SavesDisabled, ((ISaveBlockingContext)this._context).SavesBlocked), Is.EqualTo((true, true)));
        Assert.That(await this._persistence.SaveAsync().ConfigureAwait(false), Is.False);
        Assert.That(this._logger.Errors, Is.Empty);
    }

    /// <summary>A save which fails is logged.</summary>
    [Test]
    public async Task FailedSaveAsync()
    {
        this._persistence.Saving += () => throw new InvalidOperationException();
        Assert.That(await this._persistence.SaveAsync().ConfigureAwait(false), Is.False);
        Assert.That(this._logger.Errors.Single(), Is.TypeOf<InvalidOperationException>());
    }

    /// <summary>A context which only counts the saves.</summary>
    internal class SavingContext : DispatchProxy
    {
        public bool IsSaved { get; set; }

        public int Saves { get; private set; }

        /// <summary>Gets the number of saves at the time when it was disposed.</summary>
        public int? SavesAtTheEnd { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IDisposable.Dispose))
            {
                this.SavesAtTheEnd = this.Saves;
            }

            if (targetMethod?.Name != nameof(IPlayerContext.SaveChangesAsync))
            {
                return null;
            }

            this.Saves++;
            return new ValueTask<bool>(this.IsSaved);
        }
    }

    /// <summary>Gives everybody the same context.</summary>
    internal class OneContextProvider : DispatchProxy
    {
        public IPlayerContext? Context { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => this.Context;
    }
}
