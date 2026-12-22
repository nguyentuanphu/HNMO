// <copyright file="WholeSecondCounter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Turns elapsed times into whole seconds and keeps the rest for the next time. It has no lock: use each instance from
/// one task only.
/// </summary>
public sealed class WholeSecondCounter
{
    private TimeSpan _rest;

    /// <summary>Adds an elapsed time.</summary>
    /// <param name="elapsed">The elapsed time.</param>
    /// <returns>The whole seconds which are complete now.</returns>
    public int Add(TimeSpan elapsed)
    {
        this._rest += elapsed;
        var seconds = (int)(this._rest.Ticks / TimeSpan.TicksPerSecond);
        this._rest -= TimeSpan.FromSeconds(seconds);
        return seconds;
    }
}
