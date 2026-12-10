// <copyright file="SeededTestAccountsK0Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// K0 security tests: real installs create 0 test accounts, <c>-demo</c>/<c>HNMO_TEST_ACCOUNTS=1</c> keeps them,
/// and <see cref="RemoveDefaultTestAccountsUpdatePlugIn"/> deletes unchanged default-password test accounts while
/// stripping GM rights from modified ones and preserving host and normal player accounts.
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
        _ = TestAccountsCleanup.TakePendingAuditEntries();
    }

    /// <summary>Cleans up static test state and temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        TestAccountsCleanup.HostSettingsPathOverride = null;
        TestAccountsCleanup.HostLoginNames = null;
        _ = TestAccountsCleanup.TakePendingAuditEntries();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Non-demo start creates 0 accounts unless <c>HNMO_TEST_ACCOUNTS=1</c>; <c>-demo</c> keeps test accounts.</summary>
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
            var accounts = (await ctx.GetAsync<Account>().ConfigureAwait(false)).ToList();
            Assert.That(accounts, Is.Empty);
        }

        var demoProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(demoProvider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, Program.ShouldCreateTestAccounts(["-demo"], null))
            .ConfigureAwait(false);
        using (var ctx = demoProvider.CreateNewContext())
        {
            var accounts = (await ctx.GetAsync<Account>().ConfigureAwait(false)).ToList();
            Assert.That(accounts, Has.Count.EqualTo(20));
        }
    }

    /// <summary>
    /// Verifies that the one-time update deletes default-password seeded accounts, strips GM rights from
    /// changed-password seeded accounts, records notices &amp; audit entries, never touches host/player accounts,
    /// and marks itself applied so it runs only once.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task UpdateDeletesDefaultTestAccountsStripsGmOnChangedAndPreservesPlayersAndHostAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, createTestAccounts: true)
            .ConfigureAwait(false);

        using (var setupCtx = provider.CreateNewContext())
        {
            var accounts = (await setupCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();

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

            // 4. Renamed account that originally was seeded -> not in SeededLoginNames, preserve untouched.
            var renamed = accounts.Single(a => a.LoginName == "test1");
            renamed.LoginName = "renamed_player";

            // 5. Simulate an existing pre-K0 database where this update has not run yet.
            var existingUpdate = (await setupCtx.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
                .FirstOrDefault(u => u.Key == typeof(RemoveDefaultTestAccountsUpdatePlugIn).GUID);
            if (existingUpdate is not null)
            {
                await setupCtx.DeleteAsync(existingUpdate).ConfigureAwait(false);
            }

            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
        var updateService = new DataUpdateService(provider, plugInManager);
        var updates = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        var k0Update = updates.OfType<RemoveDefaultTestAccountsUpdatePlugIn>().Single();

        await updateService.ApplyUpdatesAsync([k0Update], new Progress<(Guid, bool)>()).ConfigureAwait(false);

        using (var verifyCtx = provider.CreateNewContext())
        {
            var remaining = (await verifyCtx.GetAsync<Account>().ConfigureAwait(false)).ToList();
            var logins = remaining.Select(a => a.LoginName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Default-password seeded accounts (e.g. testgm2, test400, test2..test9, quest1..3, socket, ancient, testunlock) are gone.
            Assert.That(logins.Contains("testgm2"), Is.False);
            Assert.That(logins.Contains("test400"), Is.False);
            Assert.That(logins.Contains("test2"), Is.False);

            // Changed-password testgm stays, but GM rights are stripped.
            var keptGm = remaining.Single(a => a.LoginName == "testgm");
            Assert.That(keptGm.State, Is.EqualTo(AccountState.Normal));

            // Host, normal player, and renamed account stay intact.
            Assert.That(logins.Contains("test0"), Is.True);
            Assert.That(logins.Contains("realplayer"), Is.True);
            Assert.That(logins.Contains("renamed_player"), Is.True);
        }

        // Review notice persisted to HostSettings.
        var hostSettings = HostSettingsStore.TryLoad(TestAccountsCleanup.HostSettingsPathOverride!);
        Assert.That(hostSettings, Is.Not.Null);
        Assert.That(hostSettings!.TestAccountReviewAccounts, Is.EqualTo(new[] { "testgm" }));

        // Audit entries queued for all 17 deleted default-password seeded accounts (20 - test0(host) - test1(renamed) - testgm(changed)).
        var audits = TestAccountsCleanup.TakePendingAuditEntries();
        Assert.That(audits, Has.Count.EqualTo(17));
        Assert.That(audits.Any(a => a.LoginName == "testgm2" && a.CharacterCount > 0), Is.True);

        // One-time update: marked done so mandatory updates no longer include it.
        var pendingAfter = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(pendingAfter.OfType<RemoveDefaultTestAccountsUpdatePlugIn>(), Is.Empty);
    }
}
