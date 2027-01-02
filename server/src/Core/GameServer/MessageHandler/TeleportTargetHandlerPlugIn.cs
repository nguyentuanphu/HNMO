// <copyright file="TeleportTargetHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using TeleportTarget = HNMO.Network.Packets.ClientToServer.TeleportTarget;

/// <summary>Brings another member of the party to a place with a skill.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TeleportTargetHandlerPlugIn_Name), Description = nameof(PlugInResources.TeleportTargetHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("279881F9-0AE9-4EDA-8EB1-34D99D3243CC")]
public class TeleportTargetHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly WizardTeleportAction _action = new();

    /// <inheritdoc />
    public override byte Key => TeleportTarget.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => TeleportTarget.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        TeleportTarget message = packet;
        return this._action.TryTeleportTargetWithSkillAsync(player, message.TargetId, new(message.TeleportTargetX, message.TeleportTargetY));
    }
}
