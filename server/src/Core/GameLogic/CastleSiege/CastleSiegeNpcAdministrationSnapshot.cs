// <copyright file="CastleSiegeNpcAdministrationSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>What the administration sees of something which stands in the castle.</summary>
/// <param name="MonsterNumber">The number of its kind.</param>
/// <param name="InstanceId">The number of the single one.</param>
/// <param name="DefenseLevel">The level of its defense.</param>
/// <param name="RegenerationLevel">The level of its regeneration.</param>
/// <param name="LifeLevel">The level of its life.</param>
/// <param name="CurrentHealth">The health.</param>
/// <param name="MaximumHealth">The highest health.</param>
/// <param name="IsAlive">Whether it stands.</param>
/// <param name="IsPersisted">Whether something is stored about it.</param>
public sealed record CastleSiegeNpcAdministrationSnapshot(
    short MonsterNumber, byte InstanceId, byte DefenseLevel, byte RegenerationLevel, byte LifeLevel, int CurrentHealth, int MaximumHealth, bool IsAlive, bool IsPersisted);
