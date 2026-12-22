// <copyright file="PentagramClash.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The pentagrams of an attack, with the settings of the realm.
/// </summary>
/// <param name="AttackerElement">The element of the attacker's pentagram.</param>
/// <param name="Attacker">The options of the attacker's pentagram.</param>
/// <param name="DefenderElement">The element of the defender.</param>
/// <param name="Defender">The options of the defender's pentagram, or <c>null</c> without one.</param>
public sealed record PentagramClash(PentagramElement AttackerElement, IPentagramOptions Attacker, PentagramElement DefenderElement, IPentagramOptions? Defender)
{
    /// <summary>Gets a value indicating whether the host has pentagrams enabled.</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>Gets the percentage which the advantage of an element adds. The disadvantage costs half of it.</summary>
    public int AdvantagePercent { get; init; } = 15;

    /// <summary>Gets the general factor of elemental damage.</summary>
    public double DamageMultiplier { get; init; } = 1.0;
}
