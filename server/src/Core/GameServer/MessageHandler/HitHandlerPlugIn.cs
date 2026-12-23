// <copyright file="HitHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Lets a player hit something without a skill.</summary>
[PlugIn]
[Guid("698B8DB9-472A-42DD-BDFE-F6B4BA45595E")]
[MinimumClient(1, 0, ClientLanguage.English)]
public class HitHandlerPlugIn : HitHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => HitRequest.Code;
}
