// <copyright file="GoblinPointsForPlayTimePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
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

    private DateTime _nextRunUtc = DateTime.UtcNow;

    /// <inheritdoc />
    public GoblinPointsForPlayTimeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = DateTime.UtcNow;
        if (now < this._nextRunUtc)
        {
            return;
        }

        this._nextRunUtc = now + CheckInterval;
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
        this._nextRunUtc = DateTime.UtcNow;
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
                credit = (int)Math.Min(points, Math.Max(0L, (long)int.MaxValue - account.GoblinPoints));
                if (credit <= 0)
                {
                    return false;
                }

                var accountId = account.GetId();
                if (SharedAccountStore.Current is null && accountId != Guid.Empty)
                {
                    var updated = await player.PersistenceContext
                        .TryAdjustAccountCoinsAsync(accountId, 0, 0, credit)
                        .ConfigureAwait(false);
                    if (updated is { } balances)
                    {
                        account.GoblinPoints = balances.GoblinPoints;
                        CashShopBalanceReceipt.Record(player.PersistenceContext, account, CashShopCoinType.GoblinPoints, credit, CashShopBalanceReason.PlayTime);
                        await player.SaveProgressAsync().ConfigureAwait(false);
                        return true;
                    }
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
