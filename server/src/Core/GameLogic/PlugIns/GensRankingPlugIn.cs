// <copyright file="GensRankingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Gens;

/// <summary>Makes the ranking of the gens from time to time.</summary>
/// <remarks>Unconfirmed: the first one is made as soon as a game runs.</remarks>
[Guid("D3F86B2A-9C17-4E05-A4B9-8E1C7D2F6053")]
[PlugIn]
public class GensRankingPlugIn : IPeriodicTaskPlugIn
{
    private readonly ConditionalWeakTable<IGameContext, Schedule> _schedules = [];
    private int _forcedStarts;

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (GensRegister.GetSettings(gameContext) is not { } settings)
        {
            return;
        }

        var schedule = this._schedules.GetOrCreateValue(gameContext);
        var forcedStarts = Volatile.Read(ref this._forcedStarts);
        var now = gameContext.Clock.UtcNow;
        if (now < schedule.LastRunUtc + settings.RankingInterval && forcedStarts == schedule.SeenForcedStarts)
        {
            return;
        }

        (schedule.LastRunUtc, schedule.SeenForcedStarts) = (now, forcedStarts);
        await GensRegister.Get(gameContext).MakeRankingAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    private sealed class Schedule
    {
        public DateTime LastRunUtc { get; set; }

        public int SeenForcedStarts { get; set; }
    }
}
