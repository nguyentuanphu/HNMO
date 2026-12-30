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
internal static class HitDescription
{
    private const byte FullStatus = 250;

    private const byte UnknownStatus = 0xFF;

    private const ushort HitShockMark = 0x8000;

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

    /// <summary>Gets the number of the target, with the mark of a hit shock.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="id">The number of the target.</param>
    /// <returns>The number for the packet.</returns>
    public static ushort Mark(this HitInfo hit, ushort id) => hit.CausesHitShock ? (ushort)(id | HitShockMark) : id;

    /// <summary>Checks whether the client shows triple damage. It does so for a combo too.</summary>
    /// <param name="attributes">Describes the hit.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsShownAsTriple(this DamageAttributes attributes) => (attributes & (DamageAttributes.Triple | DamageAttributes.Combo)) != 0;

    /// <summary>Gets how much of the health or shield is left.</summary>
    /// <param name="current">What is left.</param>
    /// <param name="maximum">The highest value.</param>
    /// <returns>A number up to 250; 255 if there is no highest value.</returns>
    /// <remarks>Unconfirmed: more than the highest value counts as all of it.</remarks>
    public static byte GetStatus(float current, float maximum)
        => !float.IsFinite(maximum) || maximum <= 0 ? UnknownStatus
            : !float.IsNaN(current) && current > 0
                ? (byte)Math.Clamp(Math.Round((double)current / maximum * FullStatus, MidpointRounding.AwayFromZero), 1, FullStatus)
                : (byte)0;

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
