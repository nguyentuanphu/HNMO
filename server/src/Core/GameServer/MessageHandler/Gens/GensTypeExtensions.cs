// <copyright file="GensTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Gens;

using ClientGensType = HNMO.Network.Packets.ClientToServer.GensType;
using GensType = HNMO.DataModel.Entities.GensType;

/// <summary>Translates the gens of the client.</summary>
internal static class GensTypeExtensions
{
    /// <summary>Gets the gens which the client means.</summary>
    /// <param name="gens">What the client sends.</param>
    /// <returns>The gens; none for any other number.</returns>
    public static GensType ToGame(this ClientGensType gens) => gens switch
    {
        ClientGensType.Duprian => GensType.Duprian,
        ClientGensType.Vanert => GensType.Vanert,
        _ => GensType.None,
    };
}
