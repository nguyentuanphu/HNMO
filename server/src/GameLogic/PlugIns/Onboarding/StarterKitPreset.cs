// <copyright file="StarterKitPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

/// <summary>How much a new character starts with, see <see cref="StarterKitPresets"/>.</summary>
public enum StarterKitPreset
{
    /// <summary>More Zen and better potions, a weapon at the highest level up to +3 which a new character can use, and a set of armor +0.</summary>
    Easy,

    /// <summary>The values HNMO comes with.</summary>
    Medium,

    /// <summary>Little Zen, few potions and a weapon +0.</summary>
    Hard,
}
