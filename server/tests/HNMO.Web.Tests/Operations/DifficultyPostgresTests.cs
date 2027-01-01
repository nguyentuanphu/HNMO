// <copyright file="DifficultyPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The difficulty is written into and taken back from a real PostgreSQL database with the data of a season. Set
/// <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
/// <param name="classic">Whether the data is the one of Classic; otherwise, of Season 6.3.</param>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
public class DifficultyPostgresTests(bool classic)
{
    private static readonly Guid DifficultyId = typeof(DifficultyPlugIn).GUID;
    private static readonly Guid ResetsId = typeof(ResetOptionsPlugIn).GUID;
    private readonly string _databaseName = "hnmo_difficulty_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;

    /// <summary>Creates the database with the data of the season.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the difficulty.");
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

        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        if (classic)
        {
            await new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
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

    /// <summary>Each preset is stored, a server which starts anew reads it, and going back leaves every plug-in as it was.</summary>
    /// <param name="index">The preset.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task IsStoredAndTakenBackAsync([Values(0, 1, 2)] int index)
    {
        var preset = DifficultyPreset.All[index];
        var before = await ReadAsync().ConfigureAwait(false);
        Assert.That(before.Keys, Is.SupersetOf(new[] { DifficultyId, ResetsId }), "a new installation has both");

        using (var world = new World())
        {
            var preview = await world.Operations.CompareWithDifficultyAsync(preset, default).ConfigureAwait(false);
            Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo(before), "the preview writes nothing");
            await world.Operations.ApplyPanelChangesAsync(preview.Changes, default).ConfigureAwait(false);
        }

        var stored = await ReadAsync().ConfigureAwait(false);
        Assert.That(stored.Where(row => row.Value != before[row.Key]).Select(row => row.Key), Is.SubsetOf(new[] { DifficultyId, ResetsId }));
        var difficulty = PlugInSettings.Parse<DifficultyConfiguration>(stored[DifficultyId].Settings)!;
        Assert.That((stored[DifficultyId].IsActive, difficulty.Preset, difficulty.ExperiencePercent), Is.EqualTo((true, preset.Id, preset.Experience)));
        using (var world = new World())
        {
            var maximum = (await ((IDataSource<GameConfiguration>)world.Source).GetOwnerAsync().ConfigureAwait(false)).MaximumLevel;
            var tiers = JsonNode.Parse(stored[ResetsId].Settings!)!["Tiers"]!;
            var levels = ((tiers as JsonArray) ?? tiers["$values"]!.AsArray()).Select(tier => tier!["RequiredLevel"]!.GetValue<int>());
            Assert.That(levels, Is.EqualTo(preset.Resets.Select(reset => Math.Min(reset.Level, maximum))));

            var back = await world.Operations.CompareWithPreviousDifficultyAsync(default).ConfigureAwait(false);
            Assert.That(back!.KeptTiers, Is.Zero);
            await world.Operations.ApplyPanelChangesAsync(back.Changes, default).ConfigureAwait(false);
        }

        var after = await ReadAsync().ConfigureAwait(false);
        foreach (var (id, row) in before.Where(row => row.Key != DifficultyId))
        {
            Assert.That(after[id].IsActive, Is.EqualTo(row.IsActive));
            Assert.That(after[id].Settings == row.Settings || JsonNode.DeepEquals(JsonNode.Parse(after[id].Settings!), JsonNode.Parse(row.Settings!)), Is.True, id.ToString());
        }

        difficulty = PlugInSettings.Parse<DifficultyConfiguration>(after[DifficultyId].Settings)!;
        Assert.That((difficulty.Preset, difficulty.ExperiencePercent, difficulty.Previous), Is.EqualTo((string.Empty, 100, (DifficultySnapshot?)null)));
    }

    /// <summary>Two administrators confirm different presets which they saw at the same time: one is refused, and the stored state is all of one preset.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoAtTheSameTimeAsync()
    {
        using var first = new World();
        using var second = new World();
        var easy = await first.Operations.CompareWithDifficultyAsync(DifficultyPreset.Easy, default).ConfigureAwait(false);
        var hard = await second.Operations.CompareWithDifficultyAsync(DifficultyPreset.Hard, default).ConfigureAwait(false);
        await first.Operations.ApplyPanelChangesAsync(easy.Changes, default).ConfigureAwait(false);
        var stored = await ReadAsync().ConfigureAwait(false);

        var refused = Assert.ThrowsAsync<AdminOperationException>(async () => await second.Operations.ApplyPanelChangesAsync(hard.Changes, default).ConfigureAwait(false));
        Assert.That(refused!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict));
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo(stored));

        var back = await second.Operations.CompareWithPreviousDifficultyAsync(default).ConfigureAwait(false);
        await second.Operations.ApplyPanelChangesAsync(back!.Changes, default).ConfigureAwait(false);
    }

    // Straight from the database, without any cache of the program.
    private static async Task<Dictionary<Guid, (bool IsActive, string? Settings)>> ReadAsync()
    {
        using var context = new PersistenceContextProvider(new NullLoggerFactory(), null).CreateNewTypedContext(typeof(PlugInConfiguration), false);
        return (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToDictionary(row => row.TypeId, row => (row.IsActive, row.CustomConfiguration));
    }

    private sealed class World : IDisposable
    {
        public World()
        {
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            this.Source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, new ByDataSourceReferenceHandler(this.Source));
            manager.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, DifficultyPlugIn>();
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, ResetOptionsPlugIn>();
            this.Operations = new PluginWriteOperations(provider, this.Source, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        }

        public GameConfigurationDataSource Source { get; }

        public PluginWriteOperations Operations { get; }

        public void Dispose() => this.Source.Dispose();
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
