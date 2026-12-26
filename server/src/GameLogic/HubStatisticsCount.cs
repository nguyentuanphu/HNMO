// <copyright file="HubStatisticsCount.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What <see cref="HubStatistics"/> counted in this program on one Sydney day.</summary>
public sealed class HubStatisticsCount
{
    /// <summary>Gets the most players at once in each Sydney hour; none: nobody was counted in it.</summary>
    public int?[] Hours { get; init; } = new int?[24];

    /// <summary>Gets or sets the logins.</summary>
    public int Logins { get; set; }

    /// <summary>Gets or sets the new characters.</summary>
    public int NewCharacters { get; set; }

    /// <summary>Gets or sets the most players at once in the whole folder, each account once.</summary>
    public int FolderPeak { get; set; }

    /// <summary>Adds later numbers of the same day: totals are added, of players at once the higher number stays.</summary>
    /// <param name="later">The later numbers.</param>
    public void Add(HubStatisticsCount later)
    {
        for (var hour = 0; hour < this.Hours.Length; hour++)
        {
            if (later.Hours[hour] is { } players)
            {
                this.Hours[hour] = Math.Max(this.Hours[hour] ?? 0, players);
            }
        }

        this.Logins += later.Logins;
        this.NewCharacters += later.NewCharacters;
        this.FolderPeak = Math.Max(this.FolderPeak, later.FolderPeak);
    }
}
