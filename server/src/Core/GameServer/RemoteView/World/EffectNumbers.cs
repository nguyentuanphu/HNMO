// <copyright file="EffectNumbers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.GameLogic.Consumption;

/// <summary>The numbers of effects which old clients get in a different way.</summary>
public static class EffectNumbers
{
    /// <summary>The number of the poison effect.</summary>
    public const short Poisoned = Antidote.Poison;

    /// <summary>The number of the ice effect.</summary>
    public const short Iced = Antidote.Ice;

    /// <summary>The number of the effect for greater damage.</summary>
    public const short GreaterDamage = 1;

    /// <summary>The number of the effect for greater defense.</summary>
    public const short GreaterDefense = 2;

    /// <summary>Gets the numbers of the effects which others see. The client never gets to know an effect whose number isn't positive.</summary>
    /// <param name="effects">The effects.</param>
    /// <returns>The numbers.</returns>
    internal static byte[] GetVisibleNumbers(this MagicEffectsList effects) => [.. effects.VisibleEffects.Where(x => x.Id > 0).Select(x => (byte)x.Id)];
}
