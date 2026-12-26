// <copyright file="CrywolfChaosRateBenefitRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks what a defended Crywolf adds to the chances of the chaos machine.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfChaosRateBenefitRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CrywolfChaosRateBenefitRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B4E7D2C9-8A15-4F6B-9D3E-7C2A1F5B9E61")]
[BelongsToGroup(CrywolfGroupHandlerPlugIn.GroupKey)]
public class CrywolfChaosRateBenefitRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CrywolfChaosRateBenefitRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        var rate = CrywolfPlugIn.GetChaosRateBenefit(player.GameContext);
        return player.InvokeViewPlugInAsync<ICrywolfEventViewPlugIn>(x => x.ShowChaosRateBenefitAsync(rate));
    }
}
