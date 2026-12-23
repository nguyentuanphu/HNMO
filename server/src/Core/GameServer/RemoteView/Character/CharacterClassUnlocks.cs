// <copyright file="CharacterClassUnlocks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.GameLogic.PlayerActions.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Knows which special classes a player can choose for a new character.</summary>
internal static class CharacterClassUnlocks
{
    /// <summary>Gets the classes.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The flags of the classes. Unconfirmed: of those which the account has or which its characters have reached.</returns>
    public static CharacterCreationUnlockFlags GetUnlockedClasses(this RemotePlayer player)
        => player.Account is { } account
            ? (CharacterCreationUnlockFlags)player.GameContext.Configuration.CharacterClasses
                .Where(x => x.CanGetCreated && CreateCharacterAction.IsAvailable(account, x)).Aggregate(0, (flags, x) => flags | x.CreationAllowedFlag)
            : CharacterCreationUnlockFlags.None;
}
