// <copyright file="CoinGrantResult.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Missions;

/// <summary>What <see cref="MissionCoinGranter.GrantOnceAsync"/> did.</summary>
public enum CoinGrantResult
{
    /// <summary>Given now.</summary>
    Granted,

    /// <summary>Its reference was given before (or by a grant which raced this one): given, once.</summary>
    AlreadyGranted,

    /// <summary>The account doesn't exist: nothing given.</summary>
    NoAccount,

    /// <summary>The amount or the coin type isn't valid: nothing given.</summary>
    Invalid,

    /// <summary>The save failed and the grant couldn't be read back: it may or may not be there.</summary>
    Failed,
}
