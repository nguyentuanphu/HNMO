// <copyright file="EngagementDailyPairCacheState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Daily PK killer-victim pair cache for once-per-day anti-farming.</summary>
public sealed class EngagementDailyPairCacheState
{
    /// <summary>Gets or sets recorded killer-victim account pairs keyed by host-local <c>yyyy-MM-dd</c>.</summary>
    public Dictionary<string, HashSet<string>> PairsByDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
