// <copyright file="ChatMessageBaseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Chat;

/// <summary>Handles what players write. All kinds share the same limit.</summary>
public abstract class ChatMessageBaseHandlerPlugIn : PlayerPacketHandler
{
    private static readonly HnmoPacketRateLimiter Limiter = new(16, 5);

    private readonly ChatMessageAction _action = new();

    /// <summary>Gets a value indicating whether only one player gets the message.</summary>
    protected abstract bool IsWhisper { get; }

    /// <summary>Lets the player write.</summary>
    /// <param name="player">The player.</param>
    /// <param name="name">The name in the packet.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    protected ValueTask WriteAsync(Player player, string name, string message)
        => Limiter.TryTake(player) ? this._action.ChatMessageAsync(player, name, message, this.IsWhisper) : default;
}
