// <copyright file="MuHelperFeaturePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>
/// Evaluates whether an Auto Play / MU Helper feature mode is permitted for a player's VIP tier.
/// </summary>
public static class MuHelperFeaturePolicy
{
    /// <summary>Minimum VIP level required for <see cref="AutoPlayFeatureMode.Vip"/> features.</summary>
    public const int StandardVipLevel = 1;

    /// <summary>Minimum VIP level required for <see cref="AutoPlayFeatureMode.HigherVip"/> features.</summary>
    public const int HigherVipLevel = 2;

    /// <summary>Determines whether <paramref name="mode"/> is allowed for <paramref name="playerVipLevel"/>.</summary>
    /// <param name="mode">Configured feature access mode.</param>
    /// <param name="playerVipLevel">The player's current VIP level (0 = free).</param>
    /// <param name="autoPlayEnabled">Whether Auto Play is enabled globally on the host.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public static bool IsAllowed(AutoPlayFeatureMode mode, int playerVipLevel, bool autoPlayEnabled = true)
    {
        if (!autoPlayEnabled)
        {
            return false;
        }

        return mode switch
        {
            AutoPlayFeatureMode.Disabled => false,
            AutoPlayFeatureMode.Free => true,
            AutoPlayFeatureMode.Vip => playerVipLevel >= StandardVipLevel,
            AutoPlayFeatureMode.HigherVip => playerVipLevel >= HigherVipLevel,
            _ => false,
        };
    }

    /// <summary>Checks whether both a feature mode and a global boolean host switch permit the feature.</summary>
    /// <param name="mode">Configured feature access mode.</param>
    /// <param name="hostAllowed">Global host switch (e.g. <c>AllowAutoReset</c>).</param>
    /// <param name="playerVipLevel">The player's current VIP level.</param>
    /// <param name="autoPlayEnabled">Whether Auto Play is enabled globally on the host.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public static bool IsAllowed(AutoPlayFeatureMode mode, bool hostAllowed, int playerVipLevel, bool autoPlayEnabled = true)
        => hostAllowed && IsAllowed(mode, playerVipLevel, autoPlayEnabled);
}
