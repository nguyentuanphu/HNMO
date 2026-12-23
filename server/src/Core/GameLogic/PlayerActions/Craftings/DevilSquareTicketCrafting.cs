// <copyright file="DevilSquareTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.GameLogic.Crafting;

/// <summary>Makes the ticket for the Devil Square.</summary>
/// <remarks>It takes a Devil's Eye and a Devil's Key. Unconfirmed: their numbers, which no spec names.</remarks>
public class DevilSquareTicketCrafting : BaseEventTicketCrafting
{
    /// <summary>Initializes a new instance of the <see cref="DevilSquareTicketCrafting"/> class.</summary>
    public DevilSquareTicketCrafting()
        : base(EventTicket.DevilSquare, (14, 17), (14, 18), (14, 19))
    {
    }
}
