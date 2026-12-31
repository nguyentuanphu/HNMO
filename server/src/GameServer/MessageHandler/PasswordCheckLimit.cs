// <copyright file="PasswordCheckLimit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;

/// <summary>
/// Limits how often one player may have a password checked in the game: for the vault PIN, to remove a character or to
/// kick a guild member. Such a check is slow on purpose (more than a tenth of a second of processor time), so a client
/// which sends these packets in a loop would keep a processor busy and could try passwords without an end.
/// </summary>
internal static class PasswordCheckLimit
{
    /// <summary>How many checks a player has at once.</summary>
    internal const int Burst = 5;

    /// <summary>How many checks come back every second.</summary>
    internal const double PerSecond = 0.5;

    private static readonly HnmoPacketRateLimiter Limiter = new(burst: Burst, perSecond: PerSecond);

    /// <summary>Takes one check of the player.</summary>
    /// <param name="player">The player who sent the packet.</param>
    /// <returns><c>true</c> if the password may be checked; <c>false</c> if the player sends too many.</returns>
    internal static bool TryTake(Player player) => Limiter.TryTake(player);
}
