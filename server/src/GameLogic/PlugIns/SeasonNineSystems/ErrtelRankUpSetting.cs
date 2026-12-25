// <copyright file="ErrtelRankUpSetting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>The step of an errtel to a rank (admin setting).</summary>
public sealed class ErrtelRankUpSetting
{
    /// <summary>Gets or sets the rank the errtel gets (2..5).</summary>
    public byte Rank { get; set; }

    /// <summary>Gets or sets the Zen.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the chance of success in percent.</summary>
    public int SuccessRatePct { get; set; }

    /// <summary>Gets or sets the materials.</summary>
    public List<PentagramMaterial> Materials { get; set; } = [];

    /// <summary>
    /// Gets or sets the chances that the new option belongs to the second, third, fourth and fifth place of the errtel.
    /// A place which is already taken doesn't count.
    /// </summary>
    public List<int> PlaceChances { get; set; } = [];
}
