// <copyright file="AdminPanelContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Row = System.Collections.Generic.Dictionary<string, object>;

/// <summary>The context for the administration. Stands in for the HNMO original until it moves here, so that its connection and its tables are known.</summary>
/// <param name="options">The options.</param>
/// <remarks>The tables have no classes yet, as these belong to the original. The first migration is made from this model.</remarks>
public class AdminPanelContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>The name of the schema.</summary>
    public const string SchemaName = "admin";

    /// <summary>The name of the table with the applied migrations.</summary>
    public const string HistoryTableName = "__EFMigrationsHistory";

    /// <inheritdoc />
    /// <remarks>The links to the roles have no index of their own, as in the old database. All others are named below.</remarks>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(SchemaName);
        AddUsers(modelBuilder);
        AddAudit(modelBuilder);
        AddRoles(modelBuilder);
    }

    private static void AddUsers(ModelBuilder modelBuilder)
    {
        AddTable(modelBuilder, "AdminUser", user =>
        {
            AddText(user, "LoginName", 100);
            AddText(user, "NormalizedLoginName", 100);
            AddText(user, "PasswordHash");
            AddText(user, "Roles", 200);
            AddText(user, "SecurityStamp");
            AddText(user, "Email", 254).IsRequired(false);
            AddText(user, "ExternalLoginNotice", 512).IsRequired(false);
            AddText(user, "ProtectedAuthenticatorKey").IsRequired(false);
            AddText(user, "RecoveryCodeHashes").IsRequired(false);
            user.Property<int>("AccessFailedCount");
            user.Property<bool>("IsDisabled");
            user.Property<bool>("IsTwoFactorEnabled");
            user.Property<long>("LastAcceptedTotpStep");
            user.Property<DateTime>("CreatedAt");
            user.Property<DateTime?>("LastLoginAt");
            user.Property<DateTimeOffset?>("LockoutEnd");
            user.HasIndex("NormalizedLoginName").IsUnique();
        });

        AddTable(modelBuilder, "AdminUserExternalLogin", login =>
        {
            login.Property<Guid>("AdminUserId");
            AddText(login, "Provider", 32);
            AddText(login, "NormalizedEmail", 254);
            AddText(login, "ProviderSubject", 255).IsRequired(false);
            AddText(login, "VerifiedEmail", 254).IsRequired(false);
            login.Property<bool>("InvitePending").HasDefaultValue(false);
            login.Property<Guid?>("LinkedByUserId");
            login.Property<DateTime>("CreatedAtUtc");
            login.Property<DateTime?>("ConsumedAtUtc");
            login.Property<DateTime?>("ExpiresUtc");
            login.Property<DateTime?>("LastLoginAtUtc");
            login.Property<DateTime?>("LinkedAtUtc");
            login.HasOne("AdminUser", null).WithMany().HasForeignKey("AdminUserId").OnDelete(DeleteBehavior.Cascade);
            login.HasIndex("AdminUserId", "Provider").IsUnique();
            login.HasIndex("Provider", "NormalizedEmail").IsUnique();
            login.HasIndex("Provider", "ProviderSubject").IsUnique().HasFilter("\"ProviderSubject\" IS NOT NULL");
        });

        AddTable(modelBuilder, "ApiKey", key =>
        {
            AddText(key, "Name", 100);
            AddText(key, "KeyHash", 100);
            AddText(key, "KeyPrefix", 16);
            AddText(key, "Roles", 200);
            AddText(key, "AllowedToolGroups", 1000).HasDefaultValue(string.Empty);
            key.Property<bool>("IsDisabled");
            key.Property<DateTime>("CreatedAt");
            key.HasIndex("KeyHash").IsUnique();
        });
    }

    private static void AddAudit(ModelBuilder modelBuilder) => AddTable(modelBuilder, "AdminAuditEntry", entry =>
    {
        AddText(entry, "PrincipalId", 200);
        AddText(entry, "PrincipalName", 200);
        AddText(entry, "Frontend", 16);
        AddText(entry, "Operation", 100);
        AddText(entry, "ArgumentsJson", 16384);
        AddText(entry, "ResultJson", 16384);
        AddText(entry, "Outcome", 32);
        AddText(entry, "PrevHash", 64).HasDefaultValue(string.Empty);
        AddText(entry, "EntryHash", 64).HasDefaultValue(string.Empty);
        entry.Property<long>("ChainSequence").HasDefaultValue(0L);
        entry.Property<DateTime>("StartedAt");
        entry.Property<DateTime?>("CompletedAt");
        entry.HasIndex("ChainSequence").IsUnique().HasFilter("\"ChainSequence\" > 0");
        entry.HasIndex("StartedAt", "Id");
    });

    /// <summary>Adds the roles. BUG-EF-08: the model has the same keys and defaults as the database.</summary>
    /// <remarks>The database doesn't check the identifiers of users and keys, as the old one.</remarks>
    private static void AddRoles(ModelBuilder modelBuilder)
    {
        AddTable(modelBuilder, "Role", role =>
        {
            AddText(role, "Name", 64);
            AddText(role, "Description", 256).HasDefaultValue(string.Empty);
            role.Property<bool>("IsBuiltIn").HasDefaultValue(false);
            role.Property<DateTime>("CreatedAt");
            role.HasIndex("Name").IsUnique();
        });

        modelBuilder.SharedTypeEntity<Row>("RoleGrant", grant =>
        {
            grant.ToTable("RoleGrant");
            grant.Property<Guid>("RoleId");
            AddText(grant, "PermissionId", 64);
            grant.Property<int>("Level");
            grant.HasKey("RoleId", "PermissionId");
            AddRoleReference(grant);
        });
        AddOwnerOfRole(modelBuilder, "UserRole", "UserId");
        AddOwnerOfRole(modelBuilder, "KeyRole", "KeyId");
    }

    private static void AddOwnerOfRole(ModelBuilder modelBuilder, string name, string owner) => modelBuilder.SharedTypeEntity<Row>(name, link =>
    {
        link.ToTable(name);
        link.Property<Guid>(owner);
        link.Property<Guid>("RoleId");
        link.HasKey(owner, "RoleId");
        AddRoleReference(link);
    });

    private static void AddRoleReference(EntityTypeBuilder<Row> table)
        => table.HasOne("Role", null).WithMany().HasForeignKey("RoleId").OnDelete(DeleteBehavior.Cascade);

    private static void AddTable(ModelBuilder modelBuilder, string name, Action<EntityTypeBuilder<Row>> build) => modelBuilder.SharedTypeEntity<Row>(name, table =>
    {
        table.ToTable(name);
        table.Property<Guid>("Id").ValueGeneratedNever();
        table.HasKey("Id");
        build(table);
    });

    private static PropertyBuilder<string> AddText(EntityTypeBuilder<Row> table, string name, int? length = null)
    {
        var property = table.Property<string>(name).IsRequired();
        return length is { } value ? property.HasMaxLength(value) : property;
    }
}
