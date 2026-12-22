// <copyright file="Antidote.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>The rule of the antidote.</summary>
public static class Antidote
{
    /// <summary>The number of the poison effect.</summary>
    public const short Poison = 0x37;

    /// <summary>The number of the ice effect.</summary>
    public const short Ice = 0x38;

    /// <summary>Gets the effect which the antidote removes: poison, and ice only without poison.</summary>
    /// <param name="activeEffects">The numbers of the active effects.</param>
    /// <returns>The number of the effect, or <c>null</c>, if there is none to remove.</returns>
    public static short? GetRemovedEffect(IReadOnlyCollection<short> activeEffects) => activeEffects.Contains(Poison) ? Poison : activeEffects.Contains(Ice) ? Ice : null;
}
