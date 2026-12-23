// <copyright file="IllusionTempleTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.GameLogic.Crafting;

/// <summary>Makes the ticket for the Illusion Temple.</summary>
/// <remarks>It takes an Old Scroll and an Illusion Sorcerer Covenant. Unconfirmed: the number of the scroll, which no spec names.</remarks>
public class IllusionTempleTicketCrafting : BaseEventTicketCrafting
{
    /// <summary>Initializes a new instance of the <see cref="IllusionTempleTicketCrafting"/> class.</summary>
    public IllusionTempleTicketCrafting()
        : base(EventTicket.IllusionTemple, (13, 49), (13, 50), (13, 51))
    {
    }
}
