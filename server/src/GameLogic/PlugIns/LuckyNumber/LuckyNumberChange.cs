// <copyright file="LuckyNumberChange.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

/// <summary>What one action of a player changes in the lucky number record.</summary>
public sealed class LuckyNumberChange
{
    /// <summary>Gets or sets the login name of the account.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the character.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the picked number, or <c>null</c>.</summary>
    public int? Number { get; set; }

    /// <summary>Gets or sets the Zen paid for the pick.</summary>
    public int Cost { get; set; }

    /// <summary>Gets or sets where the number was picked (<c>game</c> or <c>website</c>).</summary>
    public string Source { get; set; } = "game";

    /// <summary>Gets or sets the identifier of a reward which was delivered into the bag, or <c>null</c>.</summary>
    public string? DeliveredId { get; set; }
}
