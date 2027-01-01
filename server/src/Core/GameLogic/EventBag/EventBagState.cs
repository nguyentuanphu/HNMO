// <copyright file="EventBagState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>Persistent container for per-character, per-realm event-bag rows.</summary>
public sealed class EventBagState
{
    /// <summary>Gets or sets stored entries keyed by <c>{realmKey}:{characterId:N}</c>.</summary>
    public Dictionary<string, List<EventBagEntry>> BagsByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets write-ahead pending operations keyed by <c>{realmKey}:{characterId:N}</c> awaiting commit or restart recovery.</summary>
    public Dictionary<string, List<EventBagPendingOp>> PendingByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
