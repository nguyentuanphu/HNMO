// <copyright file="CastleStates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

/// <summary>The values in the packet which the Blood Castle and the Chaos Castle share.</summary>
internal static class CastleStates
{
    /// <summary>Stands for nobody in the Chaos Castle.</summary>
    public const ushort NoOwner = 0xFFFF;

    /// <summary>Stands for nobody in the Blood Castle.</summary>
    public const ushort NoBloodCastleOwner = 0x00FF;

    /// <summary>Stands for no item.</summary>
    public const byte NoItem = 0xFF;
}
