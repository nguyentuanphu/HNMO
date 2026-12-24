// <copyright file="DiscordIntegrationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Discord;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views;
using Microsoft.Extensions.Logging;

/// <summary>Lets players link their account with a user of Discord.</summary>
public class DiscordIntegrationAction
{
    private const int ManyStarts = 256;

    private const int MaximumStarts = 8192;

    /// <summary>When the last code of an account was made. The packet and the command share it.</summary>
    private static readonly Dictionary<Guid, long> Starts = [];

    /// <summary>The same for players whose account has no id.</summary>
    private static readonly ConditionalWeakTable<Player, StrongBox<long>> OtherStarts = [];

    /// <summary>Gets how long a player waits for its next code.</summary>
    public static TimeSpan LinkCodeCooldown { get; } = TimeSpan.FromSeconds(30);

    /// <summary>Removes the link of an account.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it was linked.</returns>
    public static ValueTask<bool> UnlinkAsync(Player player)
        => player.Account is { } account ? new AccountLinkService(player.GameContext).UnlinkAsync(AccountLinkService.Discord, account.GetAccountId()) : new(false);

    /// <summary>Shows a player how it stands.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowIntegrationInfoAsync(Player player)
    {
        var info = await this.GetIntegrationInfoAsync(player).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IDiscordIntegrationViewPlugIn>(x => x.ShowDiscordIntegrationInfoAsync(info)).ConfigureAwait(false);
    }

    /// <summary>Shows a player a new code, or why there is none.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestLinkCodeAsync(Player player)
    {
        var (result, code) = (LinkCodeResult.TooSoon, string.Empty);
        if (this.TryStartLinkCode(player))
        {
            try
            {
                (result, code) = (LinkCodeResult.Success, await this.CreateLinkCodeAsync(player).ConfigureAwait(false));
            }
            catch (Exception exception)
            {
                player.Logger.LogError(exception, "The code to link an account couldn't be made.");
                result = LinkCodeResult.NotAvailable;
            }
        }

        await player.InvokeViewPlugInAsync<IDiscordIntegrationViewPlugIn>(x => x.ShowLinkCodeAsync(result, code, AccountLinkService.CodeLifetime)).ConfigureAwait(false);
    }

    /// <summary>Removes the link of an account and shows how it stands now.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask UnlinkAndShowInfoAsync(Player player)
    {
        await UnlinkAsync(player).ConfigureAwait(false);
        await this.ShowIntegrationInfoAsync(player).ConfigureAwait(false);
    }

    /// <summary>Gets how it stands for a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>All about it.</returns>
    public async ValueTask<DiscordIntegrationInfo> GetIntegrationInfoAsync(Player player)
    {
        var info = await player.GameContext.DiscordSettings.GetInfoAsync(player).ConfigureAwait(false);
        var link = player.Account is { } account ? await new AccountLinkService(player.GameContext).FindAsync(AccountLinkService.Discord, account.GetAccountId()).ConfigureAwait(false) : null;
        return info with { IsAccountLinked = link is not null, LinkedUserName = link?.ExternalUserName ?? string.Empty };
    }

    /// <summary>Reserves the next code for a player, if the last one isn't too new.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if a code can be made.</returns>
    public bool TryStartLinkCode(Player player)
    {
        var now = player.GameContext.Clock.GetTimestamp();
        lock (Starts)
        {
            if (GetId(player) is not { } id)
            {
                if (OtherStarts.TryGetValue(player, out var last) && IsNew(last.Value))
                {
                    return false;
                }

                OtherStarts.AddOrUpdate(player, new(now));
                return true;
            }

            if (Starts.TryGetValue(id, out var start) && IsNew(start))
            {
                return false;
            }

            if (Starts.Count >= ManyStarts)
            {
                foreach (var old in Starts.Where(x => !IsNew(x.Value)).Select(x => x.Key).ToList())
                {
                    Starts.Remove(old);
                }
            }

            if (Starts.Count >= MaximumStarts)
            {
                return false;
            }

            Starts[id] = now;
            return true;
        }

        bool IsNew(long start) => Stopwatch.GetElapsedTime(start, now) < LinkCodeCooldown;
    }

    /// <summary>Makes the reserved code. If that fails, the player doesn't have to wait.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The code.</returns>
    internal async ValueTask<string> CreateLinkCodeAsync(Player player)
    {
        try
        {
            return GetId(player) is { } id && player.SelectedCharacter is { } character
                ? await new AccountLinkService(player.GameContext).CreateCodeAsync(AccountLinkService.Discord, id, character.Name).ConfigureAwait(false)
                : throw new InvalidOperationException("Only a stored account can be linked, with a character.");
        }
        catch
        {
            lock (Starts)
            {
                _ = GetId(player) is { } id ? Starts.Remove(id) : OtherStarts.Remove(player);
            }

            throw;
        }
    }

    private static Guid? GetId(Player player) => player.Account?.GetAccountId() is { } id && id != Guid.Empty ? id : null;
}
