// <copyright file="DeleteCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Deletes a character of the account.</summary>
public class DeleteCharacterAction
{
    /// <summary>Deletes a character, unless it's in a guild or still waits for the coins of a sale.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="securityCode">The security code of the account.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: the password of the account counts too. Whether the account is locked is checked last. If the deletion can't be saved,
    /// it's unknown what the database has kept, so the player is disconnected.
    /// </remarks>
    public ValueTask DeleteCharacterAsync(Player player, string characterName, string securityCode) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.PlayerState.CurrentState != PlayerState.CharacterSelection)
        {
            return;
        }

        var result = await TryDeleteAsync(player, characterName, securityCode).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowCharacterDeleteResponsePlugIn>(x => x.ShowCharacterDeleteResponseAsync(result)).ConfigureAwait(false);
        if (player.SavesDisabled)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    });

    private static async ValueTask<CharacterDeleteResult> TryDeleteAsync(Player player, string characterName, string securityCode)
    {
        if (player.Account is not { } account || account.Characters.FirstOrDefault(x => x.Name == characterName) is not { } character)
        {
            return CharacterDeleteResult.Unsuccessful;
        }

        if (player.GameContext is IGameServerContext { GuildServer: { } guilds }
            && await guilds.GetGuildPositionAsync(character.Id).ConfigureAwait(false) != GuildPosition.Undefined)
        {
            player.ShowMessage(PlayerMessage.CantDeleteGuildMember);
            return CharacterDeleteResult.Unsuccessful;
        }

        var restrictions = player.GameContext.Restrictions;
        if (restrictions.HasPendingSale(character))
        {
            return CharacterDeleteResult.Unsuccessful;
        }

        if ((account.SecurityCode.Length == 0 || account.SecurityCode != securityCode)
            && !await AccountPassword.IsRightAsync(player, securityCode).ConfigureAwait(false))
        {
            return CharacterDeleteResult.WrongSecurityCode;
        }

        if (await restrictions.RefuseLockedAsync(player, RestrictedAction.DeleteCharacter, null).ConfigureAwait(false))
        {
            return CharacterDeleteResult.Unsuccessful;
        }

        account.Characters.Remove(character);
        await player.PersistenceContext.DeleteAsync(character).ConfigureAwait(false);
        if (player.GameContext.PlugInManager.GetPlugInPoint<ICharacterDeletedPlugIn>() is { } plugIn)
        {
            await player.RunLoggedAsync(() => plugIn.CharacterDeletedAsync(player, character)).ConfigureAwait(false);
        }

        if (await player.SaveProgressAsync().ConfigureAwait(false))
        {
            return CharacterDeleteResult.Successful;
        }

        player.BlockSaves();
        return CharacterDeleteResult.Unsuccessful;
    }
}
