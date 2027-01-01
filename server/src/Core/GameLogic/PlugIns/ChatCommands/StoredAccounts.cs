// <copyright file="StoredAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;

/// <summary>Finds accounts for a game master, also if nobody plays with them, and changes them.</summary>
/// <remarks>Missing: a player on another server isn't told, and stays there.</remarks>
internal static class StoredAccounts
{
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

    /// <summary>Bans an account. A player on this server has to leave first.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="isWanted">Finds the player who is here.</param>
    /// <param name="findStored">Finds the stored account.</param>
    /// <param name="showSuccess">Tells the game master that it's stored.</param>
    /// <returns>The task.</returns>
    public static async ValueTask BanAsync(Player player, Func<Player, bool> isWanted, Func<IPlayerContext, ValueTask<Account?>> findStored, Action showSuccess)
    {
        if ((await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(isWanted) is { } target)
        {
            // Persist the ban before disconnecting so the banned account cannot reconnect in the gap.
            player.RunInBackground(async () =>
            {
                if (await StoreAsync().ConfigureAwait(false))
                {
                    target.ShowMessage(() => PlayerMessage.DisconnectedByGameMaster);
                    await target.DisconnectAsync().ConfigureAwait(false);
                }
            });
            return;
        }

        await StoreAsync().ConfigureAwait(false);

        async ValueTask<bool> StoreAsync()
        {
            string? bannedLogin = null;
            if (await ChangeStoredAsync(player, findStored, x =>
                {
                    x.State = AccountState.Banned;
                    bannedLogin = x.LoginName;
                }).ConfigureAwait(false))
            {
                ActivityLogEmitter.EmitAdminNotice(player, "BanAccount", bannedLogin, null, details: "State=Banned");
                showSuccess();
                return true;
            }

            player.ShowMessage(() => PlayerMessage.AccountNotFound);
            return false;
        }
    }

    /// <summary>Ends the ban of an account, unless it was deleted.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="findStored">Finds the stored account.</param>
    /// <param name="showSuccess">Tells the game master that it's stored.</param>
    /// <returns>The task.</returns>
    public static async ValueTask UnbanAsync(Player player, Func<IPlayerContext, ValueTask<Account?>> findStored, Action showSuccess)
    {
        using var stored = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        if (await findStored(stored).ConfigureAwait(false) is not { } account)
        {
            player.ShowMessage(() => PlayerMessage.AccountNotFound);
        }
        else if (await player.GameContext.AccountBlocks.IsDeletedAsync(account.LoginName).ConfigureAwait(false))
        {
            player.ShowMessage(() => player.GetText("This account was deleted. It can only be restored in the admin panel.", "Tài khoản này đã bị xóa. Chỉ có thể khôi phục nó trong trang quản trị."));
        }
        else
        {
            var remaining = await player.GameContext.AccountBlocks
                .GetLongestActiveBlockAsync(BlockKind.Account, account.LoginName, player.GameContext.Clock.UtcNow)
                .ConfigureAwait(false);
            var recalculatedState = AccountBlocks.RecalculateAccountState(remaining);
            if (account.State != recalculatedState)
            {
                account.State = recalculatedState;
                await stored.SaveChangesAsync().ConfigureAwait(false);
            }

            if (remaining is null)
            {
                ActivityLogEmitter.EmitAdminNotice(player, "UnbanAccount", account.LoginName, null, details: $"State={recalculatedState}");
                showSuccess();
            }
            else
            {
                ActivityLogEmitter.EmitAdminNotice(
                    player,
                    "BanRemains",
                    account.LoginName,
                    null,
                    details: $"State={recalculatedState};RemainingBan={remaining.Kind};IssuedAtUtc={remaining.IssuedAtUtc:O}");
                player.ShowMessage(() => player.GetText(
                    $"One ban was lifted, but the account remains {recalculatedState} due to another active ban.",
                    $"Một lệnh khóa đã được gỡ, nhưng tài khoản vẫn ở trạng thái {recalculatedState} do còn lệnh khóa khác đang hiệu lực."));
            }
        }
    }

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

        if (await ChangeStoredAsync(player, findStored, change).ConfigureAwait(false))
        {
            await then(null).ConfigureAwait(false);
        }
        else
        {
            player.ShowMessage(getNotFound);
        }
    }

    private static async ValueTask<bool> ChangeStoredAsync(Player player, Func<IPlayerContext, ValueTask<Account?>> findStored, Action<Account> change)
    {
        using var stored = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        if (await findStored(stored).ConfigureAwait(false) is not { } account)
        {
            return false;
        }

        change(account);
        await stored.SaveChangesAsync().ConfigureAwait(false);
        return true;
    }
}
