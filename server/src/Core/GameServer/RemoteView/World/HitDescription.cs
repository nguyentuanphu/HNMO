// <copyright file="HitDescription.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Describes hits for the client.
/// </summary>
/// <remarks>Unconfirmed: which kind of damage belongs to which attribute, and that the first one in the order of the packet wins if there are several. A combo has no mark of its own.</remarks>
internal static class HitDescription
{
    /// <summary>Gets the code of the packet which shows a hit.</summary>
    /// <param name="version">The version of the client.</param>
    /// <returns>The code.</returns>
    public static byte GetHitCode(this ClientVersion version) => version switch
    {
        { Season: 0 } => 0x15,
        { Language: ClientLanguage.Japanese } => 0xD6,
        { Language: ClientLanguage.Vietnamese } => 0xDC,
        { Language: ClientLanguage.Filipino or ClientLanguage.Korean } => 0xDF,
        { Language: ClientLanguage.Chinese } => 0xD0,
        { Language: ClientLanguage.Thai } => 0xD2,
        _ => 0x11,
    };

    /// <summary>Gets the kind of damage, which gives the number its color.</summary>
    /// <param name="attributes">Describes the hit.</param>
    /// <returns>The kind.</returns>
    public static DamageKind GetKind(this DamageAttributes attributes)
    {
        if (attributes.HasFlag(DamageAttributes.IgnoreDefense))
        {
            return DamageKind.IgnoreDefenseCyan;
        }

        if (attributes.HasFlag(DamageAttributes.Excellent))
        {
            return DamageKind.ExcellentLightGreen;
        }

        if (attributes.HasFlag(DamageAttributes.Critical))
        {
            return DamageKind.CriticalBlue;
        }

        if (attributes.HasFlag(DamageAttributes.Reflected))
        {
            return DamageKind.ReflectedLightPink;
        }

        return attributes.HasFlag(DamageAttributes.Poison) ? DamageKind.PoisonDarkGreen : DamageKind.NormalRed;
    }
}
