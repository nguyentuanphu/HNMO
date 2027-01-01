// <copyright file="ShopPresetPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>The shop presets on the real shops of S6.3 and Classic in a PostgreSQL database, read back with a new context.</summary>
/// <param name="classic">Whether it's the data of the Classic season.</param>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
internal sealed class ShopPresetPostgresTests(bool classic)
{
    private readonly string _databaseName = "hnmo_shop_preset_" + Guid.NewGuid().ToString("N");
    private readonly string _undoFile = Path.Combine(Path.GetTempPath(), $"hnmo-shop-preset-{Guid.NewGuid():N}.json");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _provider = null!;

    /// <summary>Creates the database with the data of the season.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the shop presets.");
        }

        var settings = new NpgsqlConnectionStringBuilder(connectionString) { Database = this._databaseName, CommandTimeout = 120 };
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(settings.ConnectionString));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        if (classic)
        {
            await new HNMO.Persistence.Initialization.Version097d.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        this._provider.ResetCache();
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        File.Delete(this._undoFile);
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
    /// Each preset reaches the database, changes nothing but the levels of weapons, shields and armor, and the old
    /// levels come back exactly.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PresetsChangeOnlyLevelsAndComeBackAsync()
    {
        using IDataSource<GameConfiguration> source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._provider);
        var operations = new ShopPresetOperations(source, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new ShopPresetUndoFile(this._undoFile), NullLogger<ShopPresetOperations>.Instance);
        var before = await this.ReadAsync().ConfigureAwait(false);
        Assert.That(before.Values.Count(i => i.Preset(ShopPreset.Fun) is not null), Is.GreaterThan(20), "the shops sell gear");

        foreach (var preset in Enum.GetValues<ShopPreset>())
        {
            var preview = await operations.PreviewAsync(preset).ConfigureAwait(false);
            Assert.That(await operations.ApplyAsync(preview).ConfigureAwait(false), Is.EqualTo(preview.Levels.Count));
            var after = await this.ReadAsync().ConfigureAwait(false);
            Assert.That(after.Keys, Is.EquivalentTo(before.Keys));
            foreach (var (id, item) in after)
            {
                Assert.That(item.Rest, Is.EqualTo(before[id].Rest), "everything but the level stays");
                Assert.That(item.Level, Is.EqualTo(item.Preset(preset) ?? before[id].Level));
            }
        }

        await operations.ApplyAsync(await operations.PreviewAsync(null).ConfigureAwait(false)).ConfigureAwait(false);
        var back = await this.ReadAsync().ConfigureAwait(false);
        Assert.That(back.Select(i => (i.Key, i.Value.Level, i.Value.Rest)), Is.EquivalentTo(before.Select(i => (i.Key, i.Value.Level, i.Value.Rest))));
    }

    private async Task<Dictionary<Guid, Row>> ReadAsync()
    {
        this._provider.ResetCache();
        using var context = this._provider.CreateNewConfigurationContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        return configuration.Monsters
            .Where(m => m is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore: not null })
            .SelectMany(m => m.MerchantStore!.Items)
            .ToDictionary(i => i.GetId(), i => new Row(i));
    }

    private sealed class Row(Item item)
    {
        public byte Level { get; } = item.Level;

        public string Rest { get; } = FormattableString.Invariant($"{item.Definition?.GetId()} {item.ItemSlot} {item.Durability} {item.HasSkill} {item.SocketCount} {string.Join(',', item.ItemOptions.Select(o => $"{o.ItemOption?.GetId()}:{o.Level}").Order())}");

        public byte? Preset(ShopPreset preset) => ShopPresets.LevelOf(item, preset);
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
}
