// <copyright file="RaklionStateInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks how far the event in the hatchery of Raklion is.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RaklionStateInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.RaklionStateInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8F4D2A63-7C19-4B5E-A0D8-3E6C1B9F7A24")]
[BelongsToGroup(KanturuGroupHandlerPlugIn.GroupKey)]
public class RaklionStateInfoRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => RaklionStateInfoRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        return RaklionPlugIn.GetContext(player.GameContext) is { } context
            ? player.InvokeViewPlugInAsync<IRaklionEventViewPlugIn>(x => x.ShowStateInfoAsync(context.State, context.SelupanState, context.CanEnterHatchery, context.RemainingTime))
            : default;
    }
}
