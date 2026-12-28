// <copyright file="UpgradeAllUpdatesAndDeleteSimpleElementPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL tests for <c>i520</c>: <see cref="EntityFrameworkContextBase.DeleteAsync{T}"/> skipping non-entity
/// owned/complex types such as <c>SimpleElement</c> while deleting owning <c>PowerUpDefinitionValue</c> rows cleanly,
/// and running all mandatory updates in a row across all four realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>)
/// with and without duplicate Poisoned/Iced <see cref="MagicEffectDefinition"/> entries, followed by a clean second start.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UpgradeAllUpdatesAndDeleteSimpleElementPostgresTests
{
    [TestCase("s6", true)]
    [TestCase("s9", true)]
    [TestCase("arena", true)]
    [TestCase("classic", true)]
    [TestCase("s6", false)]
    public async Task AllMandatoryUpdates_FourRealms_WithAndWithoutDuplicates_DeleteSimpleElementRowsAndStartTwiceAsync(string realm, bool withDuplicate)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConnectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run real PostgreSQL upgrade tests.");
        }

        var dbName = $"hnmo_i520_{realm}_{Guid.NewGuid():N}";
        var serverBuilder = new NpgsqlConnectionStringBuilder(baseConnectionString) { Database = "postgres", Pooling = false };
        var dbBuilder = new NpgsqlConnectionStringBuilder(baseConnectionString) { Database = dbName, Pooling = false };
        var prevSeason = Environment.GetEnvironmentVariable("HNMO_SEASON");

        try
        {
            await using (var adminConn = new NpgsqlConnection(serverBuilder.ConnectionString))
            {
                await adminConn.OpenAsync().ConfigureAwait(false);
                await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\";", adminConn);
                await createCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            Environment.SetEnvironmentVariable("HNMO_SEASON", realm);
            using var settingsScope = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(dbBuilder.ConnectionString));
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
            await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, createTestAccounts: false).ConfigureAwait(false);

            var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
            plugInManager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
            var recentUpdateKeys = typeof(DataUpdateService).Assembly
                .GetTypes()
                .Where(t => !t.IsAbstract && typeof(IConfigurationUpdatePlugIn).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(t)!)
                .Where(p => p.CreatedAt >= new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))
                .Select(p => p.Key)
                .ToHashSet();

            Guid? duplicateEffectId = null;
            Guid? duplicatePowerUpId = null;
            Guid? duplicatePowerUpValueId = null;
            Guid? canonicalEffectId = null;
            Guid? skillId = null;
            Guid? itemId = null;
            Guid? buffId = null;

            // Simulate a 1.0.8 database before 1.0.9 updates (with optional duplicate Poisoned effect + PowerUpDefinitionValue/SimpleElement).
            using (var setupCtx = provider.CreateNewContext())
            {
                var installed = (await setupCtx.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
                    .Where(u => recentUpdateKeys.Contains(u.Key))
                    .ToList();
                foreach (var entry in installed)
                {
                    await setupCtx.DeleteAsync(entry).ConfigureAwait(false);
                }

                if (withDuplicate)
                {
                    var config = (await setupCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
                    var canonical = config.MagicEffects.First(e => e.Number == (short)MagicEffectNumber.Poisoned);
                    canonicalEffectId = canonical.GetId();

                    if (canonical.PowerUpDefinitions.Count == 0)
                    {
                        var canonicalPowerUp = setupCtx.CreateNew<PowerUpDefinition>();
                        var canonicalValue = setupCtx.CreateNew<PowerUpDefinitionValue>();
                        canonicalValue.ConstantValue.Value = 42f;
                        canonicalPowerUp.Boost = canonicalValue;
                        canonical.PowerUpDefinitions.Add(canonicalPowerUp);
                    }

                    static PowerUpDefinitionValue? CloneValue(HNMO.Persistence.IContext ctx, PowerUpDefinitionValue? src)
                    {
                        if (src is null)
                        {
                            return null;
                        }

                        var copy = ctx.CreateNew<PowerUpDefinitionValue>();
                        copy.ConstantValue.Value = src.ConstantValue.Value;
                        copy.ConstantValue.AggregateType = src.ConstantValue.AggregateType;
                        copy.MaximumValue = src.MaximumValue;
                        return copy;
                    }

                    var duplicate = setupCtx.CreateNew<MagicEffectDefinition>();
                    duplicate.Number = canonical.Number;
                    duplicate.Name = canonical.Name;
                    duplicate.SubType = canonical.SubType;
                    duplicate.InformObservers = canonical.InformObservers;
                    duplicate.StopByDeath = canonical.StopByDeath;
                    duplicate.SendDuration = canonical.SendDuration;
                    duplicate.Chance = CloneValue(setupCtx, canonical.Chance);
                    duplicate.ChancePvp = CloneValue(setupCtx, canonical.ChancePvp);
                    duplicate.Duration = CloneValue(setupCtx, canonical.Duration);
                    duplicate.DurationPvp = CloneValue(setupCtx, canonical.DurationPvp);
                    duplicate.DurationDependsOnTargetLevel = canonical.DurationDependsOnTargetLevel;
                    duplicate.MonsterTargetLevelDivisor = canonical.MonsterTargetLevelDivisor;
                    duplicate.PlayerTargetLevelDivisor = canonical.PlayerTargetLevelDivisor;

                    PowerUpDefinition? duplicatePowerUp = null;
                    PowerUpDefinitionValue? duplicatePowerUpValue = null;
                    foreach (var srcPu in canonical.PowerUpDefinitions)
                    {
                        var pu = setupCtx.CreateNew<PowerUpDefinition>();
                        pu.TargetAttribute = srcPu.TargetAttribute;
                        pu.Boost = CloneValue(setupCtx, srcPu.Boost);
                        duplicatePowerUpValue ??= pu.Boost;
                        duplicate.PowerUpDefinitions.Add(pu);
                        duplicatePowerUp ??= pu;
                    }

                    foreach (var srcPu in canonical.PowerUpDefinitionsPvp)
                    {
                        var pu = setupCtx.CreateNew<PowerUpDefinition>();
                        pu.TargetAttribute = srcPu.TargetAttribute;
                        pu.Boost = CloneValue(setupCtx, srcPu.Boost);
                        duplicate.PowerUpDefinitionsPvp.Add(pu);
                    }

                    config.MagicEffects.Add(duplicate);

                    var skill = config.Skills.First();
                    skill.MagicEffectDef = duplicate;
                    skillId = skill.GetId();

                    var item = config.Items.First();
                    item.ConsumeEffect = duplicate;
                    itemId = item.GetId();

                    var monster = config.Monsters.First();
                    var buff = setupCtx.CreateNew<Buff>();
                    buff.MagicEffectDefinition = duplicate;
                    monster.Buffs.Add(buff);

                    await setupCtx.SaveChangesAsync().ConfigureAwait(false);
                    duplicateEffectId = duplicate.GetId();
                    duplicatePowerUpId = duplicatePowerUp!.GetId();
                    duplicatePowerUpValueId = duplicatePowerUpValue!.GetId();
                    buffId = buff.GetId();
                }
                else
                {
                    await setupCtx.SaveChangesAsync().ConfigureAwait(false);
                }
            }

            var updateService = new DataUpdateService(provider, plugInManager);

            // First start: apply all mandatory updates in a row.
            var firstStartMandatory = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
            Assert.That(firstStartMandatory.Count, Is.GreaterThan(0));
            await updateService.ApplyUpdatesAsync(firstStartMandatory, new Progress<(Guid, bool)>()).ConfigureAwait(false);

            // Second start: no mandatory updates remain pending.
            var secondStartMandatory = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
            Assert.That(secondStartMandatory, Is.Empty, "Second start must have 0 pending mandatory updates.");

            if (withDuplicate)
            {
                await using var verifyConn = new NpgsqlConnection(dbBuilder.ConnectionString);
                await verifyConn.OpenAsync().ConfigureAwait(false);

                Assert.That(await CountByIdAsync(verifyConn, "config", "MagicEffectDefinition", duplicateEffectId!.Value).ConfigureAwait(false), Is.EqualTo(0), "Duplicate MagicEffectDefinition must be deleted.");
                Assert.That(await CountByIdAsync(verifyConn, "config", "PowerUpDefinition", duplicatePowerUpId!.Value).ConfigureAwait(false), Is.EqualTo(0), "Duplicate PowerUpDefinition must be deleted.");
                Assert.That(await CountByIdAsync(verifyConn, "config", "PowerUpDefinitionValue", duplicatePowerUpValueId!.Value).ConfigureAwait(false), Is.EqualTo(0), "Duplicate PowerUpDefinitionValue (SimpleElement owner) must not stay behind.");

                Assert.That(await QueryGuidAsync(verifyConn, $"SELECT \"MagicEffectDefId\" FROM config.\"Skill\" WHERE \"Id\" = '{skillId!.Value}';").ConfigureAwait(false), Is.EqualTo(canonicalEffectId!.Value));
                Assert.That(await QueryGuidAsync(verifyConn, $"SELECT \"ConsumeEffectId\" FROM config.\"ItemDefinition\" WHERE \"Id\" = '{itemId!.Value}';").ConfigureAwait(false), Is.EqualTo(canonicalEffectId!.Value));
                Assert.That(await QueryGuidAsync(verifyConn, $"SELECT \"MagicEffectDefinitionId\" FROM config.\"Buff\" WHERE \"Id\" = '{buffId!.Value}';").ConfigureAwait(false), Is.EqualTo(canonicalEffectId!.Value));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_SEASON", prevSeason);
            NpgsqlConnection.ClearAllPools();
            try
            {
                await using var adminConn = new NpgsqlConnection(serverBuilder.ConnectionString);
                await adminConn.OpenAsync().ConfigureAwait(false);
                await using (var termCmd = new NpgsqlCommand($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid();", adminConn))
                {
                    await termCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{dbName}\";", adminConn);
                await dropCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private static async Task<long> CountByIdAsync(NpgsqlConnection conn, string schema, string table, Guid id)
    {
        await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM {schema}.\"{table}\" WHERE \"Id\" = @id;", conn);
        cmd.Parameters.AddWithValue("id", id);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
    }

    private static async Task<Guid?> QueryGuidAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        var val = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return val is Guid g ? g : null;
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
