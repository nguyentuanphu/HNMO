// <copyright file="RegenerationTimer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Measures the time between the regenerations of a player. Create it when the character enters the world.
/// It has no lock: use each instance from one task only.
/// </summary>
/// <remarks>The time must come from a clock which can't be set back.</remarks>
public sealed class RegenerationTimer
{
    private readonly IClock _clock;
    private DateTime _last;

    /// <summary>Initializes a new instance of the <see cref="RegenerationTimer"/> class.</summary>
    /// <param name="clock">The clock.</param>
    public RegenerationTimer(IClock clock)
    {
        this._clock = clock;
        this._last = clock.UtcNow;
    }

    /// <summary>
    /// Runs one regeneration. The time which the regeneration itself takes does not count for the next one, and after
    /// an error the elapsed time is used up as well.
    /// </summary>
    /// <param name="regenerate">Regenerates all values for the given elapsed time.</param>
    /// <returns>A task which completes after the regeneration.</returns>
    public async ValueTask RunAsync(Func<TimeSpan, ValueTask> regenerate)
    {
        try
        {
            await regenerate(this._clock.UtcNow - this._last).ConfigureAwait(false);
        }
        finally
        {
            this._last = this._clock.UtcNow;
        }
    }
}
