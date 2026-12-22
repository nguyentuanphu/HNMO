// <copyright file="GameServerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The configuration of a game server.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class GameServerConfiguration
{
    /// <summary>Gets or sets the maximum number of players.</summary>
    public short MaximumPlayers { get; set; }

    /// <summary>Gets the maps.</summary>
    public virtual ICollection<GameMapDefinition> Maps { get; protected set; } = null!;
}
