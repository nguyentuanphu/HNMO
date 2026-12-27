// <copyright file="QolMiningRewardConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Weighted mining reward entry for <see cref="QolPlugIn"/>.</summary>
public class QolMiningRewardConfig
{
    /// <summary>Gets or sets the selection weight.</summary>
    public int Weight { get; set; }

    /// <summary>Gets or sets the English reward label.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese reward label.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the Zen amount granted.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the item group (<c>-1</c> if Zen only).</summary>
    public int ItemGroup { get; set; } = -1;

    /// <summary>Gets or sets the item number.</summary>
    public int ItemNumber { get; set; }
}
