// <copyright file="HnmoPentagramCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:5B Pentagram commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPentagramCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoPentagramCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000015")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoPentagramCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x5B;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 11)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        HnmoPentagramCommand command = packet;
        var result = await PentagramService.Shared.HandleCommandAsync(
            sender,
            (PentagramAction)command.Action,
            command.Slot,
            command.Index,
            command.Terms).ConfigureAwait(false);

        await sender.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(
            x => x.ShowPentagramAsync(result.PayloadJson)).ConfigureAwait(false);
    }
}