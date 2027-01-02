// <copyright file="GoblinPointsForPlayTimePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Gives players Goblin Points for their play time.
/// </summary>
/// <remarks>
/// A player gets the points each time it played for the configured interval since it entered
/// the game or got the points the last time. Rewards are persisted immediately via an atomic
/// relative coin update (with a balance receipt) or a pending <see cref="CashShopCoinGrant"/>
/// ledger entry instead of leaving an unsaved in-memory balance change.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoblinPointsForPlayTimePlugIn_Name), Description = nameof(PlugInResources.GoblinPointsForPlayTimePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
public class GoblinPointsForPlayTimePlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<GoblinPointsForPlayTimeConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <summary>
    /// The time between the checks of the play time of the players.
    /// </summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _countingSince = new();
    private readonly ConditionalWeakTable<Player, ConcurrentDictionary<string, byte>> _pendingReceiptRefs = new();

    /// <summary>The time of the next run, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _schedule = new();

    /// <inheritdoc />
    public GoblinPointsForPlayTimeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (!this._schedule.TryStartRun(gameContext, CheckInterval))
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (CashShopFeaturePlugIn.GetSettings(gameContext) is null)
        {
            return;
        }

        var configuration = this.Configuration ??= new GoblinPointsForPlayTimeConfiguration();
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (!this.IsEligible(player, configuration))
            {
                this._countingSince.Remove(player);
                continue;
            }

            var countingSince = this._countingSince.GetValue(player, _ => new StrongBox<DateTime>(now));
            if (now - countingSince.Value < configuration.Interval)
            {
                continue;
            }

            countingSince.Value = now;
            await this.GivePointsAsync(player, configuration.Points).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        this._schedule.ForceStart();
    }

    /// <inheritdoc />
    public object CreateDefaultConfig()
    {
        return new GoblinPointsForPlayTimeConfiguration();
    }

    private bool IsEligible(Player player, GoblinPointsForPlayTimeConfiguration configuration)
    {
        return player.PlayerState.CurrentState == PlayerState.EnteredWorld
               && player.Account is { IsBot: false }
               && (configuration.IncludeOfflineLeveling || player is not OfflinePlayer)
               && (player.Attributes?[Stats.Level] ?? 0) >= configuration.MinimumLevel;
    }

    private const string GrantedBy = "Play time";

    private async ValueTask GivePointsAsync(Player player, int points)
    {
        if (points <= 0 || player.Account is not { IsBot: false } account)
        {
            return;
        }

        try
        {
            var credit = 0;
            var credited = await player.RunPersistenceExclusiveAsync(async () =>
            {
                if (player.SavesDisabled || player.PersistenceContext is ISaveBlockingContext { SavesBlocked: true } || !player.IsEveryItemStored)
                {
                    return false;
                }

                // Retry any balance receipt whose prior save returned false before awarding more points
                // (even if the balance is now capped at int.MaxValue). Do not issue further direct credits until flushed.
                if (this._pendingReceiptRefs.TryGetValue(player, out var pendingReceipts) && !pendingReceipts.IsEmpty)
                {
                    if (await player.SaveProgressAsync().ConfigureAwait(false))
                    {
                        pendingReceipts.Clear();
                    }
                    else
                    {
                        player.Logger.LogError(
                            "Play time couldn't flush {Count} pending balance receipt(s) for player {Player}; will retry next tick without issuing further credits.",
                            pendingReceipts.Count,
                            player);
                        return false;
                    }
                }

                credit = (int)Math.Min(points, Math.Max(0L, (long)int.MaxValue - account.GoblinPoints));
                if (credit <= 0)
                {
                    return false;
                }

                var accountId = account.GetId();
                var hasDirtyCoinEdits = accountId != Guid.Empty
                    && (player.PersistenceContext.HasModifiedAccountCoins(accountId)
                        || VipWallet.HasUnconfirmed(player.PersistenceContext)
                        || GiftBoxCollection.HasUnconfirmed(player.PersistenceContext));
                if (SharedAccountStore.Current is null && accountId != Guid.Empty && !hasDirtyCoinEdits)
                {
                    var updated = await player.PersistenceContext
                        .TryAdjustAccountCoinsAsync(accountId, 0, 0, credit)
                        .ConfigureAwait(false);
                    if (updated is { } balances)
                    {
                        account.GoblinPoints = balances.GoblinPoints;
                        try
                        {
                            var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, CashShopCoinType.GoblinPoints, credit, CashShopBalanceReason.PlayTime);
                            if (receipt is not null)
                            {
                                var receiptRef = $"playtime:{accountId:N}:{Guid.NewGuid():N}";
                                receipt.Reference = receiptRef;
                                var playerPending = this._pendingReceiptRefs.GetOrCreateValue(player);
                                playerPending.TryAdd(receiptRef, 0);
                                if (await player.SaveProgressAsync().ConfigureAwait(false))
                                {
                                    playerPending.TryRemove(receiptRef, out _);
                                }
                                else
                                {
                                    player.Logger.LogError(
                                        "Play time credited {Credit} Goblin Points to account {AccountId} ({Player}), but saving the balance receipt {Reference} returned false; queued for idempotent retry.",
                                        credit,
                                        accountId,
                                        player,
                                        receiptRef);
                                }
                            }
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            player.Logger.LogError(
                                ex,
                                "Play time credited {Credit} Goblin Points to account {AccountId} ({Player}), but recording/saving the balance receipt threw; player will still be notified.",
                                credit,
                                accountId,
                                player);
                        }

                        return true;
                    }

                    // Distinguish cap saturation from a missing or blocked account so we never insert a
                    // FK-violating grant for a missing account or overflow the persisted balance.
                    var dbBalances = await player.PersistenceContext
                        .TryAdjustAccountCoinsAsync(accountId, 0, 0, 0)
                        .ConfigureAwait(false);
                    if (dbBalances is not { } current)
                    {
                        player.Logger.LogWarning(
                            "Play time skipped Goblin Points credit for account {AccountId} ({Player}): account is missing, blocked, or out of range.",
                            accountId,
                            player);
                        return false;
                    }

                    credit = (int)Math.Min(credit, Math.Max(0L, (long)int.MaxValue - current.GoblinPoints));
                    if (credit <= 0)
                    {
                        return false;
                    }

                    hasDirtyCoinEdits = player.PersistenceContext.HasModifiedAccountCoins(accountId)
                        || VipWallet.HasUnconfirmed(player.PersistenceContext)
                        || GiftBoxCollection.HasUnconfirmed(player.PersistenceContext);
                }

                if (hasDirtyCoinEdits)
                {
                    // Defer persistence while uncommitted coin edits or unconfirmed wallet/gift-box ops exist.
                    return false;
                }

                var grant = CashShopCoinExtensions.CreatePendingCoinGrant(
                    player.PersistenceContext,
                    accountId,
                    CashShopCoinType.GoblinPoints,
                    credit,
                    CashShopBalanceReason.PlayTime,
                    GrantedBy,
                    "playtime");

                if (!await player.SaveProgressAsync().ConfigureAwait(false))
                {
                    await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, grant).ConfigureAwait(false);
                    return false;
                }

                await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);

            if (credited)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GoblinPointsForPlayTime), credit).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Error when giving Goblin Points for the play time of player {player}.", player);
        }
    }
}
