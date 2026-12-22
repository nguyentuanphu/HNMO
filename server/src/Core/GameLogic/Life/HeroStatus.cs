// <copyright file="HeroStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The hero state of a character with its counters.
/// </summary>
/// <param name="State">The state.</param>
/// <param name="RemainingSeconds">The outlaw points, or the seconds until a hero state ends.</param>
/// <param name="KillCount">The player kill count.</param>
public readonly record struct HeroStatus(HeroState State, int RemainingSeconds = 0, int KillCount = 0);
