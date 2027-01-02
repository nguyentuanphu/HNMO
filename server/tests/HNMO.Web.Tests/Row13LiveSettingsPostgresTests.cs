// <copyright file="Row13LiveSettingsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL tests for Row 13: saving a merchant store item or a drop group in the panel's context updates the
/// cached instance and notifies every game-server subscriber sharing the singleton <see cref="ConfigurationChangeMediator"/>
/// live without a restart.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class Row13LiveSettingsPostgresTests
{
    private readonly string _databaseName = "hnmo_row13_" + Guid.NewGuid().ToString("N")[..12];
    private readonly List<string> _logs = [];
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _provider = null!;
    private ConfigurationChangeMediator _mediator = null!;
    private MediatorForwardingPublisher _publisher = null!;

    /// <summary>Creates a disposable PostgreSQL database with Season 6.3 initial data.</summary>
    /// <returns>The async task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn) || baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run Row13LiveSettingsPostgresTests.");
        }

        var settings = new NpgsqlConnectionStringBuilder(baseConn) { Database = this._databaseName, CommandTimeout = 120 };
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(settings.ConnectionString));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        this._mediator = new ConfigurationChangeMediator();
        this._publisher = new MediatorForwardingPublisher(this._mediator);
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => this._provider), this._publisher);
        this._provider = new PersistenceContextProvider(new TestLoggerFactory(this._logs), listener);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new DataInitialization(this._provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        this._provider.ResetCache();
    }

    /// <summary>Drops the disposable test database and restores previous connection settings.</summary>
    /// <returns>The async task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// Saves a merchant store item level change and a drop group chance change through the panel's own persistence
    /// context on PostgreSQL, verifying that two separate game-server subscribers registered on the shared singleton
    /// <see cref="ConfigurationChangeMediator"/> both receive the updated values immediately.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task MerchantStoreAndDropGroupChanges_NotifyAllSubscribersLiveOnPostgresAsync()
    {
        using var configContext = this._provider.CreateNewConfigurationContext();
        var configuration = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var merchant = configuration.Monsters.First(m => m.MerchantStore is { Items.Count: > 0 });
        var store = merchant.MerchantStore!;
        var targetItem = store.Items.First();
        var targetDrop = configuration.DropItemGroups.First();

        var originalLevel = targetItem.Level;
        var newLevel = (byte)(originalLevel == 0 ? 5 : 0);
        var originalChance = targetDrop.Chance;
        var newChance = originalChance > 0.5 ? 0.25 : 0.75;

        // Simulate two separate GameServers in the same season process subscribing to the same singleton mediator.
        var gs1Levels = new List<byte>();
        var gs2Levels = new List<byte>();
        using var sub1 = this._mediator.RegisterObject(store, new object(), (_, s, _) =>
        {
            gs1Levels.Add(s.Items.First(i => i.GetId() == targetItem.GetId()).Level);
            return ValueTask.CompletedTask;
        });
        using var sub2 = this._mediator.RegisterObject(store, new object(), (_, s, _) =>
        {
            gs2Levels.Add(s.Items.First(i => i.GetId() == targetItem.GetId()).Level);
            return ValueTask.CompletedTask;
        });

        var dropNotified = 0;
        using var dropSub = this._mediator.RegisterObject(targetDrop, new object(), (_, _, _) =>
        {
            dropNotified++;
            return ValueTask.CompletedTask;
        });

        // Edit and save through a real separate EntityFramework context with the change listener attached.
        using (var panelContext = this._provider.CreateNewContext())
        {
            var panelStore = await panelContext.GetByIdAsync<HNMO.DataModel.Entities.ItemStorage>(store.GetId()).ConfigureAwait(false);
            var panelMerchant = await panelContext.GetByIdAsync<MonsterDefinition>(merchant.GetId()).ConfigureAwait(false);
            var editedItem = await panelContext.GetByIdAsync<Item>(targetItem.GetId()).ConfigureAwait(false);
            var editedDrop = await panelContext.GetByIdAsync<DropItemGroup>(targetDrop.GetId()).ConfigureAwait(false);
            Assert.That(panelMerchant, Is.Not.Null);
            Assert.That(panelStore, Is.Not.Null);
            Assert.That(editedItem, Is.Not.Null);
            Assert.That(editedDrop, Is.Not.Null);

            panelMerchant!.MerchantStore = panelStore;
            editedItem!.Level = newLevel;
            editedDrop!.Chance = newChance;
            var saved = await panelContext.SaveChangesAsync().ConfigureAwait(false);
            Assert.That(saved, Is.True);
        }

        // Both game servers in the process see the new goods immediately via the shared mediator.
        TestContext.WriteLine($"DIAG: targetItem.Level={targetItem.Level} (expected {newLevel}), targetDrop.Chance={targetDrop.Chance} (expected {newChance}), dropNotified={dropNotified}, gs1={gs1Levels.Count}, gs2={gs2Levels.Count}, pubCalls={this._publisher.Calls.Count}: [{string.Join(", ", this._publisher.Calls)}]");
        if (this._logs.Count > 0)
        {
            TestContext.WriteLine("LOGS:\n" + string.Join("\n", this._logs));
        }
        Assert.That(gs1Levels, Does.Contain(newLevel), "GameServer 1 must receive updated merchant item level live.");
        Assert.That(gs2Levels, Does.Contain(newLevel), "GameServer 2 must receive updated merchant item level live.");
        Assert.That(targetItem.Level, Is.EqualTo(newLevel), "Cached MerchantStore item must update in place.");
        Assert.That(dropNotified, Is.GreaterThan(0), "DropItemGroup change must notify subscribers live.");
        Assert.That(targetDrop.Chance, Is.EqualTo(newChance).Within(0.0001), "Cached DropItemGroup chance must update in place.");
    }

    /// <summary>
    /// When the change publisher throws after commit, changes are already accepted so a subsequent save on the same
    /// context writes nothing a second time (added item, deleted item, and coins).
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task NotificationThrows_SubsequentSaveDoesNotDuplicateItemDeleteOrCoinsAsync()
    {
        var throwingListener = new ThrowingChangeListener();
        var throwingProvider = new PersistenceContextProvider(new TestLoggerFactory(this._logs), throwingListener);

        using var configContext = this._provider.CreateNewConfigurationContext();
        var configuration = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var merchant = configuration.Monsters.First(m => m.MerchantStore is { Items.Count: > 0 });
        var storeId = merchant.MerchantStore!.GetId();
        var itemDefId = merchant.MerchantStore!.Items.First().Definition!.GetId();

        Guid accountId;
        Guid addedItemId;
        using (var seedCtx = this._provider.CreateNewContext())
        {
            var account = seedCtx.CreateNew<Account>();
            accountId = account.GetId();
            account.LoginName = "r13_" + Guid.NewGuid().ToString("N")[..6];
            account.PasswordHash = "hash";
            account.WCoinC = 100;
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        // 1) Add item + modify WCoinC in a save where the change publisher throws.
        using (var ctx = throwingProvider.CreateNewContext())
        {
            var store = await ctx.GetByIdAsync<HNMO.DataModel.Entities.ItemStorage>(storeId).ConfigureAwait(false);
            var trackedMerchant = await ctx.GetByIdAsync<MonsterDefinition>(merchant.GetId()).ConfigureAwait(false);
            var def = store!.Items.First().Definition;
            var account = await ctx.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
            Assert.That(store, Is.Not.Null);
            Assert.That(trackedMerchant, Is.Not.Null);
            Assert.That(def, Is.Not.Null);
            Assert.That(account, Is.Not.Null);

            trackedMerchant!.MerchantStore = store;
            var newItem = ctx.CreateNew<Item>();
            addedItemId = newItem.GetId();
            newItem.Definition = def;
            newItem.ItemSlot = 200;
            newItem.Durability = 1;
            store!.Items.Add(newItem);
            account!.WCoinC = 150;

            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(throwingListener.Attempts, Is.GreaterThan(0));

            // Save again on the same context: nothing may be inserted or updated twice.
            var attemptsBeforeSecondSave = throwingListener.Attempts;
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(throwingListener.Attempts, Is.EqualTo(attemptsBeforeSecondSave));

            // 2) Delete the item in a save where the change publisher throws, then save again.
            store.Items.Remove(newItem);
            await ctx.DeleteAsync(newItem).ConfigureAwait(false);
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(throwingListener.Attempts, Is.GreaterThan(attemptsBeforeSecondSave));

            var attemptsAfterDelete = throwingListener.Attempts;
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(throwingListener.Attempts, Is.EqualTo(attemptsAfterDelete));
        }

        // Verify persisted state in a fresh context: 0 rows for deleted item, exact single coin delta (150).
        using (var verifyCtx = this._provider.CreateNewContext())
        {
            var persistedItem = await verifyCtx.GetByIdAsync<Item>(addedItemId).ConfigureAwait(false);
            var persistedAccount = await verifyCtx.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
            Assert.That(persistedItem, Is.Null);
            Assert.That(persistedAccount!.WCoinC, Is.EqualTo(150));
        }
    }

    /// <summary>
    /// Saving a non-configuration entity (player account coins) publishes zero configuration notifications and still
    /// accepts all changes immediately.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task SaveWithoutConfigurationChange_DoesNotPublishAndAcceptsChangesAsync()
    {
        this._publisher.Calls.Clear();
        using (var ctx = this._provider.CreateNewContext())
        {
            var account = ctx.CreateNew<Account>();
            account.LoginName = "r13n_" + Guid.NewGuid().ToString("N")[..5];
            account.PasswordHash = "hash";
            account.WCoinC = 42;
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(this._publisher.Calls, Is.Empty);

            // Second save must also be a no-op with zero notifications.
            account.WCoinC = 42;
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(this._publisher.Calls, Is.Empty);
        }
    }

    /// <summary>
    /// Saving inside <see cref="EntityFrameworkContextBase.BeginConfigurationEditAsync"/> accepts changes immediately
    /// after commit and notifies subscribers once from the captured snapshot.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task SurroundingTransaction_NotifiesOnceAfterCommitAndAcceptsChangesAsync()
    {
        using var configContext = this._provider.CreateNewConfigurationContext();
        var configuration = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var targetDrop = configuration.DropItemGroups.First();
        var newChance = targetDrop.Chance > 0.5 ? 0.3 : 0.7;

        this._publisher.Calls.Clear();
        using (var panelContext = this._provider.CreateNewContext())
        {
            await ((IConfigurationEditContext)panelContext).BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
            var editedDrop = await panelContext.GetByIdAsync<DropItemGroup>(targetDrop.GetId()).ConfigureAwait(false);
            Assert.That(editedDrop, Is.Not.Null);
            editedDrop!.Chance = newChance;

            Assert.That(await panelContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
            var dropCalls = this._publisher.Calls.Count(c => c.StartsWith($"CHG:DropItemGroup:{targetDrop.GetId():N}", StringComparison.Ordinal));
            Assert.That(dropCalls, Is.EqualTo(1));

            // Subsequent save with no further edits must NOT re-notify.
            this._publisher.Calls.Clear();
            Assert.That(await panelContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(this._publisher.Calls, Is.Empty);
        }
    }

    private sealed class ThrowingChangeListener : IConfigurationChangeListener
    {
        public int Attempts { get; private set; }

        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent)
        {
            this.Attempts++;
            throw new InvalidOperationException("Simulated notification failure.");
        }

        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation)
        {
            this.Attempts++;
            throw new InvalidOperationException("Simulated notification failure.");
        }

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation)
        {
            this.Attempts++;
            throw new InvalidOperationException("Simulated notification failure.");
        }
    }

    private sealed class MediatorForwardingPublisher(IConfigurationChangeMediatorListener mediator) : IConfigurationChangePublisher
    {
        public List<string> Calls { get; } = [];

        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration)
        {
            this.Calls.Add($"CHG:{type.Name}:{id:N}");
            return mediator.HandleConfigurationChangedAsync(type, id, configuration).AsTask();
        }

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration)
        {
            this.Calls.Add($"ADD:{type.Name}:{id:N}");
            return mediator.HandleConfigurationAddedAsync(type, id, configuration).AsTask();
        }

        public Task ConfigurationRemovedAsync(Type type, Guid id)
        {
            this.Calls.Add($"REM:{type.Name}:{id:N}");
            return mediator.HandleConfigurationRemovedAsync(type, id).AsTask();
        }
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }

    private sealed class TestLoggerFactory(List<string> logs) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new TestLogger(logs, categoryName);

        public void Dispose()
        {
        }
    }

    private sealed class TestLogger(List<string> logs, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                logs.Add($"[{logLevel}] {category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
