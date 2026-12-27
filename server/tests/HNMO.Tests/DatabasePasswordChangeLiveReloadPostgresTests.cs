// <copyright file="DatabasePasswordChangeLiveReloadPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Npgsql;

/// <summary>
/// Real-PostgreSQL tests verifying that when the host changes the database password via
/// <see cref="HostSettingsService.SaveAsync"/> without restarting the server process, new database
/// connections across all four seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) reload and
/// authenticate with the new password (even when <c>DB_ADMIN_PW</c> had been set at process start),
/// while the old password is rejected.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DatabasePasswordChangeLiveReloadPostgresTests
{
    private readonly List<string> _createdDatabases = [];
    private readonly List<string> _createdRoles = [];
    private string _baseConn = string.Empty;

    /// <summary>Ensures <c>HNMO_TEST_POSTGRES</c> is set before running live PostgreSQL password-reload tests.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run live PostgreSQL password reload tests.");
        }
    }

    /// <summary>Drops all temporary databases and roles created by this fixture.</summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            return;
        }

        await using var conn = new NpgsqlConnection(this._baseConn);
        await conn.OpenAsync().ConfigureAwait(false);
        foreach (var dbName in this._createdDatabases)
        {
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE);", conn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        foreach (var roleName in this._createdRoles)
        {
            await using var cmd = new NpgsqlCommand($"DROP ROLE IF EXISTS \"{roleName}\";", conn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Changing the database password in <see cref="HostSettingsService.SaveAsync"/> immediately updates
    /// new connections resolved through <see cref="ConfigFileDatabaseConnectionStringProvider"/> and
    /// live shared-store connection resolvers for every season, without restarting the running process.
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="withStaleProcessDbAdminPwEnv">Whether <c>DB_ADMIN_PW</c> was set to the old password at process startup.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix, false)]
    [TestCase(HnmoSeasonInstance.SeasonNine, false)]
    [TestCase(HnmoSeasonInstance.Arena, false)]
    [TestCase(HnmoSeasonInstance.Classic, false)]
    [TestCase(HnmoSeasonInstance.SeasonSix, true)]
    [TestCase(HnmoSeasonInstance.SeasonNine, true)]
    [TestCase(HnmoSeasonInstance.Arena, true)]
    [TestCase(HnmoSeasonInstance.Classic, true)]
    public async Task PasswordChangeInRunningServerReloadsNewConnectionsAcrossAllSeasonsAsync(
        string season,
        bool withStaleProcessDbAdminPwEnv)
    {
        const string oldPassword = "old-live-pw-1";
        const string newPassword = "new-live-pw-2";
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var roleName = $"hnmo_pw_{season}_{suffix}";
        var baseDb = $"hnmo_pwdb_{suffix}";
        var seasonDb = HnmoSeasonInstance.DatabaseNameFor(season, baseDb, splitSeasonSix: season == HnmoSeasonInstance.SeasonSix);

        this._createdRoles.Add(roleName);
        this._createdDatabases.Add(seasonDb);
        if (!string.Equals(seasonDb, baseDb, StringComparison.Ordinal))
        {
            this._createdDatabases.Add(baseDb);
        }

        var adminBuilder = new NpgsqlConnectionStringBuilder(this._baseConn);
        await using (var adminConn = new NpgsqlConnection(this._baseConn))
        {
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using (var createRole = new NpgsqlCommand($"CREATE ROLE \"{roleName}\" WITH LOGIN PASSWORD '{oldPassword}';", adminConn))
            {
                await createRole.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            foreach (var db in this._createdDatabases.Where(d => d.EndsWith(suffix, StringComparison.Ordinal) || d.Contains(suffix, StringComparison.Ordinal)).Distinct())
            {
                await using var createDb = new NpgsqlCommand($"CREATE DATABASE \"{db}\" OWNER \"{roleName}\";", adminConn);
                await createDb.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-pw-reload-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);

        var prevSettingsEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var prevSeasonEnv = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        var prevSplitEnv = Environment.GetEnvironmentVariable("HNMO_SPLIT_S6_DB");
        var prevSharedDbEnv = Environment.GetEnvironmentVariable("HNMO_SHARED_DB_NAME");
        var prevHostEnv = Environment.GetEnvironmentVariable("DB_HOST");
        var prevUserEnv = Environment.GetEnvironmentVariable("DB_ADMIN_USER");
        var prevPwEnv = Environment.GetEnvironmentVariable("DB_ADMIN_PW");

        try
        {
            var initialSettings = new HostSettings
            {
                DatabaseHost = adminBuilder.Host ?? "localhost",
                DatabasePort = adminBuilder.Port,
                DatabaseName = baseDb,
                DatabaseUser = roleName,
                DatabasePassword = oldPassword,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };
            HostSettingsStore.Save(settingsPath, initialSettings);

            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, season);
            Environment.SetEnvironmentVariable("HNMO_SPLIT_S6_DB", season == HnmoSeasonInstance.SeasonSix ? "1" : null);
            Environment.SetEnvironmentVariable("HNMO_SHARED_DB_NAME", baseDb);
            Environment.SetEnvironmentVariable("DB_HOST", null);
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", null);
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", withStaleProcessDbAdminPwEnv ? oldPassword : null);

            var provider = new ConfigFileDatabaseConnectionStringProvider();
            using var scope = ConnectionConfigurator.UseTemporarily(provider);

            var entityConnBefore = ConnectionConfigurator.GetConnectionString<EntityDataContext>();
            Assert.That(new NpgsqlConnectionStringBuilder(entityConnBefore).Password, Is.EqualTo(oldPassword));

            string ResolveShared() => ConnectionConfigurator.SharedDatabaseConnectionString(
                PersistenceContextProvider.ResolveConnectionString()!,
                ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>());
            var loginTickets = new PostgresSharedLoginTicketStore(ResolveShared(), ResolveShared);

            await using (var conn = new NpgsqlConnection(entityConnBefore))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = new NpgsqlCommand("SELECT 1;", conn);
                Assert.That(await cmd.ExecuteScalarAsync().ConfigureAwait(false), Is.EqualTo(1));
            }

            await loginTickets.AddAsync($"h-before-{suffix}", "alice", DateTimeOffset.UtcNow.AddMinutes(5)).ConfigureAwait(false);
            Assert.That(await loginTickets.TakeAsync($"h-before-{suffix}").ConfigureAwait(false), Is.Not.Null);

            string? hashBefore;
            await using (var adminConn = new NpgsqlConnection(this._baseConn))
            {
                await adminConn.OpenAsync().ConfigureAwait(false);
                await using var hashCmd = new NpgsqlCommand("SELECT rolpassword FROM pg_authid WHERE rolname = @role;", adminConn);
                hashCmd.Parameters.AddWithValue("role", roleName);
                hashBefore = (string?)await hashCmd.ExecuteScalarAsync().ConfigureAwait(false);
            }

            var updater = new RealPostgresRolePasswordUpdater(this._baseConn);
            var service = new HostSettingsService(tempDir, passwordUpdater: updater);
            var updatedSettings = service.Load();
            await service.SaveAsync(updatedSettings, newPassword, CancellationToken.None).ConfigureAwait(false);

            await using (var adminConn = new NpgsqlConnection(this._baseConn))
            {
                await adminConn.OpenAsync().ConfigureAwait(false);
                await using var hashCmd = new NpgsqlCommand("SELECT rolpassword FROM pg_authid WHERE rolname = @role;", adminConn);
                hashCmd.Parameters.AddWithValue("role", roleName);
                var hashAfter = (string?)await hashCmd.ExecuteScalarAsync().ConfigureAwait(false);
                Assert.That(hashAfter, Is.Not.Null.And.Not.EqualTo(hashBefore));
            }

            // Same running provider/process (never restarted): all new lookups must carry the new password.
            var entityConnAfter = ConnectionConfigurator.GetConnectionString<EntityDataContext>();
            var cfgConnAfter = ConnectionConfigurator.GetConnectionString<ConfigurationContext>();
            var adminConnAfter = ConnectionConfigurator.GetConnectionString<AdminPanelContext>();
            var resolvedAfter = PersistenceContextProvider.ResolveConnectionString();

            Assert.That(new NpgsqlConnectionStringBuilder(entityConnAfter).Password, Is.EqualTo(newPassword));
            Assert.That(new NpgsqlConnectionStringBuilder(cfgConnAfter).Username, Is.EqualTo("config"));
            Assert.That(new NpgsqlConnectionStringBuilder(adminConnAfter).Password, Is.EqualTo(newPassword));
            Assert.That(new NpgsqlConnectionStringBuilder(resolvedAfter).Password, Is.EqualTo(newPassword));
            if (withStaleProcessDbAdminPwEnv)
            {
                Assert.That(Environment.GetEnvironmentVariable("DB_ADMIN_PW"), Is.EqualTo(newPassword));
            }
            else
            {
                Assert.That(Environment.GetEnvironmentVariable("DB_ADMIN_PW"), Is.Null);
            }

            await using (var newConn = new NpgsqlConnection(entityConnAfter))
            {
                await newConn.OpenAsync().ConfigureAwait(false);
                await using var cmd = new NpgsqlCommand("SELECT 1;", newConn);
                Assert.That(await cmd.ExecuteScalarAsync().ConfigureAwait(false), Is.EqualTo(1));
            }

            await loginTickets.AddAsync($"h-after-{suffix}", "bob", DateTimeOffset.UtcNow.AddMinutes(5)).ConfigureAwait(false);
            var taken = await loginTickets.TakeAsync($"h-after-{suffix}").ConfigureAwait(false);
            Assert.That(taken?.LoginName, Is.EqualTo("bob"));

            // On PostgreSQL instances enforcing password auth (not local trust), opening with the old password must fail 28P01.
            var wrongBuilder = new NpgsqlConnectionStringBuilder(entityConnAfter) { Password = $"wrong-{Guid.NewGuid():N}", Pooling = false };
            var enforcesPasswords = false;
            try
            {
                await using var probeConn = new NpgsqlConnection(wrongBuilder.ToString());
                await probeConn.OpenAsync().ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == "28P01")
            {
                enforcesPasswords = true;
            }

            if (enforcesPasswords)
            {
                var oldBuilder = new NpgsqlConnectionStringBuilder(entityConnAfter) { Password = oldPassword, Pooling = false };
                var authFailure = Assert.ThrowsAsync<PostgresException>(async () =>
                {
                    await using var oldConn = new NpgsqlConnection(oldBuilder.ToString());
                    await oldConn.OpenAsync().ConfigureAwait(false);
                });
                Assert.That(authFailure!.SqlState, Is.EqualTo("28P01"));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevSettingsEnv);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, prevSeasonEnv);
            Environment.SetEnvironmentVariable("HNMO_SPLIT_S6_DB", prevSplitEnv);
            Environment.SetEnvironmentVariable("HNMO_SHARED_DB_NAME", prevSharedDbEnv);
            Environment.SetEnvironmentVariable("DB_HOST", prevHostEnv);
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", prevUserEnv);
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", prevPwEnv);
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class RealPostgresRolePasswordUpdater(string superuserConnString) : IDatabasePasswordUpdater
    {
        public async Task UpdatePasswordAsync(HostSettings settings, string newPassword, CancellationToken cancellationToken = default)
        {
            var effectiveUser = Environment.GetEnvironmentVariable("DB_ADMIN_USER")?.Trim() is { Length: > 0 } envUser
                ? envUser
                : settings.DatabaseUser;

            await using var conn = new NpgsqlConnection(superuserConnString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var safeUser = effectiveUser.Replace("\"", "\"\"", StringComparison.Ordinal);
            var safePassword = newPassword.Replace("'", "''", StringComparison.Ordinal);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"ALTER USER \"{safeUser}\" WITH PASSWORD '{safePassword}';";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DB_ADMIN_PW")))
            {
                Environment.SetEnvironmentVariable("DB_ADMIN_PW", newPassword);
            }

            ConnectionConfigurator.Reload();
        }
    }
}
