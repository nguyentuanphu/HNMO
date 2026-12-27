// <copyright file="TalismanDefinitionConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for one bag talisman or figurine.</summary>
public class TalismanDefinitionConfig
{
    /// <summary>Gets or sets the item group.</summary>
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the optional minimum upgrade level required.</summary>
    public int? MinItemLevel { get; set; }

    /// <summary>Gets or sets the English name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether multiple copies in the bag stack up to <see cref="MaxStacks"/>.</summary>
    public bool StackCopies { get; set; }

    /// <summary>Gets or sets the maximum number of stacking copies when <see cref="StackCopies"/> is enabled.</summary>
    public int MaxStacks { get; set; } = 1;

    /// <summary>Gets or sets bonus EXP percentage.</summary>
    public int BonusExpPercent { get; set; }

    /// <summary>Gets or sets bonus Zen drop percentage.</summary>
    public int BonusZenPercent { get; set; }

    /// <summary>Gets or sets flat bonus base damage.</summary>
    public int BonusDamage { get; set; }

    /// <summary>Gets or sets flat bonus defense.</summary>
    public int BonusDefense { get; set; }

    /// <summary>Gets or sets flat bonus maximum health.</summary>
    public int BonusMaxHp { get; set; }

    /// <summary>Gets or sets flat bonus attack speed.</summary>
    public int BonusAttackSpeed { get; set; }

    /// <summary>Gets or sets bonus critical damage chance percentage.</summary>
    public int CriticalChancePercent { get; set; }

    /// <summary>Gets or sets an optional passive magic effect number applied once while carried in the bag.</summary>
    public short? GrantedMagicEffectNumber { get; set; }
}
