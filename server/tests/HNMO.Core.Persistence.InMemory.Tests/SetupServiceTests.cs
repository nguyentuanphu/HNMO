// <copyright file="SetupServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Tests the setup of the database (section 4.4).</summary>
[TestFixture]
internal class SetupServiceTests
{
    private readonly List<string> _log = [];
    private Provider _provider = null!;
    private SetupService _service = null!;

    /// <summary>Creates the service.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log.Clear();
        this._provider = new Provider(this._log);
        this._service = new SetupService(this._provider);
        this._service.DatabaseInitializing += (_, _) => this._log.Add("initializing");
        foreach (var (name, delay) in new[] { ("first", 30), ("second", 0) })
        {
            this._service.DatabaseInitialized += async () =>
            {
                this._log.Add(name + " starts");
                await Task.Delay(delay).ConfigureAwait(false);
                this._log.Add(name + " ends");
            };
        }
    }

    /// <summary>The steps have their order, and one subscriber waits for the other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseIsCreatedStepByStepAsync()
    {
        await this._service.CreateDatabaseAsync(() => this.AddAsync("init")).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "initializing", "recreate", "init", "free", "first starts", "first ends", "second starts", "second ends" }));
    }

    /// <summary>The database is free again after an error, but nobody hears that it's ready.</summary>
    [Test]
    public void DatabaseIsFreeAfterAnError()
    {
        Assert.That(async () => await this._service.CreateDatabaseAsync(() => throw new NotSupportedException()).ConfigureAwait(false), Throws.TypeOf<NotSupportedException>());
        Assert.That(this._log, Is.EqualTo(new[] { "initializing", "recreate", "free" }));
    }

    /// <summary>After a restore, the cache is emptied before the others hear about it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseIsRestoredStepByStepAsync()
    {
        await this._service.RestoreDatabaseAsync(() => this.AddAsync("restore")).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "initializing", "restore", "reset", "first starts", "first ends", "second starts", "second ends" }));
    }

    /// <summary>The answers of the database are handed on.</summary>
    /// <param name="answer">The answer.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AnswersAreHandedOn(bool answer)
    {
        this._provider.Check = _ => Task.FromResult(answer);
        Assert.That((this._service.CanConnectToDatabase, this._service.IsInstalled, this._service.IsUpdateRequired), Is.EqualTo((answer, answer, !answer)));
        Assert.That(this._log, Is.EqualTo(new[] { "CanConnectToDatabase", "DatabaseExists", "IsDatabaseUpToDate" }), "Each one asks its own question.");
    }

    /// <summary>Each question gets three seconds. Without an answer, the server counts as not installed.</summary>
    /// <remarks>Unconfirmed: that the other two questions end with an error.</remarks>
    [Test]
    public void DatabaseWithoutAnswerIsNotInstalled()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        this._provider.Check = async token =>
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
            return true;
        };
        Assert.That(this._service.IsInstalled, Is.False);
        Assert.That(watch.Elapsed.TotalSeconds, Is.InRange(2.8, 4.8));
        Assert.That(() => this._service.CanConnectToDatabase, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(() => this._service.IsUpdateRequired, Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>The limit also holds for a database which doesn't look at it.</summary>
    [Test]
    public void DatabaseCanNotIgnoreTheLimit()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        this._provider.Check = async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12), CancellationToken.None).ConfigureAwait(false);
            return true;
        };
        Assert.That(this._service.IsInstalled, Is.False);
        Assert.That(watch.Elapsed.TotalSeconds, Is.InRange(2.8, 8));
    }

    /// <summary>The question gets its answer although the thread of the caller waits, and can't go on with something else.</summary>
    [Test]
    public void WaitingThreadDoesNotBlockTheAnswer()
    {
        this._provider.Check = async _ =>
        {
            await Task.Yield();
            return true;
        };
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new BusyContext());
        try
        {
            Assert.That(this._service.IsInstalled, Is.True);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    /// <summary>Nobody has to listen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NobodyHasToListenAsync()
    {
        var service = new SetupService(this._provider);
        await service.CreateDatabaseAsync(() => this.AddAsync("init")).ConfigureAwait(false);
        await service.RestoreDatabaseAsync(() => this.AddAsync("restore")).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "recreate", "init", "free", "restore", "reset" }));
    }

    /// <summary>The error of a listener reaches the caller, and the ones after it aren't called.</summary>
    /// <remarks>Unconfirmed.</remarks>
    [Test]
    public void ErrorOfAListenerIsHandedOn()
    {
        var service = new SetupService(this._provider);
        service.DatabaseInitialized += () => throw new NotSupportedException();
        service.DatabaseInitialized += () => this.AddAsync("second");
        Assert.That(async () => await service.CreateDatabaseAsync(() => Task.CompletedTask).ConfigureAwait(false), Throws.TypeOf<NotSupportedException>());
        Assert.That(this._log, Is.EqualTo(new[] { "recreate", "free" }));
    }

    /// <summary>A restore which failed is handed on at once, and if recovery exists it runs before and after a failure.</summary>
    /// <remarks>Unconfirmed: that the cache isn't emptied then.</remarks>
    [Test]
    public async Task FailedRestoreIsHandedOnAsync()
    {
        Assert.That(async () => await this._service.RestoreDatabaseAsync(() => throw new NotSupportedException()).ConfigureAwait(false), Throws.TypeOf<NotSupportedException>());
        Assert.That(this._log, Is.EqualTo(new[] { "initializing" }));

        var recoveryLog = new List<string>();
        var recovering = new RecoveringProvider(recoveryLog);
        var withRecovery = new SetupService(recovering);
        withRecovery.DatabaseInitializing += (_, _) => recoveryLog.Add("initializing");
        withRecovery.DatabaseInitialized += () =>
        {
            recoveryLog.Add("initialized");
            return Task.CompletedTask;
        };

        await withRecovery.RestoreDatabaseAsync(() =>
        {
            recoveryLog.Add("restore");
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        Assert.That(recoveryLog, Is.EqualTo(new[] { "initializing", "recover", "restore", "reset", "initialized" }));

        recoveryLog.Clear();
        Assert.That(
            async () => await withRecovery.RestoreDatabaseAsync(() =>
            {
                recoveryLog.Add("restore_fail");
                throw new NotSupportedException();
            }).ConfigureAwait(false),
            Throws.TypeOf<NotSupportedException>());
        Assert.That(recoveryLog, Is.EqualTo(new[] { "initializing", "recover", "restore_fail", "recover" }));

        recoveryLog.Clear();
        recovering.ThrowOnNextRecovery = true;
        var error = Assert.ThrowsAsync<AggregateException>(() => withRecovery.RestoreDatabaseAsync(() =>
        {
            recovering.FailNextRecovery = true;
            recoveryLog.Add("restore_fail");
            throw new NotSupportedException();
        }))!;
        Assert.That(error.InnerExceptions.Select(x => x.GetType()), Is.EqualTo(new[] { typeof(NotSupportedException), typeof(InterruptedRestoreException) }));
    }

    /// <summary>The state never throws, also when the caller doesn't wait any longer. The updates do.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CallersCanStopWaitingAsync()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(false);
        Assert.That(await this._service.GetDataInitializationStateAsync(cancellation.Token).ConfigureAwait(false), Is.EqualTo(DataInitializationState.Unknown));
        Assert.That(async () => await this._service.InstallUpdatesAsync(cancellation.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>The point for the first data has its fixed number.</summary>
    [Test]
    public void PlugInPointHasItsNumber() => Assert.That(typeof(IDataInitializationPlugIn).GUID, Is.EqualTo(new Guid("A8124680-8562-456C-9952-567E5A40F6D0")));

    /// <summary>Only the known error means that the server isn't installed.</summary>
    [Test]
    public void ErrorOfTheCheckMeansNotInstalled()
    {
        this._provider.Check = _ => throw new DatabaseCheckFailedException("no answer");
        Assert.That(this._service.IsInstalled, Is.False);
        this._provider.Check = _ => throw new NotSupportedException();
        Assert.That(() => this._service.IsInstalled, Throws.TypeOf<NotSupportedException>());
    }

    /// <summary>The state is only Initialized once ConfigurationUpdateState exists, and never throws.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StateIsKnownAsync()
    {
        Assert.That(await this._service.GetDataInitializationStateAsync().ConfigureAwait(false), Is.EqualTo(DataInitializationState.NotInitialized));
        Assert.That(await this._service.IsDataInitializedAsync().ConfigureAwait(false), Is.False);
        using (var context = this._provider.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
        }

        Assert.That(await this._service.GetDataInitializationStateAsync().ConfigureAwait(false), Is.EqualTo(DataInitializationState.NotInitialized));
        Assert.That(await this._service.IsDataInitializedAsync().ConfigureAwait(false), Is.False);

        using (var context = this._provider.CreateNewContext())
        {
            context.CreateNew<ConfigurationUpdateState>().InitializationKey = "season6";
        }

        Assert.That(await this._service.GetDataInitializationStateAsync().ConfigureAwait(false), Is.EqualTo(DataInitializationState.Initialized));
        Assert.That(await this._service.IsDataInitializedAsync().ConfigureAwait(false), Is.True);

        Assert.That(this._provider.OpenContexts, Is.Zero, "All contexts are closed.");
        this._provider.Error = new NotSupportedException();
        Assert.That(await this._service.GetDataInitializationStateAsync().ConfigureAwait(false), Is.EqualTo(DataInitializationState.Unknown));
        Assert.That(await this._service.IsDataInitializedAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>The updates are installed by the database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdatesAreInstalledAsync()
    {
        await this._service.InstallUpdatesAsync().ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { "update" }));
    }

    private async Task AddAsync(string text)
    {
        await Task.Yield();
        this._log.Add(text);
    }

    private sealed class Provider(List<string> log) : InMemoryPersistenceContextProvider, IMigratableDatabaseContextProvider
    {
        public Func<CancellationToken, Task<bool>> Check { get; set; } = _ => Task.FromResult(true);

        public Exception? Error { get; set; }

        public int OpenContexts { get; private set; }

        Task<bool> IMigratableDatabaseContextProvider.DatabaseExistsAsync(CancellationToken cancellationToken) => this.AskAsync("DatabaseExists", cancellationToken);

        Task<bool> IMigratableDatabaseContextProvider.IsDatabaseUpToDateAsync(CancellationToken cancellationToken) => this.AskAsync("IsDatabaseUpToDate", cancellationToken);

        Task<bool> IMigratableDatabaseContextProvider.CanConnectToDatabaseAsync(CancellationToken cancellationToken) => this.AskAsync("CanConnectToDatabase", cancellationToken);

        Task IMigratableDatabaseContextProvider.ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            log.Add("update");
            return Task.CompletedTask;
        }

        Task<IDisposable> IMigratableDatabaseContextProvider.ReCreateDatabaseAsync(bool recreate)
        {
            log.Add(recreate ? "recreate" : "create");
            return Task.FromResult<IDisposable>(new Handle(log));
        }

        void IMigratableDatabaseContextProvider.ResetCache() => log.Add("reset");

        IConfigurationContext IPersistenceContextProvider.CreateNewConfigurationContext()
            => this.Error is { } error ? throw error : new Context((InMemoryRepositoryProvider)this.RepositoryProvider, this);

        private Task<bool> AskAsync(string question, CancellationToken cancellationToken)
        {
            log.Add(question);
            return this.Check(cancellationToken);
        }

        private sealed class Context : ConfigurationInMemoryContext, IConfigurationContext
        {
            private readonly Provider _owner;

            public Context(InMemoryRepositoryProvider provider, Provider owner)
                : base(provider)
            {
                this._owner = owner;
                owner.OpenContexts++;
            }

            async ValueTask<Guid?> IConfigurationContext.GetDefaultGameConfigurationIdAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await this.GetDefaultGameConfigurationIdAsync(cancellationToken).ConfigureAwait(false);
            }

            protected override void Dispose(bool disposing)
            {
                this._owner.OpenContexts--;
                base.Dispose(disposing);
            }
        }
    }

    private sealed class BusyContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
        }
    }

    private sealed class RecoveringProvider(List<string> log) : InMemoryPersistenceContextProvider, IMigratableDatabaseContextProvider, IInterruptedRestoreRecovery
    {
        public bool ThrowOnNextRecovery { get; set; }

        public bool FailNextRecovery { get; set; }

        public IReadOnlyList<InterruptedRestoreNotice> Notices { get; } = [];

        public Task RecoverInterruptedRestoreAsync(CancellationToken cancellationToken = default)
        {
            log.Add("recover");
            if (this.ThrowOnNextRecovery && this.FailNextRecovery)
            {
                this.ThrowOnNextRecovery = false;
                this.FailNextRecovery = false;
                throw new InterruptedRestoreException("hnmo", "hnmo_old_1");
            }

            return Task.CompletedTask;
        }

        Task<bool> IMigratableDatabaseContextProvider.DatabaseExistsAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        Task<bool> IMigratableDatabaseContextProvider.IsDatabaseUpToDateAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        Task<bool> IMigratableDatabaseContextProvider.CanConnectToDatabaseAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        Task IMigratableDatabaseContextProvider.ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        Task<IDisposable> IMigratableDatabaseContextProvider.ReCreateDatabaseAsync(bool recreate) => Task.FromResult<IDisposable>(new Handle(log));

        void IMigratableDatabaseContextProvider.ResetCache() => log.Add("reset");
    }

    private sealed class Handle(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("free");
    }
}
