// <copyright file="PentagramTerms.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>What a mix or an extraction costs and how likely it is, as shown before it is confirmed.</summary>
/// <param name="Zen">The Zen taken.</param>
/// <param name="SuccessRate">The chance of success, out of 10000.</param>
/// <param name="Token">A hash of the terms and of what is acted on; the confirmation must send it back unchanged.</param>
public readonly record struct PentagramTerms(int Zen, int SuccessRate, uint Token);
