// <copyright file="EffectRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The numbers and general rules of magic effects which take part in hits.
/// </summary>
public static class EffectRules
{
    /// <summary>The number of the effect of the potion of bless.</summary>
    public const short PotionOfBless = 10;

    /// <summary>The number of the bleeding effect whose strength comes from an attribute or a master skill.</summary>
    public const short StrongBleeding = 75;

    /// <summary>Determines whether an effect lasts long enough to be applied at all.</summary>
    /// <param name="seconds">The duration after every reduction.</param>
    /// <returns><c>false</c> below one second.</returns>
    public static bool LastsLongEnough(double seconds) => TimeSpan.FromSeconds(seconds) >= TimeSpan.FromSeconds(1);
}
