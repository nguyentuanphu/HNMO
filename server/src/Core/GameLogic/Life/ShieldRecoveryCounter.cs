// <copyright file="ShieldRecoveryCounter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;

/// <summary>
/// Counts the seconds in which nothing disturbed the shield recovery of a player. Create it when the character enters
/// the world. The place of the player has no influence on the counting. It is safe for use by several threads.
/// </summary>
/// <remarks>It uses the timestamps of the clock, so setting the time of the computer has no influence.</remarks>
public sealed class ShieldRecoveryCounter
{
    /// <summary>The highest ramp factor, which is reached after 25 seconds.</summary>
    public const float MaximumRampFactor = 3;

    private readonly IClock _clock;
    private readonly bool _isRunning;
    private readonly System.Threading.Lock _lock = new();
    private long _last;
    private float _hiatus;

    /// <summary>Initializes a new instance of the <see cref="ShieldRecoveryCounter"/> class.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="maximumShield">The maximum shield on entering the world. The counter only starts if it is above 0.</param>
    public ShieldRecoveryCounter(IClock clock, float maximumShield)
    {
        this._clock = clock;
        this._isRunning = maximumShield > 0;
        this._last = clock.GetTimestamp();
    }

    /// <summary>Gets the counted seconds.</summary>
    public float Hiatus
    {
        get
        {
            lock (this._lock)
            {
                return this._hiatus;
            }
        }
    }

    /// <summary>Gets the factor by which the shield recovers faster the longer it was undisturbed.</summary>
    /// <param name="hiatus">The counted seconds.</param>
    /// <returns>The factor for the shield multiplier.</returns>
    public static float GetRampFactor(float hiatus) => Math.Min((4f / 3f) + (hiatus / 15f), MaximumRampFactor);

    /// <summary>Adds the time since the last update. Call it once per second.</summary>
    public void Update()
    {
        if (!this._isRunning)
        {
            return;
        }

        lock (this._lock)
        {
            var now = this._clock.GetTimestamp();
            this._hiatus += (float)Stopwatch.GetElapsedTime(this._last, now).TotalSeconds;
            this._last = now;
        }
    }

    /// <summary>
    /// Handles a hit on the player. Only lost shield counts, and only from another player or its summoned monster.
    /// This method sees just the kind of the attacker, so the caller must leave out hits of the player itself.
    /// </summary>
    /// <param name="shieldDamage">The shield which the hit removed.</param>
    /// <param name="attacker">What hit the player.</param>
    public void OnHit(uint shieldDamage, CombatantKind attacker)
    {
        if (shieldDamage > 0 && attacker is CombatantKind.Player or CombatantKind.SummonedMonster)
        {
            this.Reset();
        }
    }

    /// <summary>Handles a change of the position or the map. It counts unless the shield is recovering right now.</summary>
    /// <param name="shieldRecoveryActive">At least 1 where the shield recovers.</param>
    /// <param name="currentShield">The current shield.</param>
    /// <param name="maximumShield">The maximum shield.</param>
    public void OnMoved(float shieldRecoveryActive, float currentShield, float maximumShield)
    {
        if (shieldRecoveryActive < 1 || currentShield == maximumShield)
        {
            this.Reset();
        }
    }

    // Leaves _last alone on purpose: the interval in which the reset falls is still counted in full.
    private void Reset()
    {
        lock (this._lock)
        {
            this._hiatus = 0;
        }
    }
}
