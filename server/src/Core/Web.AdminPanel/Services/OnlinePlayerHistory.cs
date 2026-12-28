// <copyright file="OnlinePlayerHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;

/// <summary>Retains bounded 24-hour online player count samples (§2.6).</summary>
public sealed class OnlinePlayerHistory
{
    private const int MaxSamples = 1440;
    private readonly List<OnlinePlayerSample> _samples = [];
    private readonly Lock _sync = new();

    /// <summary>Records a new sample, evicting entries older than 24 hours or beyond <see cref="MaxSamples"/>.</summary>
    /// <param name="timestampUtc">The sample UTC timestamp.</param>
    /// <param name="count">The player count.</param>
    public void Add(DateTime timestampUtc, int count)
    {
        var cutoff = timestampUtc.AddHours(-24);
        lock (this._sync)
        {
            this._samples.Add(new OnlinePlayerSample(timestampUtc, count));
            this._samples.RemoveAll(s => s.Timestamp < cutoff);
            if (this._samples.Count > MaxSamples)
            {
                this._samples.RemoveRange(0, this._samples.Count - MaxSamples);
            }
        }
    }

    /// <summary>Gets a snapshot of retained samples.</summary>
    /// <returns>The samples in chronological order.</returns>
    public IReadOnlyList<OnlinePlayerSample> GetSnapshot()
    {
        lock (this._sync)
        {
            return [.. this._samples];
        }
    }
}
