// <copyright file="GensRanking.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The ranking of all members of both gens. All game servers of the process which use the same database share it.</summary>
public sealed class GensRanking
{
    private static readonly ConditionalWeakTable<IPersistenceContextProvider, GensRanking> Rankings = [];
    private readonly SemaphoreSlim _turn = new(1, 1);
    private DateTime? _lastEnd;
    private volatile bool _isDue;
    private volatile IReadOnlyDictionary<Guid, (GensType Gens, int Position)>? _places;

    private GensRanking()
    {
    }

    /// <summary>Gets the places by the ids of the characters; <c>null</c> before the first ranking. Each ranking makes a new object.</summary>
    public IReadOnlyDictionary<Guid, (GensType Gens, int Position)>? Places => this._places;

    /// <summary>Gets the ranking to which the members of a game belong.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The ranking.</returns>
    public static GensRanking Get(IGameContext context) => Rankings.GetValue(context.PersistenceContextProvider, _ => new());

    /// <summary>Opens a context for the objects of one type.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="context">The running game.</param>
    /// <returns>The context.</returns>
    public static IContext Open<T>(IGameContext context) => context.PersistenceContextProvider.CreateNewTypedContext(typeof(T), false, context.Configuration);

    /// <summary>Lets the next tick of any game server make the ranking.</summary>
    public void MakeDue() => this._isDue = true;

    /// <summary>Makes the ranking if it's time for it. Only one game server does it; the others don't wait.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>The task.</returns>
    public async ValueTask RunIfDueAsync(IGameContext context, GensConfiguration settings)
    {
        if (!await this._turn.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!this._isDue && context.Clock.UtcNow < this._lastEnd + settings.RankingInterval)
            {
                return;
            }

            this._isDue = false;
            try
            {
                await this.RunAsync(context, settings).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // It's tried again after the interval.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                context.LoggerFactory.CreateLogger<GensRanking>().LogError(ex, "The ranking of the gens couldn't be made.");
            }

            this._lastEnd = context.Clock.UtcNow;
        }
        finally
        {
            this._turn.Release();
        }
    }

    /// <summary>Does something while no ranking is made.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>The result.</returns>
    public async ValueTask<T> RunAloneAsync<T>(Func<ValueTask<T>> work)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            this._turn.Release();
        }
    }

    private static async ValueTask SaveAsync(IContext storage)
    {
        if (!await storage.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The ranking of the gens couldn't be stored.");
        }
    }

    private async ValueTask RunAsync(IGameContext context, GensConfiguration settings)
    {
        var places = new Dictionary<Guid, (GensType Gens, int Position)>();
        using (var storage = Open<GensMember>(context))
        {
            foreach (var gens in (await storage.GetAsync<GensMember>().ConfigureAwait(false)).Where(x => x.Gens != GensType.None).ToList().GroupBy(x => x.Gens))
            {
                var position = 0;
                foreach (var member in gens.OrderByDescending(x => x.Contribution).ThenBy(x => x.JoinedAt).ThenBy(x => x.Id))
                {
                    member.RankingPosition = ++position;
                    member.Rank = settings.GetRank(member.Contribution, position);
                    places[member.CharacterId] = (gens.Key, position);
                }
            }

            await SaveAsync(storage).ConfigureAwait(false);
        }

        this._places = places;
        var until = context.Clock.UtcNow - settings.AbuseResetTime;
        using var kills = Open<GensAbuse>(context);
        foreach (var entry in (await kills.GetAsync<GensAbuse>().ConfigureAwait(false)).Where(x => x.LastKillAt <= until).ToList())
        {
            await kills.DeleteAsync(entry).ConfigureAwait(false);
        }

        await SaveAsync(kills).ConfigureAwait(false);
    }
}
