// <copyright file="AdminPanelAuthOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Configuration options for Admin Panel authentication (§2.4).</summary>
public sealed class AdminPanelAuthOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "AdminPanel:Auth";

    /// <summary>Gets or sets a value indicating whether two-factor authentication is required.</summary>
    public bool RequireTwoFactor { get; set; }

    /// <summary>Gets or sets the sliding cookie session timeout.</summary>
    public TimeSpan SessionTimeout { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Gets or sets the maximum failed sign-in attempts before lockout.</summary>
    public int MaxFailedAccessAttempts { get; set; } = 5;

    /// <summary>Gets or sets the account lockout duration.</summary>
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(5);
}
