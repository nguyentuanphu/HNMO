// <copyright file="CharacterSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>What others may know about a character.</summary>
/// <param name="Name">The name.</param>
/// <param name="Resets">The number of resets.</param>
/// <param name="MasterLevel">The master level.</param>
/// <param name="Level">The level.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record CharacterSummary(string Name, int Resets, int MasterLevel, int Level);
