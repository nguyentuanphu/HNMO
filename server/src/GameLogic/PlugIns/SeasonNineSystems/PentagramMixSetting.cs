// <copyright file="PentagramMixSetting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>A pentagram mix (admin setting): what it takes and what it gives. The materials are used up either way.</summary>
public sealed class PentagramMixSetting
{
    /// <summary>Gets or sets the number of the mix, which the request of the player names.</summary>
    public byte Number { get; set; }

    /// <summary>Gets or sets the chance of success, out of 10000.</summary>
    public int SuccessRate { get; set; }

    /// <summary>Gets or sets the Zen.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the number (group 12) of the pentagram which is used up; 0: none.</summary>
    public short PentagramNumber { get; set; }

    /// <summary>Gets or sets the other materials.</summary>
    public List<PentagramMaterial> Materials { get; set; } = [];

    /// <summary>Gets or sets the results, one of which a success gives.</summary>
    public List<PentagramMixResult> Results { get; set; } = [];
}
