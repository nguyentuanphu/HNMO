// <copyright file="BlockChecks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Refuses what is blocked, and tells the player why.</summary>
internal static class BlockChecks
{
    private static readonly TimeSpan LogInterval = TimeSpan.FromMinutes(1);
    private static readonly ConditionalWeakTable<IGameContext, StrongBox<DateTime>> NextLogs = [];

    /// <summary>Refuses the login. The notice comes before the result.</summary>
    /// <param name="player">The player.</param>
    /// <param name="account">The account.</param>
    /// <returns>The result; <c>null</c> if nothing prevents the login.</returns>
    /// <remarks>Without the list nobody gets in, so an error is left to the caller.</remarks>
    public static async ValueTask<LoginResult?> RefuseLoginAsync(Player player, Account account)
    {
        var (blocks, now) = (player.GameContext.AccountBlocks, player.GameContext.Clock.UtcNow);
        var block = await blocks.GetLoginBlockAsync(account.LoginName, (player as IHasIpAddress)?.IpAddress, (player as IHasClientMachineId)?.ClientMachineId, now).ConfigureAwait(false);
        if (block is not null)
        {
            await SendNoticeAsync(player, blocks.CreateNotice(block)).ConfigureAwait(false);
        }

        if (account.State == AccountState.Banned || block is { End: null })
        {
            return LoginResult.AccountBlocked;
        }

        return block is not null || (account.State == AccountState.TemporarilyBanned && !await blocks.HasOnlyEndedAsync(BlockKind.Account, account.LoginName, now).ConfigureAwait(false))
            ? LoginResult.TemporaryBlocked
            : null;
    }

    /// <summary>Refuses the choice of a character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <returns><c>true</c> if it's blocked.</returns>
    /// <remarks>A character which is only marked as banned is refused like one with a block without an end, unless all its blocks are over. Without the list nobody can play it, so an error is left to the caller.</remarks>
    public static async ValueTask<bool> RefuseCharacterAsync(Player player, DataModel.Entities.Character character)
    {
        var (blocks, now) = (player.GameContext.AccountBlocks, player.GameContext.Clock.UtcNow);
        var block = await blocks.GetCharacterBlockAsync(character.Name, now).ConfigureAwait(false);
        if (block is null && character.CharacterStatus == CharacterStatus.Banned && !await blocks.HasOnlyEndedAsync(BlockKind.Character, character.Name, now).ConfigureAwait(false))
        {
            block = new("Character is currently banned.", "Nhân vật hiện đang bị khóa.", string.Empty, null) { Kind = BlockKind.Character };
        }

        return await TellAsync(player, block).ConfigureAwait(false);
    }

    /// <summary>Refuses a message.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if the player is muted, or if the list can't be read.</returns>
    public static async ValueTask<bool> RefuseMessageAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        AccountBlock? block;
        try
        {
            block = await player.GameContext.AccountBlocks.GetMuteAsync(account.LoginName, player.SelectedCharacter?.Name, now).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The message just isn't sent.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (IsTimeToLog(player.GameContext, now))
            {
                player.Logger.LogError(ex, "The blocks can't be read, so nobody can chat.");
            }

            return true;
        }

        return await TellAsync(player, block).ConfigureAwait(false);
    }

    /// <summary>Checks whether the last such error was logged long enough ago. Many players can write at the same time.</summary>
    private static bool IsTimeToLog(IGameContext game, DateTime now)
    {
        var next = NextLogs.GetValue(game, _ => new(DateTime.MinValue));
        lock (next)
        {
            if (now < next.Value)
            {
                return false;
            }

            next.Value = now + LogInterval;
            return true;
        }
    }

    private static async ValueTask<bool> TellAsync(Player player, AccountBlock? block)
    {
        if (block is null)
        {
            return false;
        }

        // The player waits for both, because the connection can end afterwards.
        var notice = player.GameContext.AccountBlocks.CreateNotice(block);
        await SendNoticeAsync(player, notice).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(player.GetText(notice.Text, notice.VietnameseText), MessageType.BlueNormal)).ConfigureAwait(false);
        return true;
    }

    private static ValueTask SendNoticeAsync(Player player, BlockNotice notice) => player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(x => x.SendBanNoticeAsync(notice.Json));
}
