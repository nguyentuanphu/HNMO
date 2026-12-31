// <copyright file="InvasionGameServerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.Collections.Concurrent;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Persistence;

/// <summary>An invasion in one running game.</summary>
/// <param name="context">The running game.</param>
public class InvasionGameServerState(IGameContext context) : PeriodicTaskGameServerState(context)
{
    /// <summary>Gets the numbers of the maps to which monsters come this time.</summary>
    public IReadOnlyList<ushort> MapIds => [.. this.Spawns.SelectMany(x => x.MapIds).Distinct()];

    /// <summary>Gets the numbers of the maps whose names everybody is told.</summary>
    public IReadOnlyList<ushort> AnnouncedMapIds { get; internal set; } = [];

    /// <summary>Gets or sets the unique identifier for the current invasion run.</summary>
    internal Guid RunId { get; set; } = GuidV7.NewGuid();

    /// <summary>Gets or sets which monsters come to which maps this time.</summary>
    internal IReadOnlyList<(InvasionSpawnConfiguration Mob, IReadOnlyList<ushort> MapIds)> Spawns { get; set; } = [];

    /// <summary>Gets everybody who has come this time.</summary>
    internal ConcurrentDictionary<NonPlayerCharacter, InvasionSpawnConfiguration> Monsters { get; } = [];
}
