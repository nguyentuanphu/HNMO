// <copyright file="HnmoF5Dispatch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using HNMO.GameLogic;

/// <summary>Shared validation and safe-bounds helpers for <c>0xF5</c> sub-packet handlers.</summary>
internal static class HnmoF5Dispatch
{
    /// <summary>Maximum allowed payload size for variable-length <c>0xF5</c> requests.</summary>
    public const int MaxPayloadBytes = 4096;

    /// <summary>Determines whether <paramref name="player"/> has entered the world with an active character.</summary>
    /// <param name="player">The candidate player object.</param>
    /// <param name="sender">The resolved player instance.</param>
    /// <returns><c>true</c> if in <see cref="PlayerState.EnteredWorld"/> with a selected character.</returns>
    public static bool IsEnteredWorld(object player, out Player sender)
    {
        if (player is Player p && p.PlayerState.CurrentState == PlayerState.EnteredWorld && p.SelectedCharacter is not null)
        {
            sender = p;
            return true;
        }

        sender = null!;
        return false;
    }

    /// <summary>Determines whether <paramref name="player"/> is currently on the login screen.</summary>
    /// <param name="player">The candidate player object.</param>
    /// <param name="sender">The resolved player instance.</param>
    /// <returns><c>true</c> if on <see cref="PlayerState.LoginScreen"/>.</returns>
    public static bool IsLoginScreen(object player, out Player sender)
    {
        if (player is Player p && p.PlayerState.CurrentState == PlayerState.LoginScreen)
        {
            sender = p;
            return true;
        }

        sender = null!;
        return false;
    }

    /// <summary>Checks packet bounds against <paramref name="minLength"/> and <see cref="MaxPayloadBytes"/>.</summary>
    /// <param name="packet">The raw packet buffer.</param>
    /// <param name="minLength">Minimum required packet length.</param>
    /// <returns><c>true</c> if within valid bounds.</returns>
    public static bool IsWithinBounds(Memory<byte> packet, int minLength)
        => packet.Length >= minLength && packet.Length <= MaxPayloadBytes;
}