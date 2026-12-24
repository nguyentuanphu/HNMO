// <copyright file="SelectCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.CashShop;

/// <summary>Brings a player with one of its characters into the world.</summary>
public class SelectCharacterAction
{
    /// <summary>Selects a character. Whoever asks for something impossible is disconnected.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Missing: effects which outlast a logout. Unconfirmed: the player is also disconnected if the
    /// map of the character isn't available, because the client would wait for ever.
    /// </remarks>
    public async ValueTask SelectCharacterAsync(Player player, string characterName)
    {
        var rules = player.GameContext.CharacterRules;
        if (player.PlayerState.CurrentState != PlayerState.CharacterSelection
            || player.Account?.Characters.FirstOrDefault(x => x.Name == characterName) is not { } character
            || await rules.RefuseBannedAsync(player, character).ConfigureAwait(false))
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var played = await rules.GetPlayedCharacterAsync(player, character).ConfigureAwait(false);
        await player.RunPersistenceExclusiveAsync(() => rules.RefundMasterSkillsAsync(player, played)).ConfigureAwait(false);
        await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
        if (!await player.EnterWorldAsync(played).ConfigureAwait(false) && player.PlayerState.CurrentState == PlayerState.CharacterSelection)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }
}
