// <copyright file="GuildPositionComparer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Sorts the members of a guild by their position and then by their name.</summary>
public class GuildPositionComparer : IComparer<GuildPosition>, IComparer<GuildListEntry>
{
    private GuildPositionComparer()
    {
    }

    /// <summary>Gets the comparer.</summary>
    public static GuildPositionComparer Instance { get; } = new();

    /// <inheritdoc />
    public int Compare(GuildPosition x, GuildPosition y) => GetRank(x).CompareTo(GetRank(y));

    /// <inheritdoc />
    public int Compare(GuildListEntry? x, GuildListEntry? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var result = this.Compare(x.PlayerPosition, y.PlayerPosition);
        return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(x.PlayerName, y.PlayerName);
    }

    private static int GetRank(GuildPosition position) => position switch
    {
        GuildPosition.GuildMaster => 0,
        GuildPosition.AssistantMaster => 1,
        GuildPosition.BattleMaster => 2,
        GuildPosition.NormalMember => 3,
        _ => 4,
    };
}
