// <copyright file="ClassDamageRateEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>PvP and PvM damage multiplier entry for a character class line.</summary>
public class ClassDamageRateEntry
{
    /// <summary>Gets or sets the base class number of the class line.</summary>
    public int ClassLine { get; set; }

    /// <summary>Gets or sets the English display name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese display name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the PvP damage percentage.</summary>
    public int PvpDamagePercent { get; set; } = 100;

    /// <summary>Gets or sets the PvM damage percentage.</summary>
    public int PvmDamagePercent { get; set; } = 100;
}
