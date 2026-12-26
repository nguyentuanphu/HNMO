// <copyright file="DuelStartResponseHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers the question for a duel.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelStartResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelStartResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C2A7FD08-3F93-467E-AE8B-13F97B7F7888")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
[BelongsToGroup(DuelGroupHandlerPlugIn.GroupKey)]
public class DuelStartResponseHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly DuelActions _action = new();

    /// <inheritdoc />
    public override byte Key => DuelStartResponse.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => DuelStartResponse.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        DuelStartResponse message = packet;
        if (await player.GetObservingPlayerWithIdAsync(message.PlayerId).ConfigureAwait(false) is { } target && target.Name == message.PlayerName)
        {
            await this._action.HandleDuelResponseAsync(player, target, message.Response).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogWarning("{Player} wants a duel with the player {Id}, who isn't there or has another name.", player.Name, message.PlayerId);
        }
    }
}
