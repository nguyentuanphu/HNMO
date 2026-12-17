// <copyright file="AdminHostBranding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Properties;

/// <summary>
/// Resolves the configured host server name for Admin Panel page titles while leaving HNMO attribution intact.
/// </summary>
internal static class AdminHostBranding
{
    /// <summary>Reads the active host brand name from <see cref="GameNamePlugIn"/> or falls back to <see cref="GameNameConfiguration.DefaultName"/>.</summary>
    /// <param name="services">The DI service provider.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The non-empty display name of the host server.</returns>
    public static async Task<string> ResolveHostNameAsync(IServiceProvider? services, CancellationToken cancellationToken = default)
    {
        if (services?.GetService(typeof(IPersistenceContextProvider)) is not IPersistenceContextProvider persistence)
        {
            return GameNameConfiguration.DefaultName;
        }

        try
        {
            // Unit tests often pass Mock.Of<IPersistenceContextProvider>(), where CreateNewTypedContext returns null.
            using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            if (context is null)
            {
                return GameNameConfiguration.DefaultName;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return GameNameConfiguration.DefaultName;
        }

        var settings = await PlugInSettings.ReadActiveAsync<GameNameConfiguration>(persistence, typeof(GameNamePlugIn), cancellationToken).ConfigureAwait(false);
        return settings?.Name?.Trim() is { Length: > 0 } configured
            ? configured
            : GameNameConfiguration.DefaultName;
    }

    /// <summary>Formats the browser document title for an Admin Panel screen.</summary>
    /// <param name="hostName">The resolved host server name.</param>
    /// <param name="pageTitle">Optional subpage title; empty uses the localized Admin suffix.</param>
    /// <returns>Formatted browser document title.</returns>
    public static string FormatDocumentTitle(string hostName, string? pageTitle = null)
    {
        var effectiveHost = string.IsNullOrWhiteSpace(hostName) ? GameNameConfiguration.DefaultName : hostName.Trim();
        return string.IsNullOrWhiteSpace(pageTitle)
            ? $"{effectiveHost} — {Resources.NavAdmin}"
            : $"{effectiveHost}: {pageTitle.Trim()}";
    }
}
