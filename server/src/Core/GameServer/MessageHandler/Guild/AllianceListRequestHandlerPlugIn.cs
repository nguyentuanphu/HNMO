// <copyright file="AllianceListRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Sends the guilds of the alliance.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AllianceListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.AllianceListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B3C4D5E6-F7A8-4B9C-0D1E-2F3A4B5C6D7E")]
public class AllianceListRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => RequestAllianceList.Code;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player.GuildStatus is { } status && player.GameContext is IGameServerContext context)
        {
            var guilds = await context.GuildServer.GetAllianceGuildsAsync(status.GuildId).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowAllianceListPlugIn>(x => x.ShowListAsync(guilds)).ConfigureAwait(false);
        }
    }
}
