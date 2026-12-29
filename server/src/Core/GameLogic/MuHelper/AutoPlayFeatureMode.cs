// <copyright file="AutoPlayFeatureMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Access tier controlling whether players can configure or activate an Auto-Play (MU Helper) feature.</summary>
public enum AutoPlayFeatureMode
{
    /// <summary>Available to all players.</summary>
    Free = 0,

    /// <summary>Requires any active VIP membership (tier &gt;= 1).</summary>
    Vip = 1,

    /// <summary>Requires a higher VIP membership tier (tier &gt;= <see cref="MuHelperConfiguration.HigherVipMinLevel"/>).</summary>
    HigherVip = 2,

    /// <summary>Disabled server-side for all players.</summary>
    Disabled = 3,
}
