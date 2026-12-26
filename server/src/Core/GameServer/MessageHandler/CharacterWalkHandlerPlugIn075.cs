// <copyright file="CharacterWalkHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Lets a character of an old client walk, or stop.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterWalkHandlerPlugIn075_Name), Description = nameof(PlugInResources.CharacterWalkHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("9FD41038-39D9-4D3D-A1DD-A87DB6388248")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class CharacterWalkHandlerPlugIn075 : CharacterWalkBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => WalkRequest075.Code;
}
