// <copyright file="CrywolfHero.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>One of the best players of the event in Crywolf. Unconfirmed: the fields, which are those of the packet.</summary>
/// <param name="Name">The name of the character.</param>
/// <param name="Score">The score.</param>
/// <param name="CharacterClass">The number of its class.</param>
public sealed record CrywolfHero(string Name, int Score, byte CharacterClass);
