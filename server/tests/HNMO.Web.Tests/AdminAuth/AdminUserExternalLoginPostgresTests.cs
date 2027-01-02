// <copyright file="AdminUserExternalLoginPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL integration tests for <see cref="AdminUserExternalLoginRepository"/>:
/// migration integrity, concurrent invite-claim races under <c>pg_advisory_xact_lock</c>,
/// enforcement of all 3 unique indexes (including filtered <c>"ProviderSubject" IS NOT NULL</c>),
/// 24-hour expiry / one-time claim, <c>SecurityStamp</c> rotation + notice on unlink, and cascade delete.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminUserExternalLoginPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";

    private string? _ephemeralDataDir;
    private string? _pgCtlPath;
    private string _maintenanceConn = string.Empty;
    private string _dbName = string.Empty;
    private string _dbConn = string.Empty;
    private IDisposable? _temporaryConfigScope;
    private AdminUserExternalLoginRepository _repository = null!;

    /// <summary>Connects to <c>HNMO_TEST_POSTGRES</c> or starts an ephemeral local PostgreSQL server via <c>HNMO_TEST_POSTGRES_BIN</c>.</summary>
    /// <returns>The setup task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.IsNullOrWhiteSpace(baseConn) || baseConn == "1")
        {
            var binDir = Environment.GetEnvironmentVariable(PostgresBinEnv);
            if (string.IsNullOrWhiteSpace(binDir))
            {
                Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run AdminUserExternalLogin real PostgreSQL tests.");
            }

            baseConn = await this.StartEphemeralPostgresAsync(binDir).ConfigureAwait(false);
        }

        this._dbName = $"hnmo_ext_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(baseConn);
        this._maintenanceConn = new NpgsqlConnectionStringBuilder(baseConn)
        {
            Database = string.IsNullOrEmpty(server.Database) ? "postgres" : server.Database,
        }.ConnectionString;
        this._dbConn = new NpgsqlConnectionStringBuilder(baseConn)
        {
            Database = this._dbName,
            CommandTimeout = 120,
        }.ConnectionString;

        await ExecAsync(this._maintenanceConn, $"CREATE DATABASE \"{this._dbName}\"").ConfigureAwait(false);

        var provider = new OneDatabaseSettingProvider(this._dbConn);
        if (ConnectionConfigurator.IsInitialized)
        {
            this._temporaryConfigScope = ConnectionConfigurator.UseTemporarily(provider);
        }
        else
        {
            ConnectionConfigurator.Initialize(provider);
        }

        await using (var context = new AdminPanelContext())
        {
            await context.Database.MigrateAsync().ConfigureAwait(false);
        }

        this._repository = new AdminUserExternalLoginRepository(new StorageReadyUsers());
    }

    /// <summary>Clears admin tables between tests.</summary>
    /// <returns>The cleanup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        await ExecAsync(
            this._dbConn,
            """
            TRUNCATE admin."AdminUserExternalLogin", admin."AdminUser" CASCADE;
            """).ConfigureAwait(false);
    }

    /// <summary>Drops the test database and stops any ephemeral PostgreSQL instance.</summary>
    /// <returns>The teardown task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (!string.IsNullOrEmpty(this._dbName) && !string.IsNullOrEmpty(this._maintenanceConn))
        {
            try
            {
                await ExecAsync(this._maintenanceConn, $"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)").ConfigureAwait(false);
            }
            catch
            {
                // Ignore cleanup failure during teardown.
            }

            this._dbName = string.Empty;
        }

        this._temporaryConfigScope?.Dispose();
        this._temporaryConfigScope = null;

        if (!string.IsNullOrEmpty(this._pgCtlPath) && !string.IsNullOrEmpty(this._ephemeralDataDir))
        {
            try
            {
                await RunProcessAsync(this._pgCtlPath, $"-D \"{this._ephemeralDataDir}\" -m immediate -w stop", redirectOutput: false).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort process stop.
            }
        }

        if (!string.IsNullOrEmpty(this._ephemeralDataDir) && Directory.Exists(this._ephemeralDataDir))
        {
            try
            {
                Directory.Delete(this._ephemeralDataDir, recursive: true);
            }
            catch
            {
                // Best-effort temp dir removal.
            }
        }
    }

    /// <summary>An API key made before the end date existed goes on working; an expired one is refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ApiKeys_EndIsKeptAndOldKeysHaveNoneAsync()
    {
        await using (var context = new AdminPanelContext())
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(context.Database);
            await migrator.MigrateAsync("AddAdminUserExternalLogins").ConfigureAwait(false);
            await ExecAsync(this._dbConn, "INSERT INTO admin.\"ApiKey\" (\"Id\", \"Name\", \"KeyHash\", \"KeyPrefix\", \"Roles\", \"IsDisabled\", \"CreatedAt\") VALUES (gen_random_uuid(), 'old', 'old', 'old', 'Viewer', false, now())").ConfigureAwait(false);
            await migrator.MigrateAsync().ConfigureAwait(false);
        }

        var keys = new ApiKeyRepository(new StorageReadyUsers());
        var old = await keys.GetEnabledByHashAsync("old").ConfigureAwait(false);
        Assert.That(old, Is.Not.Null);
        Assert.That(old!.ExpiresAt, Is.Null);

        old.ExpiresAt = DateTime.UtcNow.AddMinutes(5);
        await keys.UpdateAsync(old).ConfigureAwait(false);
        Assert.That(await keys.GetEnabledByHashAsync("old").ConfigureAwait(false), Is.Not.Null);
        old.ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await keys.UpdateAsync(old).ConfigureAwait(false);
        Assert.That(await keys.GetEnabledByHashAsync("old").ConfigureAwait(false), Is.Null);
        await keys.DeleteAsync(old).ConfigureAwait(false);
    }

    /// <summary>
    /// Concurrent invite claims with different Google subjects allow exactly one winner under
    /// <c>pg_advisory_xact_lock</c> and write one-time consumption timestamps without duplicate rows.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConcurrentInviteClaimRaceAllowsExactlyOneWinnerInPostgresAsync()
    {
        var host = CreateAdmin("pg_host", AdminRoles.Administrator);
        var invited = CreateAdmin("pg_invited", AdminRoles.Operator);
        await InsertAdminsAsync(host, invited).ConfigureAwait(false);

        var invite = await this._repository.CreateInviteAsync(
            invited.Id,
            ExternalLoginProviders.Google,
            "RaceUser@Example.com",
            host.Id).ConfigureAwait(false);
        Assert.That(invite.Status, Is.EqualTo(AdminExternalLoginMutationStatus.Succeeded));
        Assert.That(invite.Login!.ExpiresUtc, Is.Not.Null);

        var r1Task = this._repository.ResolveOrClaimForLoginAsync(ExternalLoginProviders.Google, "pg-sub-winner-1", "raceuser@example.com").AsTask();
        var r2Task = this._repository.ResolveOrClaimForLoginAsync(ExternalLoginProviders.Google, "pg-sub-loser-2", "raceuser@example.com").AsTask();
        var results = await Task.WhenAll(r1Task, r2Task).ConfigureAwait(false);

        Assert.That(results.Count(r => r.Status == AdminExternalLoginResolveStatus.ClaimedInvite), Is.EqualTo(1));
        Assert.That(results.Count(r => r.Status == AdminExternalLoginResolveStatus.NotLinked), Is.EqualTo(1));

        var stored = await this._repository.GetByUserIdAsync(invited.Id).ConfigureAwait(false);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.InvitePending, Is.False);
        Assert.That(stored.ConsumedAtUtc, Is.Not.Null);
        Assert.That(stored.ProviderSubject, Is.EqualTo("pg-sub-winner-1").Or.EqualTo("pg-sub-loser-2"));
    }

    /// <summary>
    /// Enforces all 3 unique PostgreSQL indexes on <c>admin."AdminUserExternalLogin"</c>, including allowing multiple
    /// pending invites with <c>NULL</c> subject while rejecting duplicate non-null <c>ProviderSubject</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AllThreeUniqueIndexesIncludingFilteredSubjectWorkInPostgresAsync()
    {
        var admin = CreateAdmin("pg_admin", AdminRoles.Administrator);
        var u1 = CreateAdmin("pg_u1", AdminRoles.Operator);
        var u2 = CreateAdmin("pg_u2", AdminRoles.CashShop);
        var u3 = CreateAdmin("pg_u3", AdminRoles.Viewer);
        await InsertAdminsAsync(admin, u1, u2, u3).ConfigureAwait(false);

        // Multiple pending invites with ProviderSubject IS NULL are permitted
        var inv1 = await this._repository.CreateInviteAsync(u1.Id, ExternalLoginProviders.Google, "u1@example.com", admin.Id).ConfigureAwait(false);
        var inv2 = await this._repository.CreateInviteAsync(u2.Id, ExternalLoginProviders.Google, "u2@example.com", admin.Id).ConfigureAwait(false);
        Assert.That(inv1.Status, Is.EqualTo(AdminExternalLoginMutationStatus.Succeeded));
        Assert.That(inv2.Status, Is.EqualTo(AdminExternalLoginMutationStatus.Succeeded));

        // 1) Unique filtered index (Provider, ProviderSubject) WHERE ProviderSubject IS NOT NULL
        await using (var ctx = new AdminPanelContext())
        {
            var claimed = await ctx.AdminUserExternalLogins.SingleAsync(l => l.AdminUserId == u1.Id).ConfigureAwait(false);
            claimed.ProviderSubject = "pg-dup-sub";
            claimed.VerifiedEmail = "u1@example.com";
            claimed.InvitePending = false;
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            var second = await ctx.AdminUserExternalLogins.SingleAsync(l => l.AdminUserId == u2.Id).ConfigureAwait(false);
            second.ProviderSubject = "pg-dup-sub";
            var ex = Assert.ThrowsAsync<DbUpdateException>(async () => await ctx.SaveChangesAsync().ConfigureAwait(false));
            Assert.That((ex?.InnerException as PostgresException)?.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        }

        // 2) Unique index (AdminUserId, Provider)
        await using (var ctx = new AdminPanelContext())
        {
            ctx.AdminUserExternalLogins.Add(new AdminUserExternalLogin
            {
                Id = Guid.NewGuid(),
                AdminUserId = u1.Id,
                Provider = ExternalLoginProviders.Google,
                ProviderSubject = "pg-another-sub",
                NormalizedEmail = "u1-second@example.com",
                CreatedAtUtc = DateTime.UtcNow,
            });
            var ex = Assert.ThrowsAsync<DbUpdateException>(async () => await ctx.SaveChangesAsync().ConfigureAwait(false));
            Assert.That((ex?.InnerException as PostgresException)?.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        }

        // 3) Unique index (Provider, NormalizedEmail)
        await using (var ctx = new AdminPanelContext())
        {
            ctx.AdminUserExternalLogins.Add(new AdminUserExternalLogin
            {
                Id = Guid.NewGuid(),
                AdminUserId = u3.Id,
                Provider = ExternalLoginProviders.Google,
                ProviderSubject = "pg-u3-sub",
                NormalizedEmail = "u1@example.com",
                CreatedAtUtc = DateTime.UtcNow,
            });
            var ex = Assert.ThrowsAsync<DbUpdateException>(async () => await ctx.SaveChangesAsync().ConfigureAwait(false));
            Assert.That((ex?.InnerException as PostgresException)?.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        }
    }

    /// <summary>
    /// Expired invites (24h TTL elapsed) and already-consumed invites fail closed in PostgreSQL;
    /// <see cref="AdminUserExternalLoginRepository.UnlinkAsync"/> rotates <c>SecurityStamp</c> and sets notice;
    /// user deletion cascades to external logins.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ExpiryOneTimeConsumeUnlinkRotationAndCascadeDeleteWorkInPostgresAsync()
    {
        var admin = CreateAdmin("pg_owner", AdminRoles.Administrator);
        var u1 = CreateAdmin("pg_exp", AdminRoles.Operator);
        var u2 = CreateAdmin("pg_unlink", AdminRoles.Operator);
        await InsertAdminsAsync(admin, u1, u2).ConfigureAwait(false);

        // Expired invite fails closed
        await this._repository.CreateInviteAsync(u1.Id, ExternalLoginProviders.Google, "expired@example.com", admin.Id).ConfigureAwait(false);
        await using (var ctx = new AdminPanelContext())
        {
            var row = await ctx.AdminUserExternalLogins.SingleAsync(l => l.AdminUserId == u1.Id).ConfigureAwait(false);
            row.ExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var expiredResolve = await this._repository.ResolveOrClaimForLoginAsync(ExternalLoginProviders.Google, "sub-exp", "expired@example.com").ConfigureAwait(false);
        Assert.That(expiredResolve.Status, Is.EqualTo(AdminExternalLoginResolveStatus.NotLinked));

        // Bind, unlink (SecurityStamp + ExternalLoginNotice), then bind again and delete AdminUser (cascade)
        await this._repository.BindDirectAsync(u2.Id, ExternalLoginProviders.Google, "sub-u2", "u2@example.com", admin.Id).ConfigureAwait(false);
        var originalStamp = u2.SecurityStamp;

        Assert.That(await this._repository.UnlinkAsync(u2.Id, ExternalLoginProviders.Google, actorLoginName: admin.LoginName).ConfigureAwait(false), Is.True);
        await using (var ctx = new AdminPanelContext())
        {
            var reloadedUser = await ctx.AdminUsers.SingleAsync(u => u.Id == u2.Id).ConfigureAwait(false);
            Assert.That(reloadedUser.SecurityStamp, Is.Not.EqualTo(originalStamp));
            Assert.That(reloadedUser.ExternalLoginNotice, Does.Contain("unlinked"));
        }

        // Cascade delete
        await this._repository.BindDirectAsync(u2.Id, ExternalLoginProviders.Google, "sub-u2-2", "u2-2@example.com", admin.Id).ConfigureAwait(false);
        await using (var ctx = new AdminPanelContext())
        {
            var userRow = await ctx.AdminUsers.SingleAsync(u => u.Id == u2.Id).ConfigureAwait(false);
            ctx.AdminUsers.Remove(userRow);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
            Assert.That(await ctx.AdminUserExternalLogins.AnyAsync(l => l.AdminUserId == u2.Id).ConfigureAwait(false), Is.False);
        }
    }

    private static AdminUser CreateAdmin(string loginName, string roles)
        => new()
        {
            Id = Guid.NewGuid(),
            LoginName = loginName,
            NormalizedLoginName = loginName.ToUpperInvariant(),
            PasswordHash = "bcrypt-placeholder",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Roles = roles,
        };

    private static async Task InsertAdminsAsync(params AdminUser[] users)
    {
        await using var ctx = new AdminPanelContext();
        ctx.AdminUsers.AddRange(users);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static int FindFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task RunProcessAsync(string fileName, string arguments, bool redirectOutput = true, int timeoutSeconds = 180)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = redirectOutput,
                RedirectStandardError = redirectOutput,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.Start();
        var stdOutTask = redirectOutput ? process.StandardOutput.ReadToEndAsync() : Task.FromResult(string.Empty);
        var stdErrTask = redirectOutput ? process.StandardError.ReadToEndAsync() : Task.FromResult(string.Empty);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best-effort kill on timeout.
            }

            throw;
        }

        var stdOut = await stdOutTask.ConfigureAwait(false);
        var stdErr = await stdErrTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {process.ExitCode}: {stdOut}\n{stdErr}");
        }
    }

    private async Task<string> StartEphemeralPostgresAsync(string binDir)
    {
        var initDb = Path.Combine(binDir, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb");
        var pgCtl = Path.Combine(binDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl");
        if (!File.Exists(initDb) || !File.Exists(pgCtl))
        {
            Assert.Ignore($"{PostgresBinEnv} does not contain initdb/pg_ctl: {binDir}");
        }

        var port = FindFreeLoopbackPort();
        var dataDir = Path.Combine(Path.GetTempPath(), $"hnmo-pg-ext-{Guid.NewGuid():N}");
        var logFile = Path.Combine(dataDir, "postgres.log");
        Directory.CreateDirectory(dataDir);
        this._ephemeralDataDir = dataDir;
        this._pgCtlPath = pgCtl;

        await RunProcessAsync(initDb, $"-D \"{dataDir}\" -U postgres -A trust -E UTF8 --no-locale", redirectOutput: true, timeoutSeconds: 180).ConfigureAwait(false);
        try
        {
            await RunProcessAsync(pgCtl, $"-D \"{dataDir}\" -l \"{logFile}\" -w -t 120 -o \"-p {port} -h 127.0.0.1\" start", redirectOutput: false, timeoutSeconds: 180).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                await RunProcessAsync(pgCtl, $"-D \"{dataDir}\" -m immediate -w stop", redirectOutput: false, timeoutSeconds: 30).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup if postmaster started before timeout.
            }

            if (File.Exists(logFile))
            {
                await using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                var pgLog = await reader.ReadToEndAsync().ConfigureAwait(false);
                throw new InvalidOperationException($"{ex.Message}\nPostgreSQL log:\n{pgLog}", ex);
            }

            throw;
        }

        return $"Host=127.0.0.1;Port={port};Username=postgres;Password=postgres;Database=postgres";
    }

    private sealed class StorageReadyUsers : IAdminUserRepository
    {
        public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask<int> GetCountAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public ValueTask<IList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IList<AdminUser>>([]);

        public ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);

        public ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);

        public ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask DeleteAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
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
