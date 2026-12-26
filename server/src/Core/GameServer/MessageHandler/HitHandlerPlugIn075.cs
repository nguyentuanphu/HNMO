// <copyright file="HitHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;

/// <summary>Lets a player of an old client hit something without a skill.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HitHandlerPlugIn075_Name), Description = nameof(PlugInResources.HitHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("8C904AEB-1A8C-456D-9BC1-8CE44B8E3794")]
public class HitHandlerPlugIn075 : HitHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => 0x15;
}
