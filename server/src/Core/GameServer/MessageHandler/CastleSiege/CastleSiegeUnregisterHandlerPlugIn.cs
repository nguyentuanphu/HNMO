// <copyright file="CastleSiegeUnregisterHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Takes the registration of the own guild back.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeUnregisterHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeUnregisterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F8DFF1B0-1DDA-4988-AAC4-65004A7FF087")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeUnregisterHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeUnregisterRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeUnregisterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeUnregisterRequest request = packet;
        return siege.UnregisterAsync(player, request.IsGivingUp);
    }

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
    {
        CastleSiegeUnregisterRequest request = packet;
        var isGivingUp = request.IsGivingUp;
        return player.InvokeViewPlugInAsync<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult.Failed, isGivingUp, string.Empty));
    }
}
