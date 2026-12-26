// <copyright file="DuelStartRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Asks another player for a duel.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelStartRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelStartRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("300D44EF-3AFD-43C3-9817-AE9B023C25CC")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
[BelongsToGroup(DuelGroupHandlerPlugIn.GroupKey)]
public class DuelStartRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly DuelActions _action = new();

    /// <inheritdoc />
    public override byte Key => DuelStartRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => DuelStartRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        DuelStartRequest message = packet;
        if (await player.GetObservingPlayerWithIdAsync(message.PlayerId).ConfigureAwait(false) is { } target && target.Name == message.PlayerName)
        {
            await this._action.HandleDuelRequestAsync(player, target).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogWarning("{Player} wants a duel with the player {Id}, who isn't there or has another name.", player.Name, message.PlayerId);
        }
    }
}
