// <copyright file="GensRankingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Properties;

/// <summary>Makes the ranking of the gens from time to time.</summary>
/// <remarks>The first one is made as soon as a game runs.</remarks>
[Guid("D3F86B2A-9C17-4E05-A4B9-8E1C7D2F6053")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GensRankingPlugIn_Name), Description = nameof(PlugInResources.GensRankingPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GensRankingPlugIn : IPeriodicTaskPlugIn
{
    private readonly ConditionalWeakTable<IGameContext, IReadOnlyDictionary<Guid, (GensType Gens, int Position)>> _applied = [];
    private int _isForced;

    /// <inheritdoc />
    /// <remarks>The game servers of the process share the ranking. Each one gives it to its own players.</remarks>
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (GensRegister.GetSettings(gameContext) is not { } settings)
        {
            return;
        }

        var ranking = GensRanking.Get(gameContext);
        if (Interlocked.Exchange(ref this._isForced, 0) != 0)
        {
            ranking.MakeDue();
        }

        await ranking.RunIfDueAsync(gameContext, settings).ConfigureAwait(false);
        if (ranking.Places is { } places && (!this._applied.TryGetValue(gameContext, out var applied) || applied != places))
        {
            this._applied.AddOrUpdate(gameContext, places);
            await GensRegister.ApplyRankingAsync(gameContext, settings, places).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Exchange(ref this._isForced, 1);
}
