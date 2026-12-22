// <copyright file="HarmonyCandidate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>An option which the Jewel of Harmony can add.</summary>
/// <typeparam name="T">The type of the option.</typeparam>
/// <param name="Option">The option.</param>
/// <param name="Weight">Its weight in the selection.</param>
/// <param name="BaseLevel">Its lowest level. The item needs at least this level too.</param>
/// <param name="Reduces">The requirement which it reduces.</param>
public sealed record HarmonyCandidate<T>(T Option, int Weight, int BaseLevel, ReducedRequirement Reduces = ReducedRequirement.None)
    where T : class;
