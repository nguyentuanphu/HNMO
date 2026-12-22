// <copyright file="GameServerEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The endpoint of a game server.
/// </summary>
[Cloneable]
public partial class GameServerEndpoint : ServerEndpoint
{
    /// <summary>Gets or sets the alternative port which is published.</summary>
    public int AlternativePublishedPort { get; set; }
}
