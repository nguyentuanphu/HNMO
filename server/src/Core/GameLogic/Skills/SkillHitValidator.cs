// <copyright file="SkillHitValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.PlugIns.AnimationCounters;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>
/// Remembers on which areas a player just used skills. For some skills the client names the targets, and it may only name those there.
/// </summary>
/// <remarks>
/// The client gives numbers from 1 to 50 to the uses of all these skills together, and also counts a packet with hits.
/// Missing until the plug-in against cheating is there: the three times and distances can't be changed.
/// Unconfirmed: a use which came without a number, such as one of a rage fighter, takes hits with any number.
/// </remarks>
/// <param name="clock">The clock.</param>
/// <param name="strategies">Gets how a skill counts, if it isn't as usual.</param>
public sealed class SkillHitValidator(IClock clock, Func<short, ISkillAnimationCounterStrategy?>? strategies = null)
{
    /// <summary>How many tiles a target can be farther away, because it moves meanwhile.</summary>
    public const int RangeSlack = 2;

    private const byte HighestCounter = 50;

    /// <summary>How long a client may name targets after it used the skill.</summary>
    private static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(10);

    /// <summary>How long the same hit can't come again.</summary>
    private static readonly TimeSpan ReplayTime = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<(ushort Skill, byte? Counter), Use> _uses = [];
    private readonly Dictionary<(ushort Skill, byte Counter, byte HitCounter), DateTime> _hits = [];
    private readonly Dictionary<ushort, byte> _lastCounters = [];
    private (ushort Skill, byte Counter)? _announced;
    private byte? _expected;

    /// <summary>Gets the number of the last skill which was used.</summary>
    public ushort LastRegisteredSkillId { get; private set; }

    /// <summary>Remembers the number which the client gave to the use of a skill that follows now.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="animationCounter">The number of its use.</param>
    /// <returns><c>false</c>, if it isn't the number which has to come now.</returns>
    public bool TryRegisterAnimation(ushort skillId, byte animationCounter)
    {
        var isCounted = strategies?.Invoke((short)skillId)?.IsAnimationCounted(animationCounter) ?? animationCounter != 0;
        lock (this._lock)
        {
            // The client doesn't begin again with a new connection, so the first number can be any.
            if (animationCounter > HighestCounter || (isCounted && this._expected is { } expected && animationCounter != expected))
            {
                return false;
            }

            if (isCounted)
            {
                this._expected = GetNext(animationCounter);
            }

            this.LastRegisteredSkillId = skillId;
            this._announced = (skillId, animationCounter);
            this._lastCounters[skillId] = animationCounter;
            this._uses.Remove((skillId, null));
            this._uses[(skillId, animationCounter)] = new(clock.UtcNow, null, 0);
            return true;
        }
    }

    /// <summary>Remembers where a skill was used.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="center">The place at which the skill was aimed.</param>
    /// <param name="range">The range of the skill.</param>
    public void RegisterArea(ushort skillId, Point center, int range)
    {
        lock (this._lock)
        {
            byte? counter = this._announced is { } announced && announced.Skill == skillId ? announced.Counter : null;
            this._announced = null;
            this.LastRegisteredSkillId = skillId;
            this._uses[(skillId, counter)] = new(clock.UtcNow, center, range + RangeSlack);
        }
    }

    /// <summary>Checks that a packet with hits doesn't come twice within a short time.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="animationCounter">The number of the use, as the packet says.</param>
    /// <param name="hitCounter">The number of the packet.</param>
    /// <returns><c>false</c> if it has just come.</returns>
    public bool IsHitCounterValid(ushort skillId, byte animationCounter, byte hitCounter)
    {
        lock (this._lock)
        {
            foreach (var old in this._hits.Where(x => clock.UtcNow - x.Value >= ReplayTime).Select(x => x.Key).ToList())
            {
                this._hits.Remove(old);
            }

            return this._hits.TryAdd((skillId, this.GetCounter(skillId, animationCounter), hitCounter), clock.UtcNow);
        }
    }

    /// <summary>Finds out whether a hit belongs to a use of the skill.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="animationCounter">The number of the use, as the packet says.</param>
    /// <returns>The result.</returns>
    public SkillHitState IsHitValid(ushort skillId, byte animationCounter)
    {
        lock (this._lock)
        {
            return this.Find(skillId, animationCounter) is not { } use ? SkillHitState.Unknown
                : clock.UtcNow - use.Time > MaximumAge ? SkillHitState.TooOld
                : SkillHitState.Valid;
        }
    }

    /// <summary>Counts a packet with hits, as the client does.</summary>
    public void IncreaseCounterAfterHit()
    {
        lock (this._lock)
        {
            this._expected = this._expected is { } expected ? GetNext(expected) : null;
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
            return this.Find(skillId, animationCounter) is { Center: { } center } use
                && clock.UtcNow - use.Time <= MaximumAge
                && SkillUse.IsNear(center, target, use.Range);
        }
    }

    private static byte GetNext(byte counter) => (byte)((counter % HighestCounter) + 1);

    private Use? Find(ushort skillId, byte animationCounter)
        => this._uses.GetValueOrDefault((skillId, this.GetCounter(skillId, animationCounter))) ?? this._uses.GetValueOrDefault((skillId, null));

    private byte GetCounter(ushort skillId, byte animationCounter)
        => strategies?.Invoke((short)skillId)?.GetAnimationCounterOfHit(animationCounter, this._lastCounters.GetValueOrDefault(skillId)) ?? animationCounter;

    private sealed record Use(DateTime Time, Point? Center, int Range);
}
