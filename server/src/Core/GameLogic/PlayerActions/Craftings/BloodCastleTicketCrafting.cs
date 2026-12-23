// <copyright file="BloodCastleTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.GameLogic.Crafting;

/// <summary>Makes the ticket for the Blood Castle.</summary>
/// <remarks>It takes a Scroll of Archangel and a Blood Bone. Unconfirmed: their numbers, which no spec names.</remarks>
public class BloodCastleTicketCrafting : BaseEventTicketCrafting
{
    /// <summary>Initializes a new instance of the <see cref="BloodCastleTicketCrafting"/> class.</summary>
    public BloodCastleTicketCrafting()
        : base(EventTicket.BloodCastle, (13, 16), (13, 17), (13, 18))
    {
    }
}
