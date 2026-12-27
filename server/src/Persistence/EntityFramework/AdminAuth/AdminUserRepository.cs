// <copyright file="AdminUserRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// Implementation of the <see cref="IAdminUserRepository"/> which stores the users
/// in the <c>admin</c> schema of the configured PostgreSQL database.
/// </summary>
public sealed class AdminUserRepository : IAdminUserRepository, IDisposable
{
    /// <summary>
    /// The time after which a connection attempt to the database server is given up.
    /// </summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The time after which the creation of the schema is given up.
    /// </summary>
    private static readonly TimeSpan MigrationTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The time to wait before the storage is probed again after a failed attempt.
    /// </summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private readonly ILogger<AdminUserRepository> _logger;
    private readonly AsyncLock _storageLock = new();
    private readonly SetupService _setupService;
    private bool _isStorageReady;
    private DateTime _nextProbeAt = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminUserRepository"/> class.
    /// </summary>
    /// <param name="setupService">The setup service.</param>
    /// <param name="logger">The logger.</param>
    public AdminUserRepository(SetupService setupService, ILogger<AdminUserRepository> logger)
    {
        this._logger = logger;
        this._setupService = setupService;
        this._setupService.DatabaseInitialized += this.OnDatabaseInitializedAsync;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._setupService.DatabaseInitialized -= this.OnDatabaseInitializedAsync;
    }

    /// <inheritdoc />
    public async ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default)
    {
        if (this._isStorageReady)
        {
            return true;
        }

        // The authorization of every request asks whether a user exists, so a database which is not
        // reachable must not be retried on each of them - otherwise the whole panel waits for a
        // connection which is going to time out anyway.
        if (DateTime.UtcNow < this._nextProbeAt)
        {
            return false;
        }

        using var l = await this._storageLock.LockAsync(cancellationToken).ConfigureAwait(false);
        if (this._isStorageReady)
        {
            return true;
        }

        if (DateTime.UtcNow < this._nextProbeAt)
        {
            return false;
        }

        try
        {
            await using var context = new AdminPanelContext();

            // Connecting is checked separately and with a short timeout, because the configured
            // command timeout of the connection string is far too long to block a request on.
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(ConnectTimeout);
            if (await context.Database.CanConnectAsync(connectCts.Token).ConfigureAwait(false))
            {
                using var migrationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                migrationCts.CancelAfter(MigrationTimeout);
                var connString = context.Database.GetConnectionString()
                    ?? ConnectionConfigurator.GetConnectionString<AdminPanelContext>();

                if (context.Database.IsNpgsql() && !string.IsNullOrWhiteSpace(connString))
                {
                    await using var adminConn = new Npgsql.NpgsqlConnection(connString);
                    await adminConn.OpenAsync(migrationCts.Token).ConfigureAwait(false);
                    var tablesPresent = await PostgresBootstrap.AreTablesPresentAsync(adminConn, migrationCts.Token, PostgresBootstrap.AdminRbacTableNames).ConfigureAwait(false);
                    var hasPending = (await context.Database.GetPendingMigrationsAsync(migrationCts.Token).ConfigureAwait(false)).Any();
                    if (tablesPresent && !hasPending && await context.Roles.AnyAsync(migrationCts.Token).ConfigureAwait(false))
                    {
                        this._isStorageReady = true;
                        return true;
                    }

                    if ((!tablesPresent || hasPending)
                        && !await PostgresBootstrap.CanCreateSchemaObjectsAsync(adminConn, migrationCts.Token, "admin").ConfigureAwait(false))
                    {
                        return false;
                    }
                }

                if (!string.IsNullOrWhiteSpace(connString))
                {
                    await DatabaseMigrationLockKey.WithLockAsync(
                        connString,
                        DatabaseMigrationLockKey.MigrationPurpose,
                        async _ =>
                        {
                            await context.Database.MigrateAsync(migrationCts.Token).ConfigureAwait(false);
                            await AdminRbacMigration.EnsureReadyAndMigratedAsync(context, migrationCts.Token).ConfigureAwait(false);
                        },
                        migrationCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await context.Database.MigrateAsync(migrationCts.Token).ConfigureAwait(false);
                    await AdminRbacMigration.EnsureReadyAndMigratedAsync(context, migrationCts.Token).ConfigureAwait(false);
                }

                this._isStorageReady = true;
            }
        }
        catch (Exception ex)
        {
            // This is an expected state before the database server is reachable or the database has been created.
            // The admin panel then falls back to the configured bootstrap user.
            this._logger.LogInformation(ex, "The admin user storage is not available (yet).");
        }
        finally
        {
            if (!this._isStorageReady)
            {
                this._nextProbeAt = DateTime.UtcNow + RetryDelay;
            }
        }

        return this._isStorageReady;
    }

    /// <inheritdoc />
    public async ValueTask<int> GetCountAsync(CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        await using var context = new AdminPanelContext();
        return await context.AdminUsers.CountAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return new List<AdminUser>();
        }

        await using var context = new AdminPanelContext();
        return await context.AdminUsers
            .AsNoTracking()
            .OrderBy(u => u.LoginName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await using var context = new AdminPanelContext();
        return await context.AdminUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, CancellationToken cancellationToken = default)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await using var context = new AdminPanelContext();
        return await context.AdminUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.NormalizedLoginName == normalizedLoginName, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        await using var context = new AdminPanelContext();
        context.AdminUsers.Add(user);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        await using var context = new AdminPanelContext();
        context.AdminUsers.Update(user);

        // Only TryAdvanceTotpStepAsync may change it, otherwise a stale user could set it back.
        context.Entry(user).Property(u => u.LastAcceptedTotpStep).IsModified = false;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        // A single conditional UPDATE: of concurrent attempts with the same step, the database lets only one through.
        await using var context = new AdminPanelContext();
        var updatedRows = await context.AdminUsers
            .Where(u => u.Id == userId && u.LastAcceptedTotpStep < step)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.LastAcceptedTotpStep, step), cancellationToken)
            .ConfigureAwait(false);
        return updatedRows == 1;
    }

    /// <inheritdoc />
    public async ValueTask DeleteAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        await using var context = new AdminPanelContext();
        context.AdminUsers.Remove(user);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminUserMutationResult> TrySetRoleAsync(Guid userId, string roles, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var user = await context.AdminUsers.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AdminUserMutationResult.NotFound;
        }

        var wasActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(user.Roles);
        var willBeActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(roles);
        if (wasActiveAdmin && !willBeActiveAdmin)
        {
            var all = await context.AdminUsers.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            var activeAdmins = all.Count(u => !u.IsDisabled && u.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(u.Roles));
            if (activeAdmins <= 1)
            {
                return AdminUserMutationResult.LastAdministrator;
            }
        }

        user.Roles = roles;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return AdminUserMutationResult.Succeeded;
    }

    /// <inheritdoc />
    public async ValueTask<AdminUserMutationResult> TryDeleteAsync(Guid userId, Guid? actingUserId, CancellationToken cancellationToken = default)
    {
        await this.EnsureAvailableStorageAsync(cancellationToken).ConfigureAwait(false);

        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);

        var user = await context.AdminUsers.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AdminUserMutationResult.NotFound;
        }

        var isActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(user.Roles);
        if (isActiveAdmin)
        {
            var all = await context.AdminUsers.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            var activeAdmins = all.Count(u => !u.IsDisabled && u.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(u.Roles));
            if (activeAdmins <= 1)
            {
                return AdminUserMutationResult.LastAdministrator;
            }

            if (actingUserId == userId)
            {
                return AdminUserMutationResult.CannotDeleteSelf;
            }
        }

        context.AdminUsers.Remove(user);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return AdminUserMutationResult.Succeeded;
    }

    private async ValueTask EnsureAvailableStorageAsync(CancellationToken cancellationToken)
    {
        if (!await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The admin user storage is not available. Please check the database connection.");
        }
    }

    private ValueTask OnDatabaseInitializedAsync()
    {
        this._isStorageReady = false;
        return ValueTask.CompletedTask;
    }
}
