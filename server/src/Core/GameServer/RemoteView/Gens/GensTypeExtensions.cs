// <copyright file="GensTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Gens;

using ClientGensType = HNMO.Network.Packets.ServerToClient.GensType;
using GensType = HNMO.DataModel.Entities.GensType;

/// <summary>Translates the gens for the client.</summary>
internal static class GensTypeExtensions
{
    /// <summary>Gets the number which the client knows.</summary>
    /// <param name="gens">The gens.</param>
    /// <returns>The number.</returns>
    public static ClientGensType ToClient(this GensType gens) => gens switch
    {
        GensType.Duprian => ClientGensType.Duprian,
        GensType.Vanert => ClientGensType.Vanert,
        _ => ClientGensType.Undefined,
    };
}
