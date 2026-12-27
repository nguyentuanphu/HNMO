// <copyright file="AdminPanelRateLimitOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using Microsoft.AspNetCore.Http;

/// <summary>Kestrel edge and fixed-window per-IP rate-limit defaults for the Admin Panel (§5.5, §6).</summary>
public sealed class AdminPanelRateLimitOptions
{
    /// <summary>Maximum request body size in bytes (32 MiB).</summary>
    public const long MaxRequestBodyBytes = 32L * 1024 * 1024;

    /// <summary>Maximum concurrent TCP connections.</summary>
    public const int MaxConcurrentConnections = 1_000;

    /// <summary>Maximum concurrent upgraded WebSocket connections.</summary>
    public const int MaxConcurrentUpgradedConnections = 500;

    /// <summary>Minimum request body data rate in bytes per second.</summary>
    public const double MinRequestBodyBytesPerSecond = 240;

    /// <summary>Per-minute limit for auth routes (<c>/auth/complete</c>, <c>/auth/logout</c>).</summary>
    public const int AuthRequestsPerMinute = 20;

    /// <summary>Per-minute limit for host control routes.</summary>
    public const int HostRequestsPerMinute = 60;

    /// <summary>Per-minute limit for host telemetry routes.</summary>
    public const int HostTelemetryRequestsPerMinute = 600;

    /// <summary>Per-minute limit for Blazor SignalR routes.</summary>
    public const int BlazorRequestsPerMinute = 300;

    /// <summary>Per-minute limit for general routes.</summary>
    public const int GeneralRequestsPerMinute = 240;

    /// <summary>Request headers timeout (15 seconds).</summary>
    public static readonly TimeSpan RequestHeadersTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Minimum request body data rate grace period (5 seconds).</summary>
    public static readonly TimeSpan MinRequestBodyGracePeriod = TimeSpan.FromSeconds(5);

    /// <summary>Classifies <paramref name="path"/> into a rate-limit bucket name (§5.5, §6).</summary>
    /// <param name="path">The request path.</param>
    /// <returns>The bucket name.</returns>
    public static string ClassifyBucket(PathString path)
    {
        var value = path.Value ?? string.Empty;
        if (value.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            return "unlimited";
        }

        if (value.StartsWith("/_content/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("/js/", StringComparison.OrdinalIgnoreCase))
        {
            return "static";
        }

        if (value.Equals("/auth/complete", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase))
        {
            return "auth";
        }

        if (value.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase))
        {
            return "blazor";
        }

        if (value.StartsWith("/api/host/telemetry", StringComparison.OrdinalIgnoreCase))
        {
            return "host-telemetry";
        }

        if (value.StartsWith("/api/host", StringComparison.OrdinalIgnoreCase))
        {
            return "host";
        }

        return "general";
    }
}
