// <copyright file="ServerInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>What a connect server knows about a game server.</summary>
/// <param name="Id">The identifier of the server.</param>
/// <param name="Description">The description.</param>
/// <param name="CurrentConnections">The current number of connections.</param>
/// <param name="MaximumConnections">The maximum number of connections.</param>
/// <remarks>Unconfirmed: the two specs differ. This is the version of the small-servers spec, which fits to <see cref="IGameServerStateObserver"/>.</remarks>
public record ServerInfo(ushort Id, string Description, int CurrentConnections, int MaximumConnections)
{
    /// <summary>Gets or sets the current number of connections. It isn't synchronized.</summary>
    public int CurrentConnections { get; set; } = CurrentConnections;
}
