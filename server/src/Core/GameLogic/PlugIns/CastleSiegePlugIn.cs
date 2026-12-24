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
[Guid("0B7F6C52-8D13-4E4A-9C1B-6A52E0D9F374")]
[PlugIn]
public class CastleSiegePlugIn : IPeriodicTaskPlugIn, IScheduledPlugIn, IObjectAddedToMapPlugIn, IPlayerSpawnGateSelectionPlugIn, IPlayerTalkToNpcPlugIn
{
    // Another instance of the same plug-in goes on with the same siege.
    private static readonly ConditionalWeakTable<IGameContext, Siege> Sieges = [];
    private int _forcedStarts;

    /// <summary>Gets the siege of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The siege; <c>null</c> if there is none, if it's switched off or if it isn't ready yet.</returns>
    public static CastleSiegeContext? GetContext(IGameContext gameContext)
        => Sieges.TryGetValue(gameContext, out var siege) && siege.Context is { IsReady: true, Configuration.Enabled: true } context ? context : null;

    /// <inheritdoc />
    /// <remarks>It has no timetable in its own settings, so nobody can tell it without the running game. Unconfirmed: that this is empty.</remarks>
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => null;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the siege goes to its next state, which stays until the timetable has another one.</remarks>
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

            return;
        }

        var forcedStarts = Volatile.Read(ref this._forcedStarts);
        var siege = Sieges.GetValue(gameContext, x => new(new(x), forcedStarts));
        await siege.Context.UpdateAsync().ConfigureAwait(false);
        if (siege.TrySee(forcedStarts) && siege.Context.IsReady)
        {
            var next = siege.Context.State == CastleSiegeState.EndCycle ? CastleSiegeState.Idle1 : siege.Context.State + 1;
            await siege.Context.ChangeStateAsync(next).ConfigureAwait(false);
        }

        if (siege.Context.IsReady)
        {
            await siege.Context.Battle.UpdateAsync().ConfigureAwait(false);
        }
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

    private sealed class Siege(CastleSiegeContext context, int seenForcedStarts)
    {
        private int _seenForcedStarts = seenForcedStarts;

        public CastleSiegeContext Context => context;

        public bool TrySee(int forcedStarts) => Interlocked.Exchange(ref this._seenForcedStarts, forcedStarts) != forcedStarts;
    }
}
