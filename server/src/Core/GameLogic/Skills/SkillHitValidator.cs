// <copyright file="SkillHitValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>
/// Remembers on which areas a player just used skills. For some skills the client names the targets, and it may only name those there.
/// </summary>
/// <remarks>
/// Missing: the counter of the hits, and the skills which count in their own way; they come with the packets. Unconfirmed: an area is
/// round and reaches as far as the skill, plus two tiles, around the player and around the place which the client named.
/// </remarks>
/// <param name="clock">The clock.</param>
public sealed class SkillHitValidator(IClock clock)
{
    /// <summary>How many tiles a target can be farther away, because it moves meanwhile.</summary>
    public const int RangeSlack = 2;

    private const int MaximumAreas = 16;

    /// <summary>How long a client may name targets after it used the skill.</summary>
    private static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly LinkedList<Area> _areas = [];
    private (ushort Skill, byte Counter)? _announced;

    /// <summary>Gets the number of the last skill which was used.</summary>
    public ushort LastRegisteredSkillId { get; private set; }

    /// <summary>Remembers the number which the client gave to the use of a skill that follows now.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="animationCounter">The number of its use.</param>
    /// <returns><c>false</c>, if this use is known already.</returns>
    public bool TryRegisterAnimation(ushort skillId, byte animationCounter)
    {
        lock (this._lock)
        {
            this.LastRegisteredSkillId = skillId;
            this.Forget();
            if (animationCounter != 0 && this._areas.Any(x => x.Skill == skillId && x.Counter == animationCounter && clock.UtcNow - x.Time < TimeSpan.FromSeconds(1)))
            {
                return false;
            }

            this._announced = (skillId, animationCounter);
            return true;
        }
    }

    /// <summary>Remembers where a skill was used.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="origin">The place of the player.</param>
    /// <param name="center">The place at which the skill was aimed.</param>
    /// <param name="range">The range of the skill.</param>
    public void RegisterArea(ushort skillId, Point origin, Point center, int range)
    {
        lock (this._lock)
        {
            var counter = this._announced is { } announced && announced.Skill == skillId ? announced.Counter : (byte)0;
            this._announced = null;
            this.LastRegisteredSkillId = skillId;
            this._areas.AddFirst(new Area(skillId, counter, origin, center, range + RangeSlack, clock.UtcNow));
            if (this._areas.Count > MaximumAreas)
            {
                this._areas.RemoveLast();
            }
        }
    }

    /// <summary>Determines whether a target is where the skill was used.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="target">The place of the target.</param>
    /// <param name="animationCounter">The number which the client gave to the use.</param>
    /// <returns><c>true</c>, if the skill can hit it.</returns>
    public bool IsTargetInArea(ushort skillId, Point target, byte animationCounter)
    {
        lock (this._lock)
        {
            this.Forget();
            return this._areas.Any(x => x.Skill == skillId
                && x.Counter == animationCounter
                && (SkillUse.IsNear(x.Origin, target, x.Range) || SkillUse.IsNear(x.Center, target, x.Range)));
        }
    }

    private void Forget()
    {
        while (this._areas.Last is { } last && clock.UtcNow - last.Value.Time > MaximumAge)
        {
            this._areas.RemoveLast();
        }
    }

    private sealed record Area(ushort Skill, byte Counter, Point Origin, Point Center, int Range, DateTime Time);
}
