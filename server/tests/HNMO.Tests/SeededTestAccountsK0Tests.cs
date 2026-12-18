// <copyright file="SeededTestAccountsK0Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// K0 security tests: real installs create 0 test accounts, <c>-demo</c>/<c>HNMO_TEST_ACCOUNTS=1</c> keeps them,
/// and <see cref="RemoveDefaultTestAccountsUpdatePlugIn"/> deletes unchanged default-password test accounts while
/// stripping GM rights from modified ones and preserving host, exact-case, and normal player accounts.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SeededTestAccountsK0Tests
{
    private DirectoryInfo _dir = null!;

    /// <summary>Sets up an isolated temp folder for HostSettings notices.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-k0-");
        TestAccountsCleanup.HostSettingsPathOverride = Path.Combine(this._dir.FullName, "host-settings.json");
        TestAccountsCleanup.HostLoginNames = null;
        TestAccountsCleanup.AuditWriterAsync = null;
    }

    /// <summary>Cleans up static test state and temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        TestAccountsCleanup.HostSettingsPathOverride = null;
        TestAccountsCleanup.HostLoginNames = null;
        TestAccountsCleanup.AuditWriterAsync = null;
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Non-demo start creates 0 accounts; <c>HNMO_TEST_ACCOUNTS=1</c> and <c>-demo</c> both create the 20 test accounts.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NonDemoCreatesZeroAccountsWhileDemoAndEnvKeepThemAsync()
    {
        Assert.That(Program.ShouldCreateTestAccounts([], null), Is.False);
        Assert.That(Program.ShouldCreateTestAccounts(["-autostart"], "0"), Is.False);
        Assert.That(Program.ShouldCreateTestAccounts(["-demo"], null), Is.True);
        Assert.That(Program.ShouldCreateTestAccounts([], "1"), Is.True);

        var nonDemoProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(nonDemoProvider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, Program.ShouldCreateTestAccounts([], null))
            .ConfigureAwait(false);
        using (var ctx = nonDemoProvider.CreateNewContext())
        {
            Assert.That((await ctx.GetAsync<Account>().ConfigureAwait(false)).ToList(), Is.Empty);
        }

        var envProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(envProvider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, Program.ShouldCreateTestAccounts([], "1"))
            .ConfigureAwait(false);
        using (var ctx = envProvider.CreateNewContext())
        {
            Assert.That((await ctx.GetAsync<Account>().ConfigureAwait(false)).ToList(), Has.Count.EqualTo(20));
        }

        var demoProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(demoProvider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, Program.ShouldCreateTestAccounts(["-demo"], null))
            .ConfigureAwait(false);
        using (var ctx = demoProvider.CreateNewContext())
        {
            Assert.That((await ctx.GetAsync<Account>().ConfigureAwait(false)).ToList(), Has.Count.EqualTo(20));
        }
    }

    /// <summary>
    /// Verifies that the one-time update deletes default-password seeded accounts along with their characters, items,
    /// and vault; strips GM rights from changed-password seeded accounts; preserves host, normal player, and
    /// differently-cased <c>Test1</c> accounts; writes audit entries inline; and runs only once.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task UpdateDeletesDefaultTestAccountsStripsGmOnChangedAndPreservesPlayersAndHostAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, createTestAccounts: true)
            .ConfigureAwait(false);

        var deletedCharNames = new HashSet<string>(StringComparer.Ordinal);
        Guid test1CharId;
        Guid test1VaultId;

        using (var setupCtx = provider.CreateNewContext())
        {
            var accounts = (await setupCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();

            // Record characters belonging to accounts that will be deleted (all seeded except test0, test1->renamed, testgm).
            foreach (var acc in accounts.Where(a => a.LoginName is not "test0" and not "test1" and not "testgm"))
            {
                foreach (var ch in acc.Characters)
                {
                    deletedCharNames.Add(ch.Name);
                }
            }

            // 1. Seeded GM account with changed password -> keep, strip GM, emit review notice.
            var testGm = accounts.Single(a => a.LoginName == "testgm");
            testGm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("ChangedStrongPassword!99");

            // 2. Seeded account acting as host account -> preserve untouched.
            TestAccountsCleanup.HostLoginNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "test0" };

            // 3. Normal player account -> preserve untouched.
            var normalPlayer = setupCtx.CreateNew<Account>();
            normalPlayer.LoginName = "realplayer";
            normalPlayer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("realplayer-pass");
            normalPlayer.State = AccountState.Normal;

            // 4. Case-sensitive real player "Test1" with password "Test1" -> must NOT match "test1" in SeededLoginNames.
            var casePlayer = setupCtx.CreateNew<Account>();
            casePlayer.LoginName = "Test1";
            casePlayer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("Test1");
            casePlayer.State = AccountState.Normal;
            var caseVault = setupCtx.CreateNew<ItemStorage>();
            casePlayer.Vault = caseVault;
            var caseChar = setupCtx.CreateNew<Character>();
            caseChar.Name = "RealTest1";
            caseChar.Inventory = setupCtx.CreateNew<ItemStorage>();
            casePlayer.Characters.Add(caseChar);

            // 5. Renamed account that originally was seeded -> preserve untouched.
            var renamed = accounts.Single(a => a.LoginName == "test1");
            renamed.LoginName = "renamed_player";

            // 6. Simulate an existing pre-K0 database where this update has not run yet.
            var existingUpdate = (await setupCtx.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
                .FirstOrDefault(u => u.Key == typeof(RemoveDefaultTestAccountsUpdatePlugIn).GUID);
            if (existingUpdate is not null)
            {
                await setupCtx.DeleteAsync(existingUpdate).ConfigureAwait(false);
            }

            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            test1CharId = caseChar.GetId();
            test1VaultId = caseVault.GetId();
        }

        var recordedAudits = new List<TestAccountsCleanup.DeletedSeededAccount>();
        TestAccountsCleanup.AuditWriterAsync = entries =>
        {
            recordedAudits.AddRange(entries);
            return Task.CompletedTask;
        };

        var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
        var updateService = new DataUpdateService(provider, plugInManager);
        var updates = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        var k0Update = updates.OfType<RemoveDefaultTestAccountsUpdatePlugIn>().Single();

        await updateService.ApplyUpdatesAsync([k0Update], new Progress<(Guid, bool)>()).ConfigureAwait(false);

        using (var verifyCtx = provider.CreateNewContext())
        {
            var remaining = (await verifyCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();
            var logins = remaining.Select(a => a.LoginName).ToHashSet(StringComparer.Ordinal);

            Assert.That(logins.Contains("testgm2"), Is.False);
            Assert.That(logins.Contains("test400"), Is.False);
            Assert.That(logins.Contains("test2"), Is.False);

            // Deleted accounts' characters must also be gone.
            var allCharacters = (await verifyCtx.GetAsync<Character>().ConfigureAwait(false)).ToList();
            Assert.That(allCharacters.Any(c => deletedCharNames.Contains(c.Name)), Is.False);

            // Changed-password testgm stays, but GM rights are stripped.
            var keptGm = remaining.Single(a => a.LoginName == "testgm");
            Assert.That(keptGm.State, Is.EqualTo(AccountState.Normal));

            // Host, normal player, renamed account, and case-distinct "Test1" stay intact with their data.
            Assert.That(logins.Contains("test0"), Is.True);
            Assert.That(logins.Contains("realplayer"), Is.True);
            Assert.That(logins.Contains("renamed_player"), Is.True);
            var keptCasePlayer = remaining.Single(a => a.LoginName == "Test1");
            Assert.That(keptCasePlayer.Characters.Any(c => c.GetId() == test1CharId), Is.True);
            Assert.That(keptCasePlayer.Vault?.GetId(), Is.EqualTo(test1VaultId));
        }

        // Review notice persisted to HostSettings.
        var hostSettings = HostSettingsStore.TryLoad(TestAccountsCleanup.HostSettingsPathOverride!);
        Assert.That(hostSettings, Is.Not.Null);
        Assert.That(hostSettings!.TestAccountReviewAccounts, Is.EqualTo(new[] { "testgm" }));

        // Audit callback invoked inline during ApplyAsync for all 17 deleted accounts.
        Assert.That(recordedAudits, Has.Count.EqualTo(17));
        Assert.That(recordedAudits.Any(a => a.LoginName == "testgm2" && a.CharacterCount > 0), Is.True);

        // One-time update: marked done so mandatory updates no longer include it, and a second CleanupAsync deletes 0.
        var pendingAfter = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(pendingAfter.OfType<RemoveDefaultTestAccountsUpdatePlugIn>(), Is.Empty);
        using (var secondRunCtx = provider.CreateNewContext())
        {
            var secondResult = await TestAccountsCleanup.CleanupAsync(secondRunCtx).ConfigureAwait(false);
            Assert.That(secondResult.Deleted, Is.Empty);
            Assert.That(secondResult.ChangedPasswordAccounts, Is.EqualTo(new[] { "testgm" }));
        }
    }

    /// <summary>S4 audit: <see cref="TestAccountsCleanup.PersistReviewNotices"/> must not overwrite an existing unreadable settings file.</summary>
    [Test]
    public void PersistReviewNotices_RefusesToOverwriteUnreadableExistingSettings()
    {
        var path = TestAccountsCleanup.HostSettingsPathOverride!;
        const string corruptContent = "{ not valid json";
        File.WriteAllText(path, corruptContent);

        Assert.Throws<InvalidDataException>(() => TestAccountsCleanup.PersistReviewNotices(["testgm"], path));
        Assert.That(File.ReadAllText(path), Is.EqualTo(corruptContent), "existing settings file must remain untouched");
    }

    /// <summary>
    /// Runs the K0 cleanup against a real PostgreSQL database (<c>HNMO_TEST_POSTGRES</c>) to verify EF Core cascade
    /// deletion of accounts, characters, items, and vaults, plus <see cref="HNMO.Persistence.AdminAuth.AdminAuditEntry"/> persistence.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Postgres_UpdateDeletesSeededAccountsAndCascadesCharactersItemsVaultAndWritesAuditAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL K0 cascade deletion test.");
        }

        var dbName = $"hnmo_k0_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(baseConn);
        var dbConn = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={dbName};Command Timeout=120;";
        var maintenance = new NpgsqlConnectionStringBuilder(baseConn) { Database = "postgres" };

        await using (var conn = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        using var connScope = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(dbConn));
        try
        {
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
                .CreateInitialDataAsync(1, createTestAccounts: true)
                .ConfigureAwait(false);

            await using (var adminInit = new AdminPanelContext())
            {
                await adminInit.Database.MigrateAsync().ConfigureAwait(false);
            }

            var deletedAccountIds = new List<Guid>();
            var deletedCharacterIds = new List<Guid>();
            var deletedStorageIds = new List<Guid>();
            var deletedItemIds = new List<Guid>();

            GameConfiguration gameConfig;
            using (var cfgCtx = provider.CreateNewContext())
            {
                gameConfig = (await cfgCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            }

            using (var setupCtx = provider.CreateNewPlayerContext(gameConfig))
            {
                var accounts = (await setupCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();

                var testGm = accounts.Single(a => a.LoginName == "testgm");
                testGm.PasswordHash = BCrypt.Net.BCrypt.HashPassword("ChangedStrongPassword!99");

                // Seeded account test0 acts as host login.
                TestAccountsCleanup.HostLoginNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "test0" };

                // Rename seeded "test1" first and flush before inserting exact-case "Test1" so the PostgreSQL
                // case-insensitive unique index ix_account_login_name_lower does not reject the rename/insert pair.
                var renamed = accounts.Single(a => a.LoginName == "test1");
                renamed.LoginName = "renamed1";
                await setupCtx.SaveChangesAsync().ConfigureAwait(false);

                // Normal player & exact-case "Test1" (password "Test1") with character + vault.
                var realPlayer = setupCtx.CreateNew<Account>();
                realPlayer.LoginName = "realplayer";
                realPlayer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("realplayer-pass");
                realPlayer.State = AccountState.Normal;

                var casePlayer = setupCtx.CreateNew<Account>();
                casePlayer.LoginName = "Test1";
                casePlayer.PasswordHash = BCrypt.Net.BCrypt.HashPassword("Test1");
                casePlayer.State = AccountState.Normal;
                casePlayer.Vault = setupCtx.CreateNew<ItemStorage>();
                var caseChar = setupCtx.CreateNew<Character>();
                caseChar.Name = "RealTest1";
                caseChar.CharacterClass = gameConfig.CharacterClasses.First();
                caseChar.CurrentMap = gameConfig.Maps.First();
                caseChar.Inventory = setupCtx.CreateNew<ItemStorage>();
                casePlayer.Characters.Add(caseChar);

                // Collect IDs of accounts/characters/storages/items that must be cascade-deleted.
                foreach (var acc in accounts.Where(a => a.LoginName is not "test0" and not "renamed1" and not "testgm"))
                {
                    deletedAccountIds.Add(acc.GetId());
                    if (acc.Vault is not null)
                    {
                        deletedStorageIds.Add(acc.Vault.GetId());
                        foreach (var item in acc.Vault.Items)
                        {
                            deletedItemIds.Add(item.GetId());
                        }
                    }

                    foreach (var ch in acc.Characters)
                    {
                        deletedCharacterIds.Add(ch.GetId());
                        if (ch.Inventory is not null)
                        {
                            deletedStorageIds.Add(ch.Inventory.GetId());
                            foreach (var item in ch.Inventory.Items)
                            {
                                deletedItemIds.Add(item.GetId());
                            }
                        }
                    }
                }

                await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            // Remove K0 marker via configuration context so mandatory update runs on this pre-K0 database.
            using (var updateCfgCtx = provider.CreateNewContext())
            {
                var existingUpdate = (await updateCfgCtx.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
                    .FirstOrDefault(u => u.Key == typeof(RemoveDefaultTestAccountsUpdatePlugIn).GUID);
                if (existingUpdate is not null)
                {
                    await updateCfgCtx.DeleteAsync(existingUpdate).ConfigureAwait(false);
                    await updateCfgCtx.SaveChangesAsync().ConfigureAwait(false);
                }
            }

            Assert.That(deletedAccountIds, Has.Count.EqualTo(17));
            Assert.That(deletedCharacterIds, Is.Not.Empty);
            Assert.That(deletedStorageIds, Is.Not.Empty);
            Assert.That(deletedItemIds, Is.Not.Empty);

            TestAccountsCleanup.AuditWriterAsync = entries => Program.RecordTestAccountCleanupAuditAsync(entries);

            var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
            plugInManager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
            var updateService = new DataUpdateService(provider, plugInManager);
            var updates = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
            var k0Update = updates.OfType<RemoveDefaultTestAccountsUpdatePlugIn>().Single();
            await updateService.ApplyUpdatesAsync([k0Update], new Progress<(Guid, bool)>()).ConfigureAwait(false);

            // Verify in a completely fresh PersistenceContextProvider & AdminPanelContext.
            var freshProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            GameConfiguration freshGameConfig;
            using (var cfgCtx = freshProvider.CreateNewContext())
            {
                freshGameConfig = (await cfgCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            }

            using (var verifyCtx = freshProvider.CreateNewPlayerContext(freshGameConfig))
            {
                var remainingAccounts = (await verifyCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();
                var logins = remainingAccounts.Select(a => a.LoginName).ToHashSet(StringComparer.Ordinal);
                Assert.That(logins, Is.EquivalentTo(new[] { "test0", "testgm", "realplayer", "renamed1", "Test1" }));
                Assert.That(remainingAccounts.Single(a => a.LoginName == "testgm").State, Is.EqualTo(AccountState.Normal));
                Assert.That(remainingAccounts.Single(a => a.LoginName == "Test1").Characters, Has.Count.EqualTo(1));

                var remainingCharIds = (await verifyCtx.GetAsync<Character>().ConfigureAwait(false)).Select(c => c.GetId()).ToHashSet();
                var remainingStorageIds = (await verifyCtx.GetAsync<ItemStorage>().ConfigureAwait(false)).Select(s => s.GetId()).ToHashSet();
                var remainingItemIds = (await verifyCtx.GetAsync<Item>().ConfigureAwait(false)).Select(i => i.GetId()).ToHashSet();

                Assert.That(deletedCharacterIds.Any(remainingCharIds.Contains), Is.False, "Characters of deleted accounts must be gone.");
                Assert.That(deletedStorageIds.Any(remainingStorageIds.Contains), Is.False, "Vault/inventory ItemStorages of deleted accounts must be gone.");
                Assert.That(deletedItemIds.Any(remainingItemIds.Contains), Is.False, "Items of deleted accounts must be gone.");
            }

            await using (var adminVerify = new AdminPanelContext())
            {
                var auditRows = await adminVerify.AdminAuditEntries
                    .Where(e => e.Operation == "TestAccountCleanup")
                    .ToListAsync()
                    .ConfigureAwait(false);
                Assert.That(auditRows, Has.Count.EqualTo(17));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(maintenance.ConnectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE)";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
