// <copyright file="AdminAuditSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Host-owned audit policy for the explicit in-memory demo deployment.</summary>
public sealed class AdminAuditSettings
{
    /// <summary>Gets a value indicating whether panel actions use a non-durable log audit in demo mode.</summary>
    public bool IsDemo { get; init; }

    /// <summary>
    /// Returns whether the panel is open without a sign-in: only the in-memory demo, and only while no admin user
    /// exists. The panel's access check and the K3 host checks both use this one rule.
    /// </summary>
    /// <param name="anyAdminUserExists">Whether any admin user exists.</param>
    /// <returns><see langword="true"/> when the anonymous user may act as the host.</returns>
    public bool IsOpenDemo(bool anyAdminUserExists) => this.IsDemo && !anyAdminUserExists;
}
