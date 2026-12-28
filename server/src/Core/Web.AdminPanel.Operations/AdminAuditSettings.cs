// <copyright file="AdminAuditSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Audit and demo-mode settings for admin operations.</summary>
public sealed class AdminAuditSettings
{
    /// <summary>Gets a value indicating whether demo mode is enabled.</summary>
    public bool IsDemo { get; init; }

    /// <summary>Returns <c>true</c> only when <see cref="IsDemo"/> is enabled and no admin user exists yet.</summary>
    /// <param name="anyAdminUserExists">Whether any admin user exists.</param>
    /// <returns><c>true</c> in open demo mode.</returns>
    public bool IsOpenDemo(bool anyAdminUserExists) => this.IsDemo && !anyAdminUserExists;
}
