// <copyright file="ChatPermission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Properties;

/// <summary>Checks whether a player may say something.</summary>
internal static class ChatPermission
{
    /// <summary>Checks whether a player may say something. If not, the player is told.</summary>
    /// <param name="sender">The player.</param>
    /// <param name="message">What the player wants to say.</param>
    /// <returns><c>true</c> if it's allowed.</returns>
    /// <remarks>Unconfirmed: the ban is checked first, and the time which is left is rounded up.</remarks>
    public static async ValueTask<bool> MayChatAsync(Player sender, string message)
    {
        if (sender.Account?.ChatBanUntil - sender.GameContext.Clock.UtcNow is { Ticks: > 0 } ban)
        {
            sender.ShowMessage(() => ban.TotalSeconds > 60
                ? string.Format(PlayerMessage.ChatBanMinutesRemaining, Math.Ceiling(ban.TotalMinutes))
                : string.Format(PlayerMessage.ChatBanSecondsRemaining, Math.Ceiling(ban.TotalSeconds)));
            return false;
        }

        return await sender.GameContext.ChatRules.IsAllowedAsync(sender, message).ConfigureAwait(false);
    }
}
