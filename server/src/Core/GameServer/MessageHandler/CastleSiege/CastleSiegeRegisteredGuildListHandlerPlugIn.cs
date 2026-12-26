// <copyright file="CastleSiegeRegisteredGuildListHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the registered guilds.</summary>
/// <remarks>Unconfirmed: without a castle siege the list is empty.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegisteredGuildListHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegisteredGuildListHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1AA08B91-FD60-41EE-A927-C3A82793221D")]
public class CastleSiegeRegisteredGuildListHandlerPlugIn : CastleSiegePacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeRegisteredGuildsListRequest.Code;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        var registrations = await siege.GetRegistrationsAsync().ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<ICastleSiegeRegisteredGuildListPlugIn>(x => x.ShowRegisteredGuildListAsync(registrations)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<ICastleSiegeRegisteredGuildListPlugIn>(x => x.ShowRegisteredGuildListAsync([]));
}
