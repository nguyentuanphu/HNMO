// <copyright file="MerchantSpawnState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WanderingMerchants;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Where one merchant is, and where it can go.</summary>
/// <param name="possibleSpawns">The places.</param>
/// <param name="nextWanderingAt">When it goes first.</param>
public class MerchantSpawnState(IReadOnlyList<MonsterSpawnArea> possibleSpawns, DateTime nextWanderingAt)
{
    /// <summary>Gets the places to which it can go.</summary>
    public IReadOnlyList<MonsterSpawnArea> PossibleSpawns { get; } = possibleSpawns;

    /// <summary>Gets or sets when it goes to another place.</summary>
    public DateTime NextWanderingAt { get; set; } = nextWanderingAt;

    /// <summary>Gets or sets the present place; <c>null</c> before the first one.</summary>
    public MonsterSpawnArea? SpawnArea { get; set; }

    /// <summary>Gets who stands there now.</summary>
    internal IList<NonPlayerCharacter> Merchants { get; } = [];
}
