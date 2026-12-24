// <copyright file="StoredAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;

/// <summary>Finds accounts for a game master, also if nobody plays with them, and changes them.</summary>
/// <remarks>Missing: a player on another server isn't told, and stays there.</remarks>
internal static class StoredAccounts
{
    /// <summary>Changes the account with a login name.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">Changes the account.</param>
    /// <param name="then">What follows when it's saved, with the player if one is here.</param>
    /// <returns>The task.</returns>
    public static ValueTask ChangeByLoginNameAsync(Player player, string loginName, Action<Account> change, Func<Player?, ValueTask> then)
        => ChangeAsync(player, x => IsSame(x.Account?.LoginName, loginName), x => x.GetAccountByLoginNameAsync(loginName), () => PlayerMessage.AccountNotFound, change, then);

    /// <summary>Changes the account of a character.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="change">Changes the account.</param>
    /// <param name="then">What follows when it's saved, with the player if one is here.</param>
    /// <returns>The task.</returns>
    public static ValueTask ChangeByCharacterNameAsync(Player player, string characterName, Action<Account> change, Func<Player?, ValueTask> then)
        => ChangeAsync(
            player,
            x => x.Account?.Characters.Any(character => IsSame(character.Name, characterName)) is true,
            x => x.GetAccountByCharacterNameAsync(characterName),
            () => characterName.Length == 0 ? PlayerMessage.CharacterNameIsRequired : string.Format(PlayerMessage.CharacterNotFound, characterName),
            change,
            then);

    /// <summary>Checks whether two names mean the same.</summary>
    /// <param name="name">A name.</param>
    /// <param name="other">Another one.</param>
    /// <returns><c>true</c> if they do.</returns>
    public static bool IsSame(string? name, string other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    private static async ValueTask ChangeAsync(
        Player player,
        Func<Player, bool> isWanted,
        Func<IPlayerContext, ValueTask<Account?>> findStored,
        Func<string> getNotFound,
        Action<Account> change,
        Func<Player?, ValueTask> then)
    {
        var context = player.GameContext;
        if ((await context.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(isWanted) is { Account: { } current } target)
        {
            // The target may just wait for this game master.
            player.RunInBackground(async () =>
            {
                await target.RunPersistenceExclusiveAsync(() =>
                {
                    change(current);
                    return default;
                }).ConfigureAwait(false);
                await target.SaveProgressAsync().ConfigureAwait(false);
                await then(target).ConfigureAwait(false);
            });
            return;
        }

        using var stored = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        if (await findStored(stored).ConfigureAwait(false) is not { } account)
        {
            player.ShowMessage(getNotFound);
            return;
        }

        change(account);
        await stored.SaveChangesAsync().ConfigureAwait(false);
        await then(null).ConfigureAwait(false);
    }
}
