// <copyright file="ServerDisplayName.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.Interfaces;

/// <summary>Formats a numeric game server id as the server's human-readable name when registered.</summary>
public static class ServerDisplayName
{
    /// <summary>Returns the server description for <paramref name="serverId"/>, or <c>Server {serverId}</c> as fallback.</summary>
    /// <param name="services">The service provider.</param>
    /// <param name="serverId">The numeric server identifier.</param>
    /// <returns>The human-readable server label.</returns>
    public static string Format(IServiceProvider? services, int serverId)
    {
        if (services?.GetService(typeof(IList<IManageableServer>)) is IList<IManageableServer> servers)
        {
            var match = servers.FirstOrDefault(s => s.Id == serverId);
            if (match is not null && !string.IsNullOrWhiteSpace(match.Description))
            {
                return match.Description;
            }
        }

        return $"Server {serverId}";
    }
}
