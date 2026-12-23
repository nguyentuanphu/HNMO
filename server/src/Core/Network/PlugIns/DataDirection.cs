// <copyright file="DataDirection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.PlugIns;

/// <summary>
/// Traffic flow direction used when selecting encryption pipelines.
/// </summary>
public enum DataDirection
{
    /// <summary>Packets traveling from client to server.</summary>
    ClientToServer = 0,

    /// <summary>Packets traveling from server to client.</summary>
    ServerToClient = 1,
}
