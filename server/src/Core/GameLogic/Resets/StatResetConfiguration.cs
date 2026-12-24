// <copyright file="StatResetConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.DataModel.Configuration.Items;

/// <summary>The settings for new stats.</summary>
/// <remarks>Missing: the master skills stay as they are.</remarks>
public class StatResetConfiguration
{
    /// <summary>Gets or sets a value indicating whether players can use the command.</summary>
    public bool ChatCommandEnabled { get; set; } = true;

    /// <summary>Gets or sets the level which is needed.</summary>
    public int RequiredLevel { get; set; } = 1;

    /// <summary>Gets or sets the price.</summary>
    public int RequiredMoney { get; set; } = 10_000_000;

    /// <summary>Gets or sets the item of which one is needed, if there is one.</summary>
    public ItemDefinition? RequiredResetItem { get; set; }

    /// <summary>Gets or sets a value indicating whether the character goes home.</summary>
    public bool MoveHome { get; set; }

    /// <summary>Gets or sets a value indicating whether the player goes back to its characters.</summary>
    public bool LogOut { get; set; }
}
