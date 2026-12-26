// <copyright file="CastleSiegeGuildListHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for the guilds which take part.</summary>
/// <remarks>Unconfirmed: without a castle siege the list is empty.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeGuildListHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeGuildListHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("34BBD48A-1992-4F24-8A9E-6742D18E8C24")]
public class CastleSiegeGuildListHandlerPlugIn : CastleSiegePacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleOwnerListRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
        => ShowAsync(player, [.. siege.Guilds.Select(x => new CastleSiegeGuildParticipant(x.GuildName, x.Side, x.IsAllianceMaster, x.Score))]);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => ShowAsync(player, []);

    private static ValueTask ShowAsync(Player player, IReadOnlyCollection<CastleSiegeGuildParticipant> guilds)
        => player.InvokeViewPlugInAsync<ICastleSiegeGuildListPlugIn>(x => x.ShowGuildListAsync(guilds.Count > 0 ? (byte)1 : (byte)2, guilds));
}
