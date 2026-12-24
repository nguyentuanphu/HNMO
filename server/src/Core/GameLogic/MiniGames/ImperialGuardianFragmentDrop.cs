// <copyright file="ImperialGuardianFragmentDrop.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The fragment which a boss of the Imperial Guardian drops.</summary>
public class ImperialGuardianFragmentDrop
{
    /// <summary>Gets or sets the number of the boss.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the number of the item, whose group is always 14.</summary>
    public short ItemNumber { get; set; }
}
