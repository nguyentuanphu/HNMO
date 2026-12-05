// <copyright file="RbacModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>An RBAC role stored in the <c>admin</c> schema (<c>Role</c> table).</summary>
public class AdminRbacRole
{
    /// <summary>Gets or sets the role identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the unique role name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this role is built-in and cannot be deleted.</summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>Gets or sets when the role was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>A permission grant belonging to an <see cref="AdminRbacRole"/> (<c>RoleGrant</c> table).</summary>
public class AdminRoleGrant
{
    /// <summary>Gets or sets the role identifier.</summary>
    public Guid RoleId { get; set; }

    /// <summary>Gets or sets the permission identifier.</summary>
    public string PermissionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the granted level.</summary>
    public AdminPermissionLevel Level { get; set; }
}

/// <summary>Assigns an <see cref="AdminRbacRole"/> to an <see cref="AdminUser"/> (<c>UserRole</c> table).</summary>
public class AdminUserRole
{
    /// <summary>Gets or sets the user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the role identifier.</summary>
    public Guid RoleId { get; set; }
}

/// <summary>Assigns an <see cref="AdminRbacRole"/> to an <see cref="ApiKey"/> (<c>KeyRole</c> table).</summary>
public class AdminKeyRole
{
    /// <summary>Gets or sets the API key identifier.</summary>
    public Guid KeyId { get; set; }

    /// <summary>Gets or sets the role identifier.</summary>
    public Guid RoleId { get; set; }
}
