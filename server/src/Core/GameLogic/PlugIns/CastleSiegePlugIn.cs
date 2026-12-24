// <copyright file="CastleSiegePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>Lets the castle siege go through its week. The arena and the classic realm don't have it.</summary>
/// <remarks>Missing: the identifier of the original plug-in, so this one is new. The specifications don't name it.</remarks>
[Guid("B7F62FA9-59E6-49E9-B499-0358A14957CF")]
[PlugIn]
public class CastleSiegePlugIn : IPeriodicTaskPlugIn, IScheduledPlugIn, IObjectAddedToMapPlugIn, IPlayerSpawnGateSelectionPlugIn, IPlayerTalkToNpcPlugIn
{
    // Another instance of the same plug-in goes on with the same siege.
    private static readonly ConditionalWeakTable<IGameContext, Siege> Sieges = [];
    private int _forcedStarts;
    private volatile IReadOnlyCollection<CastleSiegeStateScheduleEntry> _schedule = [];

    /// <summary>Gets what the administration can do.</summary>
    public CastleSiegeAdministration Administration { get; } = new();

    /// <summary>Gets the siege of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The siege; <c>null</c> if there is none, if it's switched off or if it isn't ready yet.</returns>
    public static CastleSiegeContext? GetContext(IGameContext gameContext)
        => Sieges.TryGetValue(gameContext, out var siege) && siege.Context is { IsReady: true, Configuration.Enabled: true } context ? context : null;

    /// <inheritdoc />
    /// <remarks>It's the next battle. The timetable belongs to the game, so it's only known after the first second.</remarks>
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone)
        => CastleSiegePeriod.FindNextStart(this._schedule, CastleSiegeState.Start, TimeZoneInfo.ConvertTimeFromUtc(utcNow, serverTimeZone)) is { } time
            ? CastleSiegePeriod.ToUtc(time, serverTimeZone)
            : null;

    /// <inheritdoc />
    /// <remarks>The battle begins, and lasts as long as planned.</remarks>
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext.Realm is RealmKind.Arena or RealmKind.Classic || gameContext.Configuration.CastleSiegeConfiguration is not { Enabled: true })
        {
            if (Sieges.TryGetValue(gameContext, out var old))
            {
                await old.Context.Battle.StopAsync().ConfigureAwait(false);
            }

            this._schedule = [];
            return;
        }

        var forcedStarts = Volatile.Read(ref this._forcedStarts);
        var siege = Sieges.GetValue(gameContext, x => new(new(x), forcedStarts));
        this._schedule = CastleSiegePeriod.IsPossible(gameContext.Configuration.CastleSiegeConfiguration.StateSchedule) ? [.. gameContext.Configuration.CastleSiegeConfiguration.StateSchedule] : [];
        if (siege.TrySee(forcedStarts) && !siege.Context.IsEventRunning)
        {
            siege.Context.ForceState(CastleSiegeState.Start);
        }

        await siege.Context.UpdateAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        => addedObject is Player player && GetContext(player.GameContext) is { } siege ? siege.Battle.ShowStateAsync(player) : default;

    /// <inheritdoc />
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        if (GetContext(player.GameContext)?.Battle.GetSpawnGate(player) is { } gate)
        {
            args.Gate = gate;
        }

        return default;
    }

    /// <inheritdoc />
    /// <remarks>Only the crown and its switches; the lever and the machines have their own plug-ins.</remarks>
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && npc.Definition.Number is CastleSiegeBattle.CrownNumber or CastleSiegeBattle.FirstSwitchNumber or CastleSiegeBattle.SecondSwitchNumber)
        {
            eventArgs.HasBeenHandled = true;
            if (GetContext(player.GameContext) is { } siege)
            {
                await siege.Battle.TouchAsync(player, npc).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Determines whether a player is on the map of the castle, and there is a siege.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it's so.</returns>
    internal static bool IsOnCastleMap(Player player)
        => GetContext(player.GameContext)?.Configuration?.CastleSiegeMapDefinition is { } map && player.CurrentMap?.Definition.Number == map.Number;

    private sealed class Siege(CastleSiegeContext context, int seenForcedStarts)
    {
        private int _seenForcedStarts = seenForcedStarts;

        public CastleSiegeContext Context => context;

        public bool TrySee(int forcedStarts) => Interlocked.Exchange(ref this._seenForcedStarts, forcedStarts) != forcedStarts;
    }
}
