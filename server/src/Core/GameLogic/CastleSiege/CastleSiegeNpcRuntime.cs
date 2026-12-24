// <copyright file="CastleSiegeNpcRuntime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>One place of the castle siege with the NPC which stands there.</summary>
/// <param name="definition">The settings of the place.</param>
public sealed class CastleSiegeNpcRuntime(CastleSiegeNpcDefinition definition)
{
    /// <summary>Gets the settings of the place.</summary>
    public CastleSiegeNpcDefinition Definition { get; } = definition;

    /// <summary>Gets the stored state. Only gates and statues have one.</summary>
    public CastleSiegeNpcState? PersistedState { get; internal set; }

    /// <summary>Gets the NPC, if it was set up.</summary>
    public ILocateable? SpawnedInstance { get; internal set; }

    /// <summary>Gets a value indicating whether the NPC stands.</summary>
    public bool IsAlive => this.SpawnedInstance is not (null or IAttackable { IsAlive: false });

    /// <summary>Gets the number of the kind.</summary>
    internal short Number => this.Definition.MonsterDefinition?.Number ?? 0;

    /// <summary>Gets the NPC, if it was set up.</summary>
    internal NonPlayerCharacter? Npc => this.SpawnedInstance as NonPlayerCharacter;
}
