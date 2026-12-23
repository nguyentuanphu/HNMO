// <copyright file="EffectNumbers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.Consumption;

/// <summary>The numbers of effects which old clients get in a different way.</summary>
/// <remarks>Missing: the numbers for greater damage and defense, so these clients never see them.</remarks>
public static class EffectNumbers
{
    /// <summary>The number of the poison effect.</summary>
    public const short Poisoned = Antidote.Poison;

    /// <summary>The number of the ice effect.</summary>
    public const short Iced = Antidote.Ice;

    /// <summary>Gets the numbers of the effects which others see.</summary>
    /// <param name="effects">The effects.</param>
    /// <returns>The numbers.</returns>
    internal static byte[] GetVisibleNumbers(this MagicEffectsList effects) => [.. effects.VisibleEffects.Select(x => (byte)x.Id)];
}
