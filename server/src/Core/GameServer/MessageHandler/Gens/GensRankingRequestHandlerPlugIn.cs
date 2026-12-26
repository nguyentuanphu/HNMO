// <copyright file="GensRankingRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the own values in the gens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensRankingRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GensRankingRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2E9F6A34-C1B8-4D57-9A03-F8D4B6C1E297")]
[BelongsToGroup(GensGroupHandlerPlugIn.GroupKey)]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensRankingRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly GensActions _action = new();

    /// <inheritdoc />
    public override byte Key => GensRankingRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ShowInfoAsync(player);
}
