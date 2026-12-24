// <copyright file="WalkSpeedWindow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

/// <summary>What the last steps of a player cost.</summary>
public sealed class WalkSpeedWindow
{
    private static readonly TimeSpan SameTime = TimeSpan.FromMilliseconds(50);

    private readonly LinkedList<(DateTime Time, double Cost)> _samples = [];

    /// <summary>Adds a step, and forgets those which are too old.</summary>
    /// <param name="now">The present time.</param>
    /// <param name="cost">What the step costs.</param>
    /// <param name="window">The measured time in milliseconds.</param>
    /// <returns>What all steps cost together.</returns>
    public double Add(DateTime now, double cost, double window)
    {
        while (this._samples.First is { } first && (now - first.Value.Time).TotalMilliseconds > window)
        {
            this._samples.RemoveFirst();
        }

        if (this._samples.Last is { } last && now - last.Value.Time <= SameTime)
        {
            last.Value = (last.Value.Time, last.Value.Cost + cost);
        }
        else
        {
            this._samples.AddLast((now, cost));
        }

        return this._samples.Sum(x => x.Cost);
    }

    /// <summary>Forgets all steps.</summary>
    public void Clear() => this._samples.Clear();
}
