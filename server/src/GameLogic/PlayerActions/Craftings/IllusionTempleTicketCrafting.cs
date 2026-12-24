// <copyright file="IllusionTempleTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Crafting for Illusion Temple Event Tickets.
/// </summary>
public class IllusionTempleTicketCrafting : BaseEventTicketCrafting
{
    /// <summary>
    /// Initializes a new instance of the <see cref="IllusionTempleTicketCrafting"/> class.
    /// </summary>
    public IllusionTempleTicketCrafting()
        : base("Scroll of Blood", "Old Scroll", "Illusion Sorcerer Covenant")
    {
    }

    /// <inheritdoc />
    protected override MiniGameType EventType => MiniGameType.IllusionTemple;

    /// <inheritdoc />
    protected override byte MaximumSuccessRate => 80;

    /// <inheritdoc />
    protected override bool IsConfigurationReady(GameConfiguration configuration)
    {
        // 13-51 is the Scroll of Blood (the ticket) and 13-50 the Covenant; before the Illusion Temple data update has moved
        // them, the item with the name "Scroll of Blood" is the old ingredient and the mix would make the wrong item.
        return configuration.Items.Any(item => item is { Group: 13, Number: 51 } && item.Name.ValueInNeutralLanguage == "Scroll of Blood")
            && configuration.Items.Any(item => item is { Group: 13, Number: 50 } && item.Name.ValueInNeutralLanguage == "Illusion Sorcerer Covenant");
    }

    /// <inheritdoc />
    protected override int GetPrice(int eventLevel)
    {
        return eventLevel switch
        {
            2 => 5000000,
            3 => 7000000,
            4 => 9000000,
            5 => 11000000,
            6 => 13000000,
            _ => 3000000,
        };
    }

    /// <inheritdoc />
    protected override byte GetSuccessRate(int eventLevel)
    {
        return 70;
    }
}