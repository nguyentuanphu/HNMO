// <copyright file="AdminPanelContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;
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

    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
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
            entity.HasIndex(e => new { e.StartedAt, e.Id });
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
    }
}
