// <copyright file="DeleteCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Action to delete a character in the character selection screen.
/// </summary>
public class DeleteCharacterAction
{
    /// <summary>
    /// Tries to delete the character.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">Name of the character.</param>
    /// <param name="securityCode">The security code.</param>
    public async ValueTask DeleteCharacterAsync(Player player, string characterName, string securityCode)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var result = await this.DeleteCharacterRequestAsync(player, characterName, securityCode).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowCharacterDeleteResponsePlugIn>(p => p.ShowCharacterDeleteResponseAsync(result)).ConfigureAwait(false);
    }

    /// <summary>
    /// The deleted character's Gremory Case rewards go with it, as in the reference suite (owner decision 12 Dec 2026);
    /// the account's rewards stay.
    /// </summary>
    private static async ValueTask RemoveGremoryCaseRewardsAsync(Player player, DataModel.Entities.Character character)
    {
        if (player.Account is not { } account)
        {
            return;
        }

        try
        {
            var removed = await PlugIns.GremoryCase.GremoryCaseStore.RemoveCharacterAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, account.GetId(), character.GetId(), player.Logger).ConfigureAwait(false);
            if (removed > 0)
            {
                player.Logger.LogInformation("Gremory Case: {Count} reward(s) of the deleted character {Character} were removed.", removed, character.Name);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Gremory Case: the rewards of the deleted character {Character} couldn't be removed.", character.Name);
        }
    }

    private async ValueTask<CharacterDeleteResult> DeleteCharacterRequestAsync(Player player, string characterName, string securityCode)
    {
        if (player.PlayerState.CurrentState != PlayerState.CharacterSelection)
        {
            player.Logger.LogError($"Account {player.Account?.LoginName} not in the right state, but {player.PlayerState.CurrentState}.");
            return CharacterDeleteResult.Unsuccessful;
        }

        var character = player.Account!.Characters.FirstOrDefault(c => c.Name == characterName);

        if (character is null)
        {
            player.Logger.LogError("Character not found. Hacker maybe tried to delete other players character!" +
                                   Environment.NewLine + "\tAccName: " + player.Account.LoginName +
                                   Environment.NewLine + "\tTried to delete Character: " + characterName);

            return CharacterDeleteResult.Unsuccessful;
        }

        var checkAsPassword = string.IsNullOrEmpty(player.Account.SecurityCode);
        if (checkAsPassword && !BCrypt.Net.BCrypt.Verify(securityCode, player.Account.PasswordHash))
        {
            return CharacterDeleteResult.WrongSecurityCode;
        }

        if (!checkAsPassword && !SecurityCodeComparer.FixedTimeEquals(securityCode, player.Account.SecurityCode))
        {
            return CharacterDeleteResult.WrongSecurityCode;
        }

        if (player.GameContext is IGameServerContext gameServerContext && await gameServerContext.GuildServer.GetGuildPositionAsync(character.Id).ConfigureAwait(false) != GuildPosition.Undefined)
        {
            await player.ShowLocalizedBlueMessageAsync(PlayerMessage.CantDeleteGuildMember).ConfigureAwait(false);
            return CharacterDeleteResult.Unsuccessful;
        }

        if (PlayerShopCurrencies.PlayerStorePendingSaleStore.HasPendingForCharacter(character.Id, player.Logger))
        {
            player.Logger.LogWarning("Refused deleting character {Character} ({CharacterId}): pending personal-store coin sale or corrupt reservation row exists.", character.Name, character.Id);
            return CharacterDeleteResult.Unsuccessful;
        }

        foreach (var letter in character.Letters.ToList())
        {
            await LetterDeleteAction.DeleteBodyAsync(player.PersistenceContext, letter).ConfigureAwait(false);
        }

        player.Account.Characters.Remove(character);
        player.GameContext.PlugInManager.GetPlugInPoint<ICharacterDeletedPlugIn>()?.CharacterDeleted(player, character);
        await player.PersistenceContext.DeleteAsync(character).ConfigureAwait(false);
        await RemoveGremoryCaseRewardsAsync(player, character).ConfigureAwait(false);
        PlugIns.PlayerRanking.PlayerRankingPlugIn.ForgetDeletedCharacterWhenInactive(player.GameContext, character.Name);
        PlugIns.CustomRanks.CustomRanksPlugIn.ForgetDeletedCharacterWhenInactive(player.GameContext, character.Name);
        return CharacterDeleteResult.Successful;
    }
}