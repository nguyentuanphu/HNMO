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
        Assert.That(watch.Elapsed.TotalSeconds, Is.InRange(2.8, 20));
        Assert.That(() => this._service.CanConnectToDatabase, Throws.InstanceOf<OperationCanceledException>());
        Assert.That(() => this._service.IsUpdateRequired, Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>Only the known error means that the server isn't installed.</summary>
    [Test]
    public void ErrorOfTheCheckMeansNotInstalled()
    {
        this._provider.Check = _ => throw new DatabaseCheckFailedException("no answer");
        Assert.That(this._service.IsInstalled, Is.False);
        this._provider.Check = _ => throw new NotSupportedException();
        Assert.That(() => this._service.IsInstalled, Throws.TypeOf<NotSupportedException>());
    }

    /// <summary>The state says whether there is a configuration, and never throws.</summary>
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

        Assert.That(await this._service.GetDataInitializationStateAsync().ConfigureAwait(false), Is.EqualTo(DataInitializationState.Initialized));
        Assert.That(await this._service.IsDataInitializedAsync().ConfigureAwait(false), Is.True);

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

        Task<bool> IMigratableDatabaseContextProvider.DatabaseExistsAsync(CancellationToken cancellationToken) => this.AskAsync("DatabaseExists", cancellationToken);

        Task<bool> IMigratableDatabaseContextProvider.IsDatabaseUpToDateAsync(CancellationToken cancellationToken) => this.AskAsync("IsDatabaseUpToDate", cancellationToken);

        Task<bool> IMigratableDatabaseContextProvider.CanConnectToDatabaseAsync(CancellationToken cancellationToken) => this.AskAsync("CanConnectToDatabase", cancellationToken);

        Task IMigratableDatabaseContextProvider.ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken)
        {
            log.Add("update");
            return Task.CompletedTask;
        }

        Task<IDisposable> IMigratableDatabaseContextProvider.ReCreateDatabaseAsync(bool recreate)
        {
            log.Add("recreate");
            return Task.FromResult<IDisposable>(new Handle(log));
        }

        void IMigratableDatabaseContextProvider.ResetCache() => log.Add("reset");

        IConfigurationContext IPersistenceContextProvider.CreateNewConfigurationContext()
            => this.Error is { } error ? throw error : this.CreateNewConfigurationContext();

        private Task<bool> AskAsync(string question, CancellationToken cancellationToken)
        {
            log.Add(question);
            return this.Check(cancellationToken);
        }
    }

    private sealed class Handle(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("free");
    }
}
