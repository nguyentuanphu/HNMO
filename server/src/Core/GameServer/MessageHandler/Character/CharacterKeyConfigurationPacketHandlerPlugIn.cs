// <copyright file="CharacterKeyConfigurationPacketHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Keeps the keys and settings of the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterKeyConfigurationPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterKeyConfigurationPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("91A6A9A8-5885-498E-A6BE-625F55A811A4")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterKeyConfigurationPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly SaveKeyConfigurationAction _action = new();

    /// <inheritdoc />
    public override byte Key => SaveKeyConfiguration.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => 4;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < this.MinimumLength)
        {
            return default;
        }

        this._action.SaveKeyConfiguration(player, ((SaveKeyConfiguration)packet).Configuration.ToArray());
        return default;
    }
}
