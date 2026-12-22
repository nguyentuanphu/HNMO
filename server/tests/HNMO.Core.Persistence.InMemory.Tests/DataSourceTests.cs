// <copyright file="DataSourceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.Collections;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests the data sources (section 4.2, DSB-01 and DSB-02).</summary>
[TestFixture]
internal class DataSourceTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _first = null!;
    private GameConfiguration _second = null!;
    private Source _source = null!;

    /// <summary>Creates two configurations.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        using var context = this._provider.CreateNewContext();
        this._first = context.CreateNew<GameConfiguration>();
        this._second = context.CreateNew<GameConfiguration>();
        this._source = new Source(this._provider);
    }

    /// <summary>Removes the source.</summary>
    [TearDown]
    public void TearDown() => this._source.Dispose();

    /// <summary>DSB-01: after an error, the next one gets a new context.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Dsb01ErrorsLeaveNothingBehindAsync()
    {
        var missing = Guid.NewGuid();
        var error = Assert.ThrowsAsync<OwnerNotFoundException>(async () => await this._source.GetOwnerAsync(missing).ConfigureAwait(false))!;
        Assert.That((error.Message, error.OwnerType, error.OwnerId), Is.EqualTo(("Owner not found", typeof(GameConfiguration), missing)));
        Assert.That(this._source.Contexts.Single().IsDisposed, Is.True);

        this._source.LoadError = new InvalidOperationException("broken");
        Assert.That(async () => await this._source.GetOwnerAsync(this._first.GetId()).ConfigureAwait(false), Throws.InvalidOperationException.With.Message.EqualTo("broken"));
        Assert.That(this._source.Contexts[1].IsDisposed, Is.True);

        this._source.LoadError = null;
        Assert.That(await this._source.GetOwnerAsync(this._first.GetId()).ConfigureAwait(false), Is.SameAs(this._first));
        Assert.That(this._source.Contexts, Has.Count.EqualTo(3));
        Assert.That(this._source.Contexts[2].IsDisposed, Is.False);
    }

    /// <summary>An owner who isn't valid is an error like the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvalidOwnerIsNotKeptAsync()
    {
        this._source.ValidationError = new InvalidOperationException("invalid");
        Assert.That(async () => await this._source.GetOwnerAsync().ConfigureAwait(false), Throws.InvalidOperationException.With.Message.EqualTo("invalid"));
        Assert.That(this._source.Contexts.Single().IsDisposed, Is.True);
        Assert.That(this._source.IsSupporting(typeof(ItemDefinition)), Is.False);
        this._source.ValidationError = null;
        Assert.That(await this._source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(this._first));
    }

    /// <summary>The owner is loaded once, and the empty identifier takes the one which is there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnerIsKeptAsync()
    {
        Assert.That(await this._source.GetOwnerAsync(this._second.GetId()).ConfigureAwait(false), Is.SameAs(this._second));
        Assert.That(await this._source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(this._second));
        Assert.That(await this._source.GetOwnerAsync(this._second.GetId()).ConfigureAwait(false), Is.SameAs(this._second));
        Assert.That(await this._source.GetContextAsync().ConfigureAwait(false), Is.SameAs(this._source.Contexts.Single()));

        Assert.That(await this._source.GetOwnerAsync(this._first.GetId()).ConfigureAwait(false), Is.SameAs(this._first));
        Assert.That(this._source.Contexts.Select(x => x.IsDisposed), Is.EqualTo(new[] { true, false }));
    }

    /// <summary>The context loads the owner if there is none yet.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContextLoadsTheOwnerAsync()
    {
        var context = await this._source.GetContextAsync().ConfigureAwait(false);
        Assert.That(context, Is.SameAs(this._source.Contexts.Single()));
        Assert.That(await this._source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(this._first));
        Assert.That(this._source.Contexts, Has.Count.EqualTo(1));
    }

    /// <summary>DSB-02: without changes, there is nothing to discard, except if it is forced.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Dsb02DiscardLooksAtTheChangesAsync()
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        var context = this._source.Contexts.Single();
        await this._source.DiscardChangesAsync().ConfigureAwait(false);
        Assert.That((context.IsDisposed, this._source.IsSupporting(typeof(ItemDefinition))), Is.EqualTo((false, true)));
        context.IsDirty = true;
        await this._source.DiscardChangesAsync().ConfigureAwait(false);
        Assert.That((context.IsDisposed, this._source.IsSupporting(typeof(ItemDefinition))), Is.EqualTo((true, false)));

        await this._source.GetOwnerAsync().ConfigureAwait(false);
        await this._source.ForceDiscardChangesAsync().ConfigureAwait(false);
        Assert.That((this._source.Contexts[1].IsDisposed, this._source.IsSupporting(typeof(ItemDefinition))), Is.EqualTo((true, false)));
        await this._source.ForceDiscardChangesAsync().ConfigureAwait(false);
    }

    /// <summary>An invalid source is loaded again, but not before its changes are saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvalidationWaitsForTheChangesAsync()
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        await this._source.InvalidateAsync().ConfigureAwait(false);
        Assert.That(this._source.Contexts.Single().IsDisposed, Is.True);

        await this._source.GetOwnerAsync().ConfigureAwait(false);
        var context = this._source.Contexts[1];
        context.IsDirty = true;
        await this._source.InvalidateAsync().ConfigureAwait(false);
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That((context.IsDisposed, this._source.Contexts.Count), Is.EqualTo((false, 2)));

        context.IsDirty = false;
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That((context.IsDisposed, this._source.Contexts.Count), Is.EqualTo((true, 3)));
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(this._source.Contexts, Has.Count.EqualTo(3), "It is valid again.");
    }

    /// <summary>The objects are found by their type and identifier.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ObjectsAreFoundAsync()
    {
        var item = new BasicModel.ItemDefinition { Id = Guid.NewGuid() };
        var skill = new BasicModel.Skill { Id = Guid.NewGuid() };
        this._first.Items.Add(item);
        this._first.Skills.Add(skill);
        Assert.That(this._source.Get(item.Id), Is.Null, "Nothing is loaded yet.");
        Assert.That(this._source.GetAll<ItemDefinition>(), Is.Empty);

        await this._source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(this._source.Get(item.Id), Is.SameAs(item));
        Assert.That(this._source.Get(this._first.GetId()), Is.SameAs(this._first));
        Assert.That(this._source.Get(skill.Id), Is.Null, "The source doesn't have this type.");
        Assert.That(this._source.GetAll<ItemDefinition>(), Is.EqualTo(new[] { item }));
        Assert.That(this._source.GetAll(typeof(BasicModel.ItemDefinition)), Is.EqualTo(new[] { item }));
        Assert.That(this._source.GetAll(typeof(Skill)), Is.Empty);
    }

    /// <summary>Several at the same time load the owner once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnerIsLoadedOnceAsync()
    {
        this._source.Delay = TimeSpan.FromMilliseconds(20);
        var owners = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(async () => await this._source.GetOwnerAsync().ConfigureAwait(false)))).ConfigureAwait(false);
        Assert.That(owners, Is.All.SameAs(this._first));
        Assert.That(this._source.Contexts, Has.Count.EqualTo(1));
    }

    /// <summary>These wait while the source is locked (section 4.2), here by a check for changes.</summary>
    /// <param name="name">The name of the method.</param>
    /// <returns>The task.</returns>
    [TestCase(nameof(IDataSource.GetOwnerAsync))]
    [TestCase(nameof(IDataSource.Get))]
    [TestCase(nameof(IDataSource.DiscardChangesAsync))]
    [TestCase(nameof(IDataSource.ForceDiscardChangesAsync))]
    [TestCase(nameof(IDataSource.InvalidateAsync))]
    public async Task OthersWaitForTheLockAsync(string name)
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        using var hold = this.HoldLock(out var holder);
        var waiting = Task.Run(async () =>
        {
            switch (name)
            {
                case nameof(IDataSource.GetOwnerAsync): await this._source.GetOwnerAsync().ConfigureAwait(false); break;
                case nameof(IDataSource.Get): this._source.Get(Guid.NewGuid()); break;
                case nameof(IDataSource.DiscardChangesAsync): await this._source.DiscardChangesAsync().ConfigureAwait(false); break;
                case nameof(IDataSource.ForceDiscardChangesAsync): await this._source.ForceDiscardChangesAsync().ConfigureAwait(false); break;
                default: await this._source.InvalidateAsync().ConfigureAwait(false); break;
            }
        });
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(waiting.IsCompleted, Is.False);
        hold.Set();
        await Task.WhenAll(waiting, holder).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>These don't wait for the lock (section 4.2).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SomeDoNotWaitForTheLockAsync()
    {
        this._first.Items.Add(new BasicModel.ItemDefinition { Id = Guid.NewGuid() });
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        var context = this._source.Contexts.Single();
        using var hold = this.HoldLock(out var holder);
        await Task.Run(async () =>
        {
            Assert.That(await this._source.GetContextAsync().ConfigureAwait(false), Is.SameAs(context));
            Assert.That(this._source.GetAll<ItemDefinition>(), Has.Exactly(1).Items);
            this._source.Dispose();
        }).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(context.IsDisposed, Is.True);
        hold.Set();
        await holder.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>A disposed source is empty. It loads the owner again if somebody asks for it (section 4.2).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisposedSourceIsEmptyAsync()
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        this._source.Dispose();
        Assert.That((this._source.Contexts.Single().IsDisposed, this._source.IsSupporting(typeof(ItemDefinition))), Is.EqualTo((true, false)));
        Assert.That(await this._source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(this._first));
    }

    /// <summary>A cancelled load leaves nothing behind either.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoadCanBeCancelledAsync()
    {
        this._source.Delay = TimeSpan.FromSeconds(20);
        foreach (var id in new[] { Guid.Empty, this._first.GetId() })
        {
            using var cancellation = new CancellationTokenSource();
            var loading = this._source.GetOwnerAsync(id, cancellation.Token).AsTask();
            await cancellation.CancelAsync().ConfigureAwait(false);
            Assert.That(async () => await loading.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        }

        Assert.That(this._source.Contexts.All(x => x.IsDisposed), Is.True);
        this._source.Delay = TimeSpan.Zero;
        Assert.That(await this._source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(this._first));
    }

    /// <summary>A forced discard also drops changes. Another discard without changes doesn't make the source invalid.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangesAreDroppedByForceAsync()
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        await this._source.DiscardChangesAsync().ConfigureAwait(false);
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(this._source.Contexts, Has.Count.EqualTo(1));
        this._source.Contexts[0].IsDirty = true;
        await this._source.ForceDiscardChangesAsync().ConfigureAwait(false);
        Assert.That(this._source.Contexts[0].IsDisposed, Is.True);
    }

    /// <summary>Another owner takes the place of the one before, also when that one has changes.</summary>
    /// <remarks>Unconfirmed: the spec doesn't mention the changes here.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherOwnerDropsTheChangesAsync()
    {
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        this._source.Contexts[0].IsDirty = true;
        Assert.That(await ((IDataSource)this._source).GetOwnerAsync(this._second.GetId()).ConfigureAwait(false), Is.SameAs(this._second));
        Assert.That(this._source.Contexts.Select(x => x.IsDisposed), Is.EqualTo(new[] { true, false }));
    }

    /// <summary>The configuration has all of its objects, and too many conditions of a quest are only a warning.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConfigurationIsLoadedWithWarningsAsync()
    {
        var skill = new BasicModel.Skill { Id = Guid.NewGuid() };
        this._first.Skills.Add(skill);
        var quest = new BasicModel.QuestDefinition { Id = Guid.NewGuid(), Name = "Long", Group = 2, Number = 7 };
        for (var i = 0; i < 6; i++)
        {
            quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Id = Guid.NewGuid() });
        }

        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid() };
        monster.Quests.Add(quest);
        monster.Quests.Add(new BasicModel.QuestDefinition { Id = Guid.NewGuid() });
        this._first.Monsters.Add(monster);
        var logger = new Logger();
        using var source = new GameConfigurationDataSource(logger, this._provider);
        Assert.That(await source.GetOwnerAsync(this._first.GetId()).ConfigureAwait(false), Is.SameAs(this._first));
        Assert.That(source.Get(skill.Id), Is.SameAs(skill));
        Assert.That(logger.Warnings.Single(), Does.Contain("'Long' (2, 7)").And.Contain("6 conditions and 0 rewards"));
        Assert.That(await source.GetContextAsync().ConfigureAwait(false), Is.InstanceOf<IConfigurationContext>());
    }

    private ManualResetEventSlim HoldLock(out Task holder)
    {
        var isHeld = new ManualResetEventSlim();
        var mayEnd = new ManualResetEventSlim();
        this._source.Contexts.Last().CheckingChanges = () =>
        {
            isHeld.Set();
            mayEnd.Wait(TimeSpan.FromSeconds(30));
        };
        holder = Task.Run(async () => await this._source.DiscardChangesAsync().ConfigureAwait(false));
        Assert.That(isHeld.Wait(TimeSpan.FromSeconds(10)), Is.True, "The source asks for changes while it is locked.");
        this._source.Contexts.Last().CheckingChanges = null;
        return mayEnd;
    }

    private sealed class Logger : ILogger<GameConfigurationDataSource>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Assert.That(logLevel, Is.EqualTo(LogLevel.Warning));
            this.Warnings.Add(formatter(state, exception));
        }
    }

    private sealed class Source(InMemoryPersistenceContextProvider provider) : DataSourceBase<GameConfiguration>(NullLogger.Instance, provider)
    {
        public List<Context> Contexts { get; } = [];

        public Exception? LoadError { get; set; }

        public Exception? ValidationError { get; set; }

        public TimeSpan Delay { get; set; }

        protected override IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> TypeToEnumerables { get; } = new Dictionary<Type, Func<GameConfiguration, IEnumerable>>
        {
            [typeof(GameConfiguration)] = x => new[] { x },
            [typeof(ItemDefinition)] = x => x.Items,
        };

        protected override IContext CreateNewContext()
        {
            var context = new Context((InMemoryRepositoryProvider)this.ContextProvider.RepositoryProvider, this);
            this.Contexts.Add(context);
            return context;
        }

        protected override void ValidateOwner(GameConfiguration owner)
        {
            if (this.ValidationError is { } error)
            {
                throw error;
            }
        }
    }

    private sealed class Context(InMemoryRepositoryProvider provider, Source source) : InMemoryContext(provider), IContext
    {
        public bool IsDirty { get; set; }

        public bool IsDisposed { get; private set; }

        public Action? CheckingChanges { get; set; }

        bool IContext.HasChanges
        {
            get
            {
                this.CheckingChanges?.Invoke();
                return this.IsDirty;
            }
        }

        async ValueTask<T?> IContext.GetByIdAsync<T>(Guid id, CancellationToken cancellationToken)
            where T : class
        {
            if (source.LoadError is { } error)
            {
                throw error;
            }

            await Task.Delay(source.Delay, cancellationToken).ConfigureAwait(false);
            return await this.GetByIdAsync<T>(id, cancellationToken).ConfigureAwait(false);
        }

        async ValueTask<IEnumerable<T>> IContext.GetAsync<T>(CancellationToken cancellationToken)
        {
            await Task.Delay(source.Delay, cancellationToken).ConfigureAwait(false);
            return await this.GetAsync<T>(cancellationToken).ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            this.IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
