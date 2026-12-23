// <copyright file="MovementCodes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.Core.PlugIns;

/// <summary>The codes of the packets for movement, which depend on the season and the language of the client.</summary>
internal static class MovementCodes
{
    /// <summary>Gets the code for somebody who walks.</summary>
    /// <param name="version">The version of the client.</param>
    /// <returns>The code.</returns>
    public static byte GetWalkCode(this ClientVersion version) => version switch
    {
        { Season: 0 } => 0x10,
        { Language: ClientLanguage.Japanese } => 0x1D,
        { Language: ClientLanguage.Chinese or ClientLanguage.Vietnamese } => 0xD9,
        { Language: ClientLanguage.Filipino } => 0xDD,
        { Language: ClientLanguage.Korean } => 0xD3,
        { Language: ClientLanguage.Thai } => 0xD7,
        _ => 0xD4,
    };

    /// <summary>Gets the code for somebody who is at another place at once.</summary>
    /// <param name="version">The version of the client.</param>
    /// <returns>The code.</returns>
    public static byte GetInstantMoveCode(this ClientVersion version) => version switch
    {
        { Season: 0 } => 0x11,
        { Language: ClientLanguage.Japanese } => 0xDC,
        { Language: ClientLanguage.Filipino } => 0xD6,
        { Language: ClientLanguage.Chinese or ClientLanguage.Korean } => 0xD7,
        { Language: ClientLanguage.Thai } => 0xD9,
        _ => 0x15,
    };
}
