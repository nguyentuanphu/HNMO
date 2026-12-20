// <copyright file="AdminPanelContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

/// <summary>
/// The context which holds the users of the admin panel.
/// </summary>
/// <remarks>
/// It uses an own schema, an own migration history and an own set of migrations.
/// That's on purpose: The admin panel needs its users before the game database exists,
/// because it's the tool which creates the game database in the first place.
/// None of the game server database roles (account, config, guild, friend) gets access
/// to this schema, so a game server process can't read or overwrite an admin password hash.
/// </remarks>
public class AdminPanelContext : DbContext
{
    /// <summary>
    /// Gets or sets an optional explicit connection string overriding the configured connection
    /// (used to migrate a temporary database during snapshot restore without touching live).
    /// </summary>
    internal string? ConnectionStringOverride { get; set; }

    /// <summary>
    /// Gets or sets the admin panel users.
    /// </summary>
    public DbSet<AdminUser> AdminUsers { get; set; } = null!;

    /// <summary>
    /// Gets or sets the API keys of the public API.
    /// </summary>
    public DbSet<ApiKey> ApiKeys { get; set; } = null!;

    /// <summary>Gets or sets the administrative audit trail.</summary>
    public DbSet<AdminAuditEntry> AdminAuditEntries { get; set; } = null!;

    /// <summary>Gets or sets the RBAC roles.</summary>
    public DbSet<AdminRbacRole> Roles { get; set; } = null!;

    /// <summary>Gets or sets the RBAC role grants.</summary>
    public DbSet<AdminRoleGrant> RoleGrants { get; set; } = null!;

    /// <summary>Gets or sets the RBAC user role assignments.</summary>
    public DbSet<AdminUserRole> UserRoles { get; set; } = null!;

    /// <summary>Gets or sets the RBAC API key role assignments.</summary>
    public DbSet<AdminKeyRole> KeyRoles { get; set; } = null!;

    /// <summary>Gets or sets the explicit external login bindings and pending admin invitations.</summary>
    public DbSet<AdminUserExternalLogin> AdminUserExternalLogins { get; set; } = null!;

    /// <summary>
    /// Opens a PostgreSQL transaction serialized behind the admin-panel advisory lock.
    /// Uses <c>ReadCommitted</c> rather than <c>Serializable</c> because PostgreSQL takes a
    /// serializable snapshot before evaluating <c>pg_advisory_xact_lock</c>, which raises 40001.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The started PostgreSQL transaction, or <see langword="null"/> for non-PostgreSQL providers.</returns>
    internal async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> BeginSerializedMutationAsync(System.Threading.CancellationToken cancellationToken = default)
    {
        if (!this.Database.IsNpgsql())
        {
            return null;
        }

        var tx = await this.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await this.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(728391045)", cancellationToken).ConfigureAwait(false);
        return tx;
    }

    /// <summary>
    /// K3: every final audit entry is sealed into the hash chain here, whoever writes it (the audit repository, RBAC
    /// changes, the startup clean-up). The chain head is read under its own advisory lock inside a transaction, so two
    /// writers can never take the same place in the chain.
    /// </summary>
    /// <inheritdoc />
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, System.Threading.CancellationToken cancellationToken = default)
    {
        var toSeal = this.AuditEntriesToSeal();
        if (toSeal.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        var ownTransaction = this.Database.CurrentTransaction is null
            ? await this.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false)
            : null;
        try
        {
            await this.Database.ExecuteSqlRawAsync(AuditChainLockSql, cancellationToken).ConfigureAwait(false);
            var head = await this.AdminAuditEntries.AsNoTracking()
                .Where(e => e.ChainSequence > 0)
                .OrderByDescending(e => e.ChainSequence)
                .Select(e => new { e.ChainSequence, e.EntryHash })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            SealAll(toSeal, head?.ChainSequence ?? 0, head?.EntryHash ?? string.Empty);
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
            if (ownTransaction is not null)
            {
                await ownTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        catch
        {
            foreach (var entry in toSeal)
            {
                Unseal(entry);
            }

            throw;
        }
        finally
        {
            if (ownTransaction is not null)
            {
                await ownTransaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc cref="SaveChangesAsync(bool, System.Threading.CancellationToken)"/>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var toSeal = this.AuditEntriesToSeal();
        if (toSeal.Count == 0)
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        using var ownTransaction = this.Database.CurrentTransaction is null
            ? this.Database.BeginTransaction(System.Data.IsolationLevel.ReadCommitted)
            : null;
        try
        {
            this.Database.ExecuteSqlRaw(AuditChainLockSql);
            var head = this.AdminAuditEntries.AsNoTracking()
                .Where(e => e.ChainSequence > 0)
                .OrderByDescending(e => e.ChainSequence)
                .Select(e => new { e.ChainSequence, e.EntryHash })
                .FirstOrDefault();
            SealAll(toSeal, head?.ChainSequence ?? 0, head?.EntryHash ?? string.Empty);
            var result = base.SaveChanges(acceptAllChangesOnSuccess);
            ownTransaction?.Commit();
            return result;
        }
        catch
        {
            foreach (var entry in toSeal)
            {
                Unseal(entry);
            }

            throw;
        }
    }

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        if (this.ConnectionStringOverride is { Length: > 0 } connectionOverride)
        {
            optionsBuilder.ConfigureWarnings(a => a.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
            optionsBuilder.UseNpgsql(
                connectionOverride,
                options => options.MigrationsHistoryTable(HistoryRepository.DefaultTableName, SchemaNames.AdminPanel));
            optionsBuilder.ReplaceService<IMigrationsSqlGenerator, MyNpgsqlMigrationsSqlGenerator>();
            optionsBuilder.ReplaceService<IModelCacheKeyFactory, MyModelCacheKeyFactory>();
            return;
        }

        this.Configure(optionsBuilder);

        // The migration history of this context lives in its own schema, so it doesn't
        // interfere with the migrations of the game database.
        optionsBuilder.UseNpgsql(
            ConnectionConfigurator.GetConnectionString<AdminPanelContext>(),
            options => options.MigrationsHistoryTable(HistoryRepository.DefaultTableName, SchemaNames.AdminPanel));
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(SchemaNames.AdminPanel);
        modelBuilder.Entity<AdminUser>(entity =>
        {
            entity.ToTable(nameof(AdminUser), SchemaNames.AdminPanel);
            entity.HasKey(u => u.Id);
            entity.Property(u => u.LoginName).IsRequired().HasMaxLength(100);
            entity.Property(u => u.NormalizedLoginName).IsRequired().HasMaxLength(100);
            entity.HasIndex(u => u.NormalizedLoginName).IsUnique();
            entity.Property(u => u.Email).HasMaxLength(254);
            entity.Property(u => u.PasswordHash).IsRequired();
            entity.Property(u => u.SecurityStamp).IsRequired();
            entity.Property(u => u.Roles).IsRequired().HasMaxLength(200);
            entity.Property(u => u.ExternalLoginNotice).HasMaxLength(512);
        });

        modelBuilder.Entity<ApiKey>(entity =>
        {
            entity.ToTable(nameof(ApiKey), SchemaNames.AdminPanel);
            entity.HasKey(k => k.Id);
            entity.Property(k => k.Name).IsRequired().HasMaxLength(100);
            entity.Property(k => k.KeyHash).IsRequired().HasMaxLength(100);
            entity.HasIndex(k => k.KeyHash).IsUnique();
            entity.Property(k => k.KeyPrefix).IsRequired().HasMaxLength(16);
            entity.Property(k => k.Roles).IsRequired().HasMaxLength(200);
            entity.Property(k => k.AllowedToolGroups).IsRequired().HasMaxLength(1000).HasDefaultValue(string.Empty);
        });

        modelBuilder.Entity<AdminAuditEntry>(entity =>
        {
            entity.ToTable(nameof(AdminAuditEntry), SchemaNames.AdminPanel);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PrincipalId).IsRequired().HasMaxLength(200);
            entity.Property(e => e.PrincipalName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Frontend).IsRequired().HasMaxLength(16);
            entity.Property(e => e.Operation).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ArgumentsJson).IsRequired().HasMaxLength(16384);
            entity.Property(e => e.ResultJson).IsRequired().HasMaxLength(16384);
            entity.Property(e => e.Outcome).IsRequired().HasMaxLength(32);
            entity.Property(e => e.PrevHash).IsRequired().HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.EntryHash).IsRequired().HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.ChainSequence).HasDefaultValue(0L);
            entity.HasIndex(e => new { e.StartedAt, e.Id });

            // K3: one row per place in the chain. Unsealed rows (pending, or older than the chain) all have 0, so only
            // sealed rows are unique (migration AddAdminAuditChainGuards).
            entity.HasIndex(e => e.ChainSequence).IsUnique().HasFilter("\"ChainSequence\" > 0");
        });

        modelBuilder.Entity<AdminRbacRole>(entity =>
        {
            entity.ToTable("Role", SchemaNames.AdminPanel);
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Name).IsRequired().HasMaxLength(64);
            entity.HasIndex(r => r.Name).IsUnique();
            entity.Property(r => r.Description).HasMaxLength(256);
        });

        modelBuilder.Entity<AdminRoleGrant>(entity =>
        {
            entity.ToTable("RoleGrant", SchemaNames.AdminPanel);
            entity.HasKey(g => new { g.RoleId, g.PermissionId });
            entity.Property(g => g.PermissionId).IsRequired().HasMaxLength(64);
        });

        modelBuilder.Entity<AdminUserRole>(entity =>
        {
            entity.ToTable("UserRole", SchemaNames.AdminPanel);
            entity.HasKey(ur => new { ur.UserId, ur.RoleId });
        });

        modelBuilder.Entity<AdminKeyRole>(entity =>
        {
            entity.ToTable("KeyRole", SchemaNames.AdminPanel);
            entity.HasKey(kr => new { kr.KeyId, kr.RoleId });
        });

        modelBuilder.Entity<AdminUserExternalLogin>(entity =>
        {
            entity.ToTable(nameof(AdminUserExternalLogin), SchemaNames.AdminPanel);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Provider).IsRequired().HasMaxLength(32);
            entity.Property(e => e.ProviderSubject).HasMaxLength(255);
            entity.Property(e => e.NormalizedEmail).IsRequired().HasMaxLength(254);
            entity.Property(e => e.VerifiedEmail).HasMaxLength(254);
            entity.Property(e => e.InvitePending).HasDefaultValue(false);
            entity.Property(e => e.ExpiresUtc);
            entity.Property(e => e.ConsumedAtUtc);
            entity.HasOne<AdminUser>()
                .WithMany()
                .HasForeignKey(e => e.AdminUserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.Provider, e.ProviderSubject })
                .IsUnique()
                .HasFilter("\"ProviderSubject\" IS NOT NULL");
            entity.HasIndex(e => new { e.AdminUserId, e.Provider })
                .IsUnique();
            entity.HasIndex(e => new { e.Provider, e.NormalizedEmail })
                .IsUnique();
        });
    }

    /// <summary>The advisory lock that guards the head of the audit hash chain (K3). Different from the admin mutation lock.</summary>
    private const string AuditChainLockSql = "SELECT pg_advisory_xact_lock(728391046)";

    private static void SealAll(IReadOnlyList<AdminAuditEntry> entries, long headSequence, string headHash)
    {
        foreach (var entry in entries)
        {
            AdminAuditHashChain.Seal(entry, headSequence, headHash);
            headSequence = entry.ChainSequence;
            headHash = entry.EntryHash;
        }
    }

    private static void Unseal(AdminAuditEntry entry)
    {
        entry.ChainSequence = 0;
        entry.PrevHash = string.Empty;
        entry.EntryHash = string.Empty;
    }

    private System.Collections.Generic.List<AdminAuditEntry> AuditEntriesToSeal()
        => this.ChangeTracker.Entries<AdminAuditEntry>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified && AdminAuditHashChain.NeedsSeal(e.Entity))
            .Select(e => e.Entity)
            .OrderBy(e => e.StartedAt)
            .ThenBy(e => e.Id)
            .ToList();
}
