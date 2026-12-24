// <copyright file="GoblinPointsForPlayTimePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives players Goblin Points for the time which they are in the world. It begins anew when they leave it, or below the lowest level.</summary>
[Guid("29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
[PlugIn]
public class GoblinPointsForPlayTimePlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<GoblinPointsForPlayTimeConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>When the time of each player began. A character gets new attributes each time it comes into the world, so its old time doesn't count then.</summary>
    private readonly ConditionalWeakTable<IAttributeSystem, StrongBox<DateTime>> _begins = [];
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
            if (player.SelectedCharacter is null || player.Attributes is not { } attributes || player.Account is not { IsBot: false })
            {
                continue;
            }

            if (attributes[Stats.Level] < settings.MinimumLevel)
            {
                this._begins.Remove(attributes);
                continue;
            }

            var begin = this._begins.GetValue(attributes, _ => new(now));
            if (now - begin.Value >= settings.Interval)
            {
                begin.Value = now;

                // The other players and tasks don't wait for the database.
                _ = player.RunLoggedAsync(() => GiveAsync(player, settings.Points));
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: nothing happens, because the time of each player counts.</remarks>
    public void ForceStart()
    {
        // There is no timetable.
    }

    private static ValueTask GiveAsync(Player player, int points) => player.RunPersistenceExclusiveAsync(async () =>
    {
        const CashShopCoinType CoinType = CashShopCoinType.GoblinPoints;
        var given = Math.Min(points, int.MaxValue - (player.Account?.GetCoins(CoinType) ?? int.MaxValue));
        if (given > 0 && await player.ChangeCoinsAsync(CoinType, given, CashShopBalanceReason.PlayTime).ConfigureAwait(false))
        {
            player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.GoblinPointsForPlayTime, given));
        }
    });
}
