// <copyright file="CharacterMoveHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Puts a character to another place without a walk. It's off by default.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterMoveHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterMoveHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D3B04177-131F-4BF5-A228-1F10D22D54F2")]
[MinimumClient(0, 97, ClientLanguage.English)]
public class CharacterMoveHandlerPlugIn : CharacterMoveBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => InstantMoveRequest.Code;
}
