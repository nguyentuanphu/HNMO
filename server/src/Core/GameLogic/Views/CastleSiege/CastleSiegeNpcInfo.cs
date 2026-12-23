// <copyright file="CastleSiegeNpcInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>A gate or a statue of the castle.</summary>
/// <param name="Number">The number of the kind.</param>
/// <param name="InstanceId">The number of the single one in the configuration of the siege.</param>
/// <param name="DefenseLevel">How far its defense is improved.</param>
/// <param name="RegenerationLevel">How far its recovery is improved.</param>
/// <param name="MaximumHealth">The highest health.</param>
/// <param name="CurrentHealth">The current health.</param>
/// <param name="X">The x-coordinate of the place where it was set up.</param>
/// <param name="Y">The y-coordinate of the place where it was set up.</param>
/// <param name="IsAlive">Whether it stands.</param>
public sealed record CastleSiegeNpcInfo(uint Number, uint InstanceId, byte DefenseLevel, byte RegenerationLevel, int MaximumHealth, int CurrentHealth, byte X, byte Y, bool IsAlive);
