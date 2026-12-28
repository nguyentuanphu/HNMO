// <copyright file="ServerInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// The state info about a server.
/// </summary>
public record ServerInfo(ushort Id, string Description, int CurrentConnections, int MaximumConnections, int? HumanConnections = null)
{
    /// <summary>
    /// Gets or sets the count of current connections.
    /// </summary>
    /// <remarks>
    /// For a game server, these are the logged in players, which are limited by <see cref="MaximumConnections"/>.
    /// </remarks>
    public int CurrentConnections { get; set; } = CurrentConnections;

    /// <summary>
    /// Gets or sets the count of logged-in human connections, excluding bots, when reported by the game server.
    /// </summary>
    public int? HumanConnections { get; set; } = HumanConnections;
}