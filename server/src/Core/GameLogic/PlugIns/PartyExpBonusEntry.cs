// <copyright file="PartyExpBonusEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>A party EXP percentage override for a given party size.</summary>
public class PartyExpBonusEntry
{
    /// <summary>Gets or sets the party size.</summary>
    public int PartySize { get; set; }

    /// <summary>Gets or sets the EXP bonus percentage.</summary>
    public int ExpPercent { get; set; } = 100;

    /// <summary>Gets or sets the EXP bonus percentage when all members belong to different class lines (0 uses <see cref="ExpPercent"/>).</summary>
    public int DifferentClassesExpPercent { get; set; }
}
