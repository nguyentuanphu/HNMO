// <copyright file="PerServerSchedule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// The time of the next run of a periodic task, kept for each game server on its own.
/// </summary>
/// <remarks>
/// All game servers of a program share one instance of a plug-in, and each calls <see cref="IPeriodicTaskPlugIn.ExecuteTaskAsync"/>
/// with its own timer. With one time for all of them, the server whose timer comes first takes the run and the others skip it:
/// with three game servers, each ran the task about every third interval only. A task which is done once for the whole program
/// (e.g. the payout of a shared store) doesn't need this class.
/// </remarks>
public sealed class PerServerSchedule
{
    private readonly ConditionalWeakTable<IGameContext, StrongBox<long>> _dueTicks = new();

    private readonly TimeProvider _timeProvider;

    private long _firstDueTicks;

    /// <summary>
    /// Initializes a new instance of the <see cref="PerServerSchedule"/> class.
    /// </summary>
    /// <param name="firstDelay">The time from now until the first run; by default, a server is due at its first call.</param>
    /// <param name="timeProvider">The time provider; <see cref="TimeProvider.System"/> by default.</param>
    public PerServerSchedule(TimeSpan firstDelay = default, TimeProvider? timeProvider = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._firstDueTicks = firstDelay > TimeSpan.Zero ? this.NowTicks + firstDelay.Ticks : 0;
    }

    private long NowTicks => this._timeProvider.GetUtcNow().UtcTicks;

    /// <summary>
    /// Gets whether a run is due on the given game server, without taking it.
    /// </summary>
    /// <param name="gameContext">The game context of the server.</param>
    /// <returns><c>true</c>, if a run is due.</returns>
    public bool IsDue(IGameContext gameContext) => this.NowTicks >= Volatile.Read(ref this.GetDueTicks(gameContext).Value);

    /// <summary>
    /// Takes the run of the given game server, if one is due there.
    /// </summary>
    /// <param name="gameContext">The game context of the server.</param>
    /// <param name="interval">The time until the next run on this server.</param>
    /// <returns><c>true</c>, if the run is due and the caller has to carry it out.</returns>
    public bool TryStartRun(IGameContext gameContext, TimeSpan interval)
    {
        var dueTicks = this.GetDueTicks(gameContext);
        var due = Volatile.Read(ref dueTicks.Value);
        var now = this.NowTicks;

        // The timer of a server doesn't wait for its last call, so calls can overlap: only one of them gets the run.
        return now >= due && Interlocked.CompareExchange(ref dueTicks.Value, now + interval.Ticks, due) == due;
    }

    /// <summary>
    /// Sets the time of the next run on the given game server.
    /// </summary>
    /// <param name="gameContext">The game context of the server.</param>
    /// <param name="delay">The time from now until the next run.</param>
    public void ScheduleNextRun(IGameContext gameContext, TimeSpan delay)
        => Volatile.Write(ref this.GetDueTicks(gameContext).Value, this.NowTicks + delay.Ticks);

    /// <summary>
    /// Makes the next run due at once on every game server.
    /// </summary>
    public void ForceStart()
    {
        Volatile.Write(ref this._firstDueTicks, 0);
        foreach (var (_, dueTicks) in this._dueTicks)
        {
            Volatile.Write(ref dueTicks.Value, 0);
        }
    }

    private StrongBox<long> GetDueTicks(IGameContext gameContext)
        => this._dueTicks.GetValue(gameContext, _ => new StrongBox<long>(Volatile.Read(ref this._firstDueTicks)));
}
