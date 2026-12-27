// <copyright file="AdminOperationAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using HNMO.Persistence.AdminAuth;

/// <summary>Marks an admin operation method with its required role and read-only classification.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AdminOperationAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="AdminOperationAttribute"/> class.</summary>
    /// <param name="role">The required <see cref="AdminRole"/>.</param>
    public AdminOperationAttribute(AdminRole role)
        : this(role.ToString())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AdminOperationAttribute"/> class.</summary>
    /// <param name="role">The required role name.</param>
    public AdminOperationAttribute(string role)
    {
        this.Role = role;
    }

    /// <summary>Gets the required role name.</summary>
    public string Role { get; }

    /// <summary>Gets or sets a value indicating whether the operation is read-only.</summary>
    public bool ReadOnly { get; set; } = true;
}
