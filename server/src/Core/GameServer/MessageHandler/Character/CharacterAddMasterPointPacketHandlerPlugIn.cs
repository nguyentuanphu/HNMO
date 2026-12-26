// <copyright file="CharacterAddMasterPointPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Adds a point to a master skill.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterAddMasterPointPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterAddMasterPointPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9F39C1FB-26F7-460F-A21B-C4DFEA234E66")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterAddMasterPointPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly AddMasterPointAction _action = new();

    /// <inheritdoc />
    public override byte Key => AddMasterSkillPoint.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => AddMasterSkillPoint.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.AddMasterPointAsync(player, ((AddMasterSkillPoint)packet).SkillId);
}
