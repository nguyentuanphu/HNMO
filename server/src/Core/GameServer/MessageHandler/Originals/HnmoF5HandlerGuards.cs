// <copyright file="HnmoF5HandlerGuards.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.Globalization;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;

/// <summary>Shared authorization, framing, and rate-limit guards for F5 sub-packet handlers.</summary>
internal static class HnmoF5HandlerGuards
{
    /// <summary>Maximum payload length for a C1 frame.</summary>
    internal const int MaxC1Length = byte.MaxValue;

    /// <summary>Maximum payload length accepted for C2 JSON commands.</summary>
    internal const int MaxC2JsonLength = 4096;

    /// <summary>Checks player state, frame bounds, and rate limit before dispatching an F5 sub-packet.</summary>
    /// <param name="player">The raw player object from the packet dispatcher.</param>
    /// <param name="packet">The incoming packet bytes.</param>
    /// <param name="minLength">The minimum valid packet length.</param>
    /// <param name="maxLength">The maximum allowed packet length.</param>
    /// <param name="limiter">The handler rate limiter.</param>
    /// <param name="sender">The verified world-entered player when allowed.</param>
    /// <returns><c>true</c> if the packet may be handled; otherwise <c>false</c>.</returns>
    internal static bool TryEnter(
        object player,
        ReadOnlySpan<byte> packet,
        int minLength,
        int maxLength,
        HnmoPacketRateLimiter limiter,
        out Player sender)
    {
        if (player is Player { SelectedCharacter: not null } candidate
            && candidate.PlayerState.CurrentState == PlayerState.EnteredWorld
            && packet.Length >= minLength
            && packet.Length <= maxLength
            && limiter.TryTake(candidate))
        {
            sender = candidate;
            return true;
        }

        sender = null!;
        return false;
    }

    /// <summary>Returns whether a decoded string is safe and within bounds.</summary>
    /// <param name="value">The decoded string.</param>
    /// <param name="maxLength">The maximum allowed length in characters.</param>
    /// <returns><c>true</c> when safe; otherwise <c>false</c>.</returns>
    internal static bool IsSafeText(string value, int maxLength)
        => value.Length <= maxLength && !value.Contains('\0');

    /// <summary>Formats a numeric 4-digit PIN value safely.</summary>
    /// <param name="pin">The PIN value from the packet.</param>
    /// <param name="pinText">The zero-padded 4-digit PIN text.</param>
    /// <returns><c>true</c> when in range 0..9999; otherwise <c>false</c>.</returns>
    internal static bool TryFormatPin(ushort pin, out string pinText)
    {
        if (pin <= 9999)
        {
            pinText = pin.ToString("D4", CultureInfo.InvariantCulture);
            return true;
        }

        pinText = string.Empty;
        return false;
    }

    /// <summary>Returns whether the player currently has items detached in a trade or crafting window.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if offered items are present; otherwise <c>false</c>.</returns>
    internal static bool HasOfferedItems(Player player)
        => player.BackupInventory is not null
            || player.TradingPartner is not null
            || (player.TemporaryStorage?.Items.Any() ?? false);

    /// <summary>Resolves an optional feature plug-in from the player's game context.</summary>
    /// <typeparam name="T">The feature plug-in type.</typeparam>
    /// <param name="player">The player.</param>
    /// <returns>The feature plug-in when registered; otherwise <c>null</c>.</returns>
    internal static T? GetFeature<T>(Player player)
        where T : class, IFeaturePlugIn
        => new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<T>();

    /// <summary>Resolves an optional state-changed plug-in from the player's game context.</summary>
    /// <typeparam name="T">The plug-in type.</typeparam>
    /// <param name="player">The player.</param>
    /// <returns>The plug-in when registered; otherwise <c>null</c>.</returns>
    internal static T? GetStateListener<T>(Player player)
        where T : class, IPlayerStateChangedPlugIn
        => player.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<T>().FirstOrDefault();
}
