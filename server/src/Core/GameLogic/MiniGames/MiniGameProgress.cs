// <copyright file="MiniGameProgress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Counts the kills until the next change of a mini game.</summary>
/// <param name="events">The changes, one after the other.</param>
/// <param name="playerCount">The number of players at the beginning.</param>
/// <remarks>
/// Each change counts its own kills, and one kill never counts for two changes. Unconfirmed: a later change which needs no kills
/// comes together with the one before.
/// </remarks>
public sealed class MiniGameProgress(IEnumerable<MiniGameChangeEvent> events, int playerCount)
{
    private readonly Lock _lock = new();
    private readonly List<MiniGameChangeEvent> _events = [.. events.OrderBy(x => x.Index)];
    private int _index;
    private int _kills;

    /// <summary>Gets the change which comes next; <c>null</c> after the last one.</summary>
    public MiniGameChangeEvent? Next
    {
        get
        {
            lock (this._lock)
            {
                return this._events.ElementAtOrDefault(this._index);
            }
        }
    }

    /// <summary>Gets the number of kills which the next change needs as a whole.</summary>
    public int NecessaryKills
    {
        get
        {
            lock (this._lock)
            {
                return this._events.ElementAtOrDefault(this._index) is { } next ? this.GetNecessaryKills(next) : 0;
            }
        }
    }

    /// <summary>Gets the number of kills which are still necessary for the next change.</summary>
    public int MissingKills
    {
        get
        {
            lock (this._lock)
            {
                return this._events.ElementAtOrDefault(this._index) is { } next ? this.GetNecessaryKills(next) - this._kills : 0;
            }
        }
    }

    /// <summary>Gets the changes which come at the beginning.</summary>
    /// <returns>The changes.</returns>
    public IReadOnlyList<MiniGameChangeEvent> Begin()
    {
        lock (this._lock)
        {
            return this.Advance();
        }
    }

    /// <summary>Counts a kill.</summary>
    /// <param name="killed">Who was killed.</param>
    /// <returns>The changes which it causes.</returns>
    public IReadOnlyList<MiniGameChangeEvent> Count(IAttackable killed)
    {
        lock (this._lock)
        {
            if (this._events.ElementAtOrDefault(this._index) is not { } next || !IsTarget(next, killed))
            {
                return [];
            }

            this._kills++;
            return this.Advance();
        }
    }

    /// <summary>Checks whether a kill counts.</summary>
    /// <remarks>Unconfirmed: a summoned monster isn't one of the event, and the lowest level is also checked for a specific one.</remarks>
    private static bool IsTarget(MiniGameChangeEvent change, IAttackable killed)
    {
        var isTarget = change.Target switch
        {
            KillTarget.AnyObject => killed.Kind != CombatantKind.SummonedMonster,
            KillTarget.AnyMonster => killed is Monster { Kind: not CombatantKind.SummonedMonster },
            _ => killed is NonPlayerCharacter npc && npc.Definition == change.TargetDefinition,
        };
        return isTarget && (change.MinimumTargetLevel is not { } level || killed.Attributes[CombatAttribute.Level] >= level);
    }

    private int GetNecessaryKills(MiniGameChangeEvent change) => change.NumberOfKills * (change.MultiplyKillsByPlayers ? playerCount : 1);

    private List<MiniGameChangeEvent> Advance()
    {
        var result = new List<MiniGameChangeEvent>();
        while (this._events.ElementAtOrDefault(this._index) is { } next && this._kills >= this.GetNecessaryKills(next))
        {
            result.Add(next);
            this._index++;
            this._kills = 0;
        }

        return result;
    }
}
