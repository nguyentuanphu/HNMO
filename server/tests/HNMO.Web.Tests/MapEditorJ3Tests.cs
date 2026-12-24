// <copyright file="MapEditorJ3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.InMemory;
using HNMO.Web.Shared.Components.MapEditor;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;

/// <summary>
/// Regression tests for J3 (H3 MapEditor): session-only draft cancellation, idempotency,
/// blocking save on persisted spawns with null <see cref="MonsterSpawnArea.MonsterDefinition"/>,
/// DB failure retry, and PostgreSQL row-key verification.
/// </summary>
[TestFixture]
public class MapEditorJ3Tests
{
    [Test]
    public async Task DraftCancel_IsIdempotent_AndUndoDoesNotRestoreCancelledDraftAsync()
    {
        using var ctx = CreateContext(out var map, out var map2, out var configContext, out var toast, out _);
        var existing = AddSpawn(configContext, map, x1: 10, y1: 10, withMonster: true);

        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map, map2 }, map);
        cut.Find("div[role='group'] button").Click();
        Assert.That(map.MonsterSpawns, Has.Count.EqualTo(2));

        cut.Find("#cancelCreate").Click();
        Assert.That(map.MonsterSpawns.Select(s => s.GetId()), Is.EqualTo(new[] { existing.GetId() }));
        Assert.That(cut.Find("button[title='Undo']").HasAttribute("disabled"), Is.True, "Undo must not restore a cancelled draft");

        // Idempotent: calling CancelCreation / DisposeAsync again does not touch existing spawns.
        await cut.Instance.DisposeAsync().ConfigureAwait(false);
        await cut.Instance.DisposeAsync().ConfigureAwait(false);
        Assert.That(map.MonsterSpawns.Select(s => s.GetId()), Is.EqualTo(new[] { existing.GetId() }));
    }

    [Test]
    public void DraftChangeMap_DropsDraftFromPreviousMap()
    {
        using var ctx = CreateContext(out var map1, out var map2, out var configContext, out _, out _);
        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map1, map2 }, map1);

        cut.Find("div[role='group'] button").Click();
        Assert.That(map1.MonsterSpawns, Has.Count.EqualTo(1));

        cut.Find("#mapSelect").Change(map2.GetId().ToString());
        Assert.That(map1.MonsterSpawns, Is.Empty);
        Assert.That(map2.MonsterSpawns, Is.Empty);
    }

    [Test]
    public async Task DraftSave_DropsUnconfirmedDraftAndSavesCleanlyAsync()
    {
        using var ctx = CreateContext(out var map, out var map2, out var configContext, out _, out _);
        var submitted = false;
        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map, map2 }, map, () =>
        {
            submitted = true;
            return Task.CompletedTask;
        });

        cut.Find("div[role='group'] button").Click();
        Assert.That(map.MonsterSpawns, Has.Count.EqualTo(1));

        var saveMethod = typeof(MapEditor).GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
        Assert.That(map.MonsterSpawns, Is.Empty);
        Assert.That(submitted, Is.True);
    }

    [Test]
    public async Task ConfirmUndo_And_DeleteUndo_WorkAsExpectedAsync()
    {
        using var ctx = CreateContext(out var map, out var map2, out var configContext, out _, out _);
        var existing = AddSpawn(configContext, map, x1: 20, y1: 20, withMonster: true);
        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map, map2 }, map);

        // Confirm + Undo
        cut.Find("div[role='group'] button").Click();
        Assert.That(map.MonsterSpawns, Has.Count.EqualTo(2));
        cut.Find("#applyCreate").Click();
        cut.Find("button[title='Undo']").Click();
        Assert.That(map.MonsterSpawns.Select(s => s.GetId()), Is.EqualTo(new[] { existing.GetId() }));

        // Delete + Undo
        await cut.InvokeAsync(() => cut.Instance.OnPointerDown(20, 20)).ConfigureAwait(false);
        cut.Find("#removeFocused").Click();
        Assert.That(map.MonsterSpawns, Is.Empty);
        cut.Find("button[title='Undo']").Click();
        Assert.That(map.MonsterSpawns.Select(s => s.GetId()), Is.EqualTo(new[] { existing.GetId() }));
    }

    [Test]
    public void Save_BlocksAndShowsError_WhenExistingSpawnHasNullMonsterDefinition()
    {
        using var ctx = CreateContext(out var map, out var map2, out var configContext, out var toast, out _);
        var badSpawn = AddSpawn(configContext, map, x1: 33, y1: 44, withMonster: false);
        var submitted = false;
        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map, map2 }, map, () =>
        {
            submitted = true;
            return Task.CompletedTask;
        });

        cut.Find("button[title='Save']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(submitted, Is.False, "Save must be blocked when a persisted spawn has no MonsterDefinition");
            Assert.That(map.MonsterSpawns.Select(s => s.GetId()), Is.EqualTo(new[] { badSpawn.GetId() }), "Persisted spawn must NEVER be deleted");
            toast.Verify(t => t.ShowError(It.Is<string>(msg => msg.Contains("(33,44)-(33,44)"))), Times.Once);
        });
    }

    [Test]
    public async Task Save_FailureMidSave_KeepsPendingDeletionsAndAllowsRetryAsync()
    {
        using var ctx = CreateContext(out var map, out var map2, out var configContext, out var toast, out _);
        var existing = AddSpawn(configContext, map, x1: 50, y1: 60, withMonster: true);
        var attempts = 0;
        var cut = RenderEditor(ctx, configContext, new List<GameMapDefinition> { map, map2 }, map, () =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new InvalidOperationException("Simulated DB failure");
            }

            return Task.CompletedTask;
        });

        await cut.InvokeAsync(() => cut.Instance.OnPointerDown(50, 60)).ConfigureAwait(false);
        cut.Find("#removeFocused").Click();
        Assert.That(map.MonsterSpawns, Is.Empty);

        // First save fails: error shown, can retry.
        var saveMethod = typeof(MapEditor).GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
        toast.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once);

        // Second save succeeds.
        await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
        Assert.That(attempts, Is.EqualTo(2));
        Assert.That(map.MonsterSpawns, Is.Empty);
    }

    [Test]
    public async Task Postgres_RowKeysMatchBeforeAndAfter_SaveAndDeleteAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run PostgreSQL MapEditor J3 tests.");
        }

        if (!HNMO.PlugIns.JsonConverterRegistry.Converters.OfType<HNMO.Interfaces.LocalizedStringJsonConverter>().Any())
        {
            HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Interfaces.LocalizedStringJsonConverter());
        }

        if (!HNMO.PlugIns.JsonConverterRegistry.Converters.OfType<HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter>().Any())
        {
            HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        }

        var dbName = "hnmo_mapeditor_j3_" + Guid.NewGuid().ToString("N");
        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var dbConn = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={dbName};Command Timeout=120;";
        // Another PostgreSQL test of this process may have set the connection already.
        var settings = new OneDatabaseSettingProvider(dbConn);
        using var previousConnection = ConnectionConfigurator.IsInitialized ? ConnectionConfigurator.UseTemporarily(settings) : null;
        if (previousConnection is null)
        {
            ConnectionConfigurator.Initialize(settings);
        }

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
        await using (var conn = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await new Persistence.Initialization.Version075.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

            using var configContext = provider.CreateNewContext();
            var config = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var maps = config.Maps.OrderBy(m => m.Number).ToList();
            var map = maps[0];
            var map2 = maps[1];
            var initialKeys = map.MonsterSpawns.Select(s => s.GetId()).OrderBy(id => id).ToList();
            var target = map.MonsterSpawns.First(s => s.MonsterDefinition is not null);

            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            var toast = new Mock<IToastService>();
            var gameConfigSource = new Mock<IDataSource<GameConfiguration>>();
            gameConfigSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(config);
            ctx.Services.AddLogging();
            ctx.Services.AddSingleton<LoadingOverlayService>();
            ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
            ctx.Services.AddSingleton(gameConfigSource.Object);
            ctx.Services.AddSingleton(configContext);
            ctx.Services.AddSingleton(new Mock<IChangeNotificationService>().Object);
            ctx.Services.AddSingleton(toast.Object);
            ctx.Services.AddSingleton<ILookupController>(new Mock<ILookupController>().Object);

            var failNextSave = false;
            var cut = RenderEditor(ctx, configContext, maps, map, async () =>
            {
                if (failNextSave)
                {
                    failNextSave = false;
                    throw new InvalidOperationException("Simulated PostgreSQL failure");
                }

                await configContext.SaveChangesAsync().ConfigureAwait(false);
            });
            var saveMethod = typeof(MapEditor).GetMethod("SaveAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

            async Task<List<Guid>> LoadKeysAsync()
            {
                var verifyProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
                using var verifyContext = verifyProvider.CreateNewConfigurationContext();
                var reloadedConfig = (await verifyContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
                return reloadedConfig.Maps.First(m => m.GetId() == map.GetId()).MonsterSpawns.Select(s => s.GetId()).OrderBy(id => id).ToList();
            }

            // 1. Draft + Cancel -> Save: DB row keys unchanged.
            cut.Find("div[role='group'] button").Click();
            cut.Find("#cancelCreate").Click();
            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(initialKeys), "Draft + Cancel must not alter DB row keys");

            // 2. Draft + Change map -> switch back -> Save: DB row keys unchanged.
            cut.Find("div[role='group'] button").Click();
            cut.Find("#mapSelect").Change(map2.GetId().ToString());
            cut.Find("#mapSelect").Change(map.GetId().ToString());
            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(initialKeys), "Draft + Change map must not alter DB row keys");

            // 3. Confirm + Undo -> Save: DB row keys unchanged.
            cut.Find("div[role='group'] button").Click();
            cut.Find("#applyCreate").Click();
            cut.Find("button[title='Undo']").Click();
            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(initialKeys), "Confirm + Undo must not alter DB row keys");

            // 4. Delete + Undo -> Save: DB row keys unchanged.
            await cut.InvokeAsync(() => cut.Instance.OnPointerDown(target.X1, target.Y1)).ConfigureAwait(false);
            cut.Find("#removeFocused").Click();
            cut.Find("button[title='Undo']").Click();
            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(initialKeys), "Delete + Undo must not alter DB row keys");

            // 5. Delete + Failed Save -> DB row keys unchanged -> Retry Save -> target removed.
            await cut.InvokeAsync(() => cut.Instance.OnPointerDown(target.X1, target.Y1)).ConfigureAwait(false);
            cut.Find("#removeFocused").Click();
            failNextSave = true;
            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            toast.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once);
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(initialKeys), "Failed save must leave DB row keys intact");

            await cut.InvokeAsync(() => (Task)saveMethod.Invoke(cut.Instance, null)!).ConfigureAwait(false);
            var expectedAfterDelete = initialKeys.Where(id => id != target.GetId()).ToList();
            Assert.That(await LoadKeysAsync().ConfigureAwait(false), Is.EqualTo(expectedAfterDelete), "Retry save must persist deletion");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var dropCtx = new EntityDataContext();
            await dropCtx.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
    }

    private static BunitContext CreateContext(
        out GameMapDefinition map1,
        out GameMapDefinition map2,
        out IContext configContext,
        out Mock<IToastService> toast,
        out InMemoryPersistenceContextProvider persistence)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        persistence = new InMemoryPersistenceContextProvider();
        configContext = persistence.CreateNewConfigurationContext();
        map1 = configContext.CreateNew<GameMapDefinition>();
        map1.Number = 0;
        map1.Name = "Lorencia";
        map2 = configContext.CreateNew<GameMapDefinition>();
        map2.Number = 2;
        map2.Name = "Devias";

        var notifications = new Mock<IChangeNotificationService>();
        toast = new Mock<IToastService>();
        var gameConfig = configContext.CreateNew<GameConfiguration>();
        var gameConfigSource = new Mock<IDataSource<GameConfiguration>>();
        gameConfigSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(gameConfig);

        ctx.Services.AddLogging();
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(gameConfigSource.Object);
        ctx.Services.AddSingleton(configContext);
        ctx.Services.AddSingleton(notifications.Object);
        ctx.Services.AddSingleton(toast.Object);
        ctx.Services.AddSingleton<ILookupController>(new Mock<ILookupController>().Object);
        return ctx;
    }

    private static MonsterSpawnArea AddSpawn(IContext configContext, GameMapDefinition map, byte x1, byte y1, bool withMonster)
    {
        var spawn = configContext.CreateNew<MonsterSpawnArea>();
        spawn.X1 = x1;
        spawn.Y1 = y1;
        spawn.X2 = x1;
        spawn.Y2 = y1;
        spawn.Quantity = 1;
        if (withMonster)
        {
            var monster = configContext.CreateNew<MonsterDefinition>();
            monster.Number = 3;
            monster.Designation = "Spider";
            spawn.MonsterDefinition = monster;
        }

        map.MonsterSpawns.Add(spawn);
        return spawn;
    }

    private static IRenderedComponent<MapEditor> RenderEditor(
        BunitContext ctx,
        IContext configContext,
        List<GameMapDefinition> maps,
        GameMapDefinition selectedMap,
        Func<Task>? onValidSubmit = null)
    {
        return ctx.Render<MapEditor>(p => p
            .AddCascadingValue(configContext)
            .Add(x => x.Maps, maps)
            .Add(x => x.SelectedMapId, selectedMap.GetId())
            .Add(x => x.OnValidSubmit, onValidSubmit is null ? EventCallback.Empty : EventCallback.Factory.Create(new object(), onValidSubmit)));
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
