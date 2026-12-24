// <copyright file="GoblinPointsForPlayTimePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives goblin points for the time in the game.</summary>
/// <remarks>
/// Unconfirmed: the time begins anew with each connection, only counts with a character in the world, and an interval below the lowest level is lost.
/// Unconfirmed: the points of a day are counted in memory, so a restart of the server forgets them.
/// Unconfirmed: there are no points without a shop, and in the Arena.
/// </remarks>
[Guid("29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
[PlugIn]
public class GoblinPointsForPlayTimePlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<GoblinPointsForPlayTimeConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private readonly ConditionalWeakTable<Player, PlayTime> _times = [];
    private readonly ConcurrentDictionary<Guid, DayPoints> _days = [];

    /// <inheritdoc />
    public GoblinPointsForPlayTimeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GoblinPointsForPlayTimeConfiguration();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        if (settings.Interval <= TimeSpan.Zero || settings.Points <= 0 || gameContext.Realm == RealmKind.Arena || CashShopFeaturePlugIn.GetSettings(gameContext) is null)
        {
            return;
        }

        var now = gameContext.Clock.UtcNow;
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is null || player.Account is not { IsBot: false })
            {
                continue;
            }

            var time = this._times.GetValue(player, _ => new(now));
            if (now - time.SinceUtc < settings.Interval)
            {
                continue;
            }

            time.SinceUtc = now;
            if (player.Attributes?[Stats.Level] >= settings.MinimumLevel)
            {
                // The other players and tasks don't wait for the database.
                _ = player.RunLoggedAsync(() => this.GiveAsync(player, settings, DateOnly.FromDateTime(now)));
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: nothing happens, because the time of each player counts.</remarks>
    public void ForceStart()
    {
        // There is no timetable.
    }

    private ValueTask GiveAsync(Player player, GoblinPointsForPlayTimeConfiguration settings, DateOnly day) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.Account is not { } account)
        {
            return;
        }

        var id = account.GetAccountId();
        var earned = this._days.TryGetValue(id, out var today) && today.Day == day ? today.Points : 0;
        var points = settings.MaximumPointsPerDay > 0 ? Math.Min(settings.Points, settings.MaximumPointsPerDay - earned) : settings.Points;
        if (points > 0 && await player.ChangeCoinsAsync(CashShopReceipts.PlayTime, new(CashShopBalanceReason.PlayTime, CashShopCoinType.GoblinPoints, points)).ConfigureAwait(false))
        {
            this._days[id] = new(day, (int)Math.Min(int.MaxValue, (long)earned + points));
            player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.GoblinPointsForPlayTime, points));
        }
    });

    private readonly record struct DayPoints(DateOnly Day, int Points);

    private sealed class PlayTime(DateTime sinceUtc)
    {
        public DateTime SinceUtc { get; set; } = sinceUtc;
    }
}
