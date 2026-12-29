// <copyright file="SelectCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.PlayerActions.CashShop;
using Microsoft.Extensions.Logging;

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
            || await RefuseAsync(player, character).ConfigureAwait(false))
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var played = await rules.GetPlayedCharacterAsync(player, character).ConfigureAwait(false);
        var realm = player.GameContext.Realm;
        if ((played.CharacterClass is { } characterClass && !rules.IsClassAllowed(realm, characterClass))
            || (played.CurrentMap is { } map && !rules.IsMapAllowed(realm, map)))
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        await player.RunPersistenceExclusiveAsync(() => rules.RefundMasterSkillsAsync(player, played)).ConfigureAwait(false);
        CashShopActions.Leave(player);
        if (!await player.EnterWorldAsync(played).ConfigureAwait(false) && player.PlayerState.CurrentState == PlayerState.CharacterSelection)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <remarks>Without the list of the blocks nobody gets in.</remarks>
    private static async ValueTask<bool> RefuseAsync(Player player, DataModel.Entities.Character character)
    {
        try
        {
            return await BlockChecks.RefuseCharacterAsync(player, character).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The client waits for an answer.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "The blocks of the character {Character} can't be read.", character.Name);
            return true;
        }
    }
}
