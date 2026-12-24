// <copyright file="GoblinPointsForPlayTimePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives players Goblin Points for the time which they are in the world. It begins anew when they leave it, or below the lowest level.</summary>
[Guid("29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GoblinPointsForPlayTimePlugIn_Name), Description = nameof(PlugInResources.GoblinPointsForPlayTimePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GoblinPointsForPlayTimePlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<GoblinPointsForPlayTimeConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>When the time of each player began. A character gets new attributes each time it comes into the world, so its old time doesn't count then.</summary>
    private readonly ConditionalWeakTable<IAttributeSystem, PlayTime> _playTimes = [];
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextChecks = [];

    /// <inheritdoc />
    public GoblinPointsForPlayTimeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new GoblinPointsForPlayTimeConfiguration();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new();
        var now = gameContext.Clock.UtcNow;
        var nextCheck = this._nextChecks.GetValue(gameContext, _ => new(now));
        if (now < nextCheck.Value || settings.Interval <= TimeSpan.Zero || settings.Points <= 0 || CashShopFeaturePlugIn.GetSettings(gameContext) is null)
        {
            return;
        }

        nextCheck.Value = now + CheckInterval;
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is null || player.Attributes is not { } attributes || player.Account is not { IsBot: false } || (player is Offline.OfflinePlayer && !settings.IncludeOfflineLeveling))
            {
                continue;
            }

            if (attributes[Stats.Level] < settings.MinimumLevel)
            {
                this._playTimes.Remove(attributes);
                continue;
            }

            var playTime = this._playTimes.GetValue(attributes, _ => new(now));
            if (now - playTime.Begin >= settings.Interval && playTime.TryBeginGiving())
            {
                // The other players and tasks don't wait for the database.
                _ = player.RunLoggedAsync(() => GiveAsync(player, settings.Points, playTime, now));
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: nothing happens, because the time of each player counts.</remarks>
    public void ForceStart()
    {
        // There is no timetable.
    }

    /// <summary>Gives the points. If that isn't possible now, the time still counts, and the next check tries it again.</summary>
    private static async ValueTask GiveAsync(Player player, int points, PlayTime playTime, DateTime now)
    {
        const CashShopCoinType CoinType = CashShopCoinType.GoblinPoints;
        try
        {
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                var given = Math.Min(points, int.MaxValue - (player.Account?.GetCoins(CoinType) ?? int.MaxValue));
                if (given > 0 && await player.ChangeCoinsAsync(CoinType, given, CashShopBalanceReason.PlayTime).ConfigureAwait(false))
                {
                    playTime.Begin = now;
                    player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.GoblinPointsForPlayTime, given));
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            playTime.EndGiving();
        }
    }

    /// <summary>The time of a player.</summary>
    /// <param name="begin">When it began.</param>
    private sealed class PlayTime(DateTime begin)
    {
        private int _isGiving;

        /// <summary>Gets or sets when the time began.</summary>
        public DateTime Begin { get; set; } = begin;

        /// <summary>Marks that points are given now.</summary>
        /// <returns><c>false</c> if the last check is still doing that.</returns>
        public bool TryBeginGiving() => Interlocked.Exchange(ref this._isGiving, 1) == 0;

        /// <summary>Marks that the points were given, or that it wasn't possible.</summary>
        public void EndGiving() => Volatile.Write(ref this._isGiving, 0);
    }
}
