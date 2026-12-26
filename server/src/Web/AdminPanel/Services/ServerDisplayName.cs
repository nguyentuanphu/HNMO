// <copyright file="ServerDisplayName.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.Interfaces;

/// <summary>Formats a numeric game server id as the server's human-readable name with season context.</summary>
public static class ServerDisplayName
{
    /// <summary>Returns the season and server description for <paramref name="serverId"/>, or <c>{season} · Server {serverId}</c> as fallback.</summary>
    /// <param name="services">The service provider.</param>
    /// <param name="serverId">The numeric server identifier.</param>
    /// <param name="seasonKey">Optional season key override; defaults to <see cref="HnmoSeasonInstance.Current"/>.</param>
    /// <returns>The human-readable server label including season.</returns>
    public static string Format(IServiceProvider? services, int serverId, string? seasonKey = null)
    {
        var season = SeasonLabel(seasonKey ?? HnmoSeasonInstance.Current);
        string name = $"Server {serverId}";

        if (services?.GetService(typeof(IList<IManageableServer>)) is IList<IManageableServer> servers)
        {
            var match = servers.FirstOrDefault(s => s.Id == serverId);
            if (match is not null && !string.IsNullOrWhiteSpace(match.Description))
            {
                name = match.Description;
            }
        }

        return name.Contains(season, StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{season} · {name}";
    }

    private static string SeasonLabel(string? seasonKey) => seasonKey?.ToLowerInvariant() switch
    {
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => "Arena",
        HnmoSeasonInstance.Classic => "Classic 0.97d",
        _ => "Season 6.3",
    };
}
