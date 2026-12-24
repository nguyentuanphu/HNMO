// <copyright file="AdminPanelRateLimitOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>
/// Options controlling rate limits for the admin panel authentication, host-setup, and interactive circuit routes.
/// </summary>
public sealed class AdminPanelRateLimitOptions
{
    /// <summary>Gets or sets the maximum number of requests allowed per window to auth endpoints (<c>/login</c> POST, <c>/auth/signin</c>, <c>/auth/signout</c>).</summary>
    public int AuthPermitsPerWindow { get; set; } = 20;

    /// <summary>Gets or sets the maximum number of requests allowed per window to host-setup and non-telemetry internal endpoints.</summary>
    public int HostSetupPermitsPerWindow { get; set; } = 60;

    /// <summary>Gets or sets the maximum number of requests allowed per window to internal read/telemetry endpoints (<c>/api/internal/host-window/snapshot</c>, <c>/api/internal/endpoints</c>).</summary>
    public int HostTelemetryPermitsPerWindow { get; set; } = 600;

    /// <summary>Gets or sets the maximum number of requests allowed per window to the Blazor Server circuit endpoint (<c>/_blazor</c>).</summary>
    public int InteractivePermitsPerWindow { get; set; } = 300;

    /// <summary>Gets or sets the maximum number of requests allowed per window to general routes not covered by tighter limiters.</summary>
    public int GeneralPermitsPerWindow { get; set; } = 240;

    /// <summary>Gets or sets the maximum number of files per window which the 3D world editor may load. One visit loads about 200.</summary>
    public int WorldEditorFilePermitsPerWindow { get; set; } = 2000;

    /// <summary>Gets or sets the rate-limit window duration.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}
