// <copyright file="HubStatisticsCount.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What <see cref="HubStatistics"/> counted in this program on one Sydney day.</summary>
public sealed class HubStatisticsCount
{
    /// <summary>Gets the most players at once in each Sydney hour; none: nobody was counted in it.</summary>
    public int?[] Hours { get; } = new int?[24];

    /// <summary>Gets or sets the logins.</summary>
    public int Logins { get; set; }

    /// <summary>Gets or sets the new characters.</summary>
    public int NewCharacters { get; set; }

    /// <summary>Gets or sets the most players at once in the whole folder, each account once.</summary>
    public int FolderPeak { get; set; }
}
