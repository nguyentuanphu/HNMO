// <copyright file="SelfDefenseRegister.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// Knows which players may defend themselves against which aggressors. It is safe for use by several threads.
/// </summary>
/// <remarks>
/// The caller sends the notices after the lock is released. So the end notice of an old entry can arrive after the start
/// notice of a new one for the same players.
/// </remarks>
/// <typeparam name="TPlayer">The type of the players.</typeparam>
public sealed class SelfDefenseRegister<TPlayer>
    where TPlayer : class
{
    private readonly IClock _clock;
    private readonly TimeSpan _timeout;
    private readonly System.Threading.Lock _lock = new();
    private readonly Dictionary<(TPlayer Aggressor, TPlayer Victim), DateTime> _ends = [];

    /// <summary>Initializes a new instance of the <see cref="SelfDefenseRegister{TPlayer}"/> class.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="timeout">How long a self-defense lasts after the last hit; <see cref="DefaultTimeout"/> when omitted.</param>
    public SelfDefenseRegister(IClock clock, TimeSpan? timeout = null)
    {
        this._clock = clock;
        this._timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>Gets the usual time of a self-defense after the last hit.</summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Handles a hit. It starts the self-defense of the victim or extends it, unless the hit is itself a defense.
    /// </summary>
    /// <param name="attacker">What attacked.</param>
    /// <param name="target">What was hit.</param>
    /// <param name="situation">The circumstances of the two players behind the attacker and the target.</param>
    /// <param name="healthDamage">The lost health.</param>
    /// <param name="shieldDamage">The lost shield.</param>
    /// <param name="isReflected">Whether the damage was reflected.</param>
    /// <param name="timeout">How long a new self-defense lasts, if it isn't the usual time.</param>
    /// <returns>The message to send, if the entry is new.</returns>
    public SelfDefenseNotice<TPlayer>? OnHit(Combatant<TPlayer> attacker, Combatant<TPlayer> target, PvpSituation situation, uint healthDamage, uint shieldDamage, bool isReflected, TimeSpan? timeout = null)
    {
        if (isReflected
            || (healthDamage == 0 && shieldDamage == 0)
            || attacker.Aggressor is not { } aggressor
            || target.Victim is not { } victim
            || aggressor.Equals(victim)
            || !situation.AllowsSelfDefense)
        {
            return null;
        }

        lock (this._lock)
        {
            if (this.IsActive(victim, aggressor))
            {
                return null;
            }

            var isNew = !this._ends.ContainsKey((aggressor, victim));
            this._ends[(aggressor, victim)] = this._clock.UtcNow + (timeout ?? this._timeout);
            return isNew ? new SelfDefenseNotice<TPlayer>(true, aggressor, victim) : null;
        }
    }

    /// <summary>Determines whether a player may defend against another one. At the exact end it is over.</summary>
    /// <param name="aggressor">The player who attacked.</param>
    /// <param name="victim">The player who may defend.</param>
    /// <param name="margin">The time for which it has to go on at least.</param>
    /// <returns><c>true</c> while the self-defense lasts.</returns>
    public bool IsActive(TPlayer aggressor, TPlayer victim, TimeSpan margin = default)
    {
        lock (this._lock)
        {
            return this._ends.TryGetValue((aggressor, victim), out var end) && end > this._clock.UtcNow + margin;
        }
    }

    /// <summary>Determines whether a kill was self-defense, so that it has no penalty.</summary>
    /// <param name="killer">The killer.</param>
    /// <param name="killed">The killed player.</param>
    /// <param name="killedState">The hero state of the killed player.</param>
    /// <returns><c>true</c> if the killed player was the aggressor and at most <see cref="HeroState.PlayerKillWarning"/>.</returns>
    public bool IsJustifiedKill(TPlayer killer, TPlayer killed, HeroState killedState)
        => killedState <= HeroState.PlayerKillWarning && this.IsActive(killed, killer);

    /// <summary>
    /// Determines whether two players may arrange a duel. Neither may be the aggressor of anyone; unlike in
    /// <see cref="IsActive"/>, the exact end still counts.
    /// </summary>
    /// <param name="first">The first player.</param>
    /// <param name="second">The second player.</param>
    /// <returns><c>true</c> if they may.</returns>
    public bool CanArrangeDuel(TPlayer first, TPlayer second)
    {
        lock (this._lock)
        {
            var now = this._clock.UtcNow;
            return !this._ends.Any(entry => entry.Value >= now && (entry.Key.Aggressor.Equals(first) || entry.Key.Aggressor.Equals(second)));
        }
    }

    /// <summary>Removes what is over. Call it once per second.</summary>
    /// <returns>The messages to send.</returns>
    public IReadOnlyList<SelfDefenseNotice<TPlayer>> RemoveExpired()
    {
        lock (this._lock)
        {
            var now = this._clock.UtcNow;
            var expired = this._ends.Where(entry => entry.Value < now).Select(entry => entry.Key).ToList();
            expired.ForEach(key => this._ends.Remove(key));
            return expired.ConvertAll(key => new SelfDefenseNotice<TPlayer>(false, key.Aggressor, key.Victim));
        }
    }
}
