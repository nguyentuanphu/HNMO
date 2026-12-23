// <copyright file="PetExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Pet;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.Network.Packets.ClientToServer;

/// <summary>
/// Describes pets for the client.
/// </summary>
internal static class PetExtensions
{
    /// <summary>Gets the kind of a pet. The only other pet than the raven is the horse.</summary>
    /// <param name="pet">The pet.</param>
    /// <returns>The kind.</returns>
    public static PetType GetPetType(this Item pet) => pet.IsDarkRaven() ? PetType.DarkRaven : PetType.DarkHorse;
}
