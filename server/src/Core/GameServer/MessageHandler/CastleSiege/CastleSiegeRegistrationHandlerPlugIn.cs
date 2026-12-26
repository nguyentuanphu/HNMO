// <copyright file="CastleSiegeRegistrationHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Registers the own guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegistrationHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegistrationHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7315C1FD-EE79-490E-B9ED-E0ECC6E87F37")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeRegistrationHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeRegistrationRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeRegistrationRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => siege.RegisterAsync(player);

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
        => player.InvokeViewPlugInAsync<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowRegistrationResultAsync(CastleSiegeRegistrationResult.Failed, string.Empty));
}
