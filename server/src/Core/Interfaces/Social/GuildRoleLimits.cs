// <copyright file="GuildRoleLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Limits the number of battle masters by the level of the guild master.</summary>
public static class GuildRoleLimits
{
    /// <summary>The number of levels for each additional battle master.</summary>
    public const int LevelsPerBattleMaster = 200;

    /// <summary>The number of battle masters without any level.</summary>
    public const int BaseBattleMasterCount = 1;

    /// <summary>Gets the maximum number of battle masters.</summary>
    /// <param name="masterTotalLevel">The total level of the guild master.</param>
    /// <returns>The maximum number.</returns>
    public static int MaxBattleMasterCount(int masterTotalLevel) => (masterTotalLevel / LevelsPerBattleMaster) + BaseBattleMasterCount;
}
