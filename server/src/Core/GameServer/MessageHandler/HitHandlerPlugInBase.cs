// <copyright file="HitHandlerPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Lets a player hit something without a skill.</summary>
public abstract class HitHandlerPlugInBase : PlayerPacketHandler
{
    private readonly HitAction _action = new();

    /// <inheritdoc />
    protected override int MinimumLength => HitRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        HitRequest message = packet;
        if (player.CurrentMap?.GetObject(message.TargetId) is IAttackable target)
        {
            await this._action.HitAsync(player, target, message.AttackAnimation, message.LookingDirection.ParseAsDirection()).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogWarning("The target {Target} of {Player} isn't on its map.", message.TargetId, player.Name);
        }
    }
}
