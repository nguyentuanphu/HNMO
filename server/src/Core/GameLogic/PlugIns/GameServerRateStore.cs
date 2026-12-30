// <copyright file="GameServerRateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Threading;

/// <summary>Thread-safe runtime store for configurable server experience, Zen, item drop, and bonus item drop rates. Scoped per <see cref="GameContext"/> sub-server via <see cref="GameContext.RateStore"/>.</summary>
public sealed class GameServerRateStore
{
    private readonly Lock _sync = new();
    private GameServerRates _current = GameServerRates.Default;

    /// <summary>Gets a standalone default runtime rate store (defaults to neutral 1.0 / 0.0). Prefer <see cref="GameContext.RateStore"/> for sub-server scoping.</summary>
    public static GameServerRateStore Instance { get; } = new();

    /// <summary>Gets the current immutable snapshot of rates.</summary>
    public GameServerRates Current
    {
        get
        {
            lock (this._sync)
            {
                return this._current;
            }
        }
    }

    /// <summary>Replaces the current rates, clamping negative values to <c>0.0</c>.</summary>
    /// <param name="rates">The new rates.</param>
    /// <returns>The normalized stored snapshot.</returns>
    public GameServerRates Set(GameServerRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var normalized = Normalize(rates);
        lock (this._sync)
        {
            this._current = normalized;
            return normalized;
        }
    }

    /// <summary>Atomically updates the current rates using <paramref name="updater"/>, clamping negative values to <c>0.0</c>.</summary>
    /// <param name="updater">Transform applied to the current snapshot.</param>
    /// <returns>The normalized stored snapshot.</returns>
    public GameServerRates Update(Func<GameServerRates, GameServerRates> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);
        lock (this._sync)
        {
            var next = updater(this._current) ?? GameServerRates.Default;
            this._current = Normalize(next);
            return this._current;
        }
    }

    /// <summary>Resets all rates back to <see cref="GameServerRates.Default"/>.</summary>
    public void Reset()
    {
        lock (this._sync)
        {
            this._current = GameServerRates.Default;
        }
    }

    private static GameServerRates Normalize(GameServerRates rates) => new(
        Math.Max(0.0, rates.ExperienceRate),
        Math.Max(0.0, rates.MasterExperienceRate),
        Math.Max(0.0, rates.ItemDropRate),
        Math.Max(0.0, rates.ZenDropRate),
        Math.Max(0.0, rates.BonusItemDropRate));
}
