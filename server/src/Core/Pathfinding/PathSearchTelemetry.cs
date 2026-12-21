// <copyright file="PathSearchTelemetry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Diagnostics;
using System.Diagnostics.Metrics;

/// <summary>
/// Publishes global pathfinding counter and latency histogram instruments under <see cref="PathFinder.MeterName"/>.
/// </summary>
internal static class PathSearchTelemetry
{
    private static readonly Meter PathMeter = new(PathFinder.MeterName);
    private static readonly Counter<long> ActiveRunsCounter = PathMeter.CreateCounter<long>("CurrentSearches");
    private static readonly Counter<long> SucceededRunsCounter = PathMeter.CreateCounter<long>("CompletedSearches");
    private static readonly Counter<long> RejectedRunsCounter = PathMeter.CreateCounter<long>("FailedSearches");
    private static readonly Histogram<double> SucceededLatencyHistogram = PathMeter.CreateHistogram<double>("DurationCompletedMs");
    private static readonly Histogram<double> RejectedLatencyHistogram = PathMeter.CreateHistogram<double>("DurationFailedMs");

    /// <summary>
    /// Marks entry into an active search and captures the starting stopwatch timestamp.
    /// </summary>
    /// <returns>The high-resolution starting timestamp.</returns>
    internal static long EnterSearchScope()
    {
        ActiveRunsCounter.Add(1L);
        return Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// Marks completion of an active search scope.
    /// </summary>
    internal static void ExitSearchScope()
        => ActiveRunsCounter.Add(-1L);

    /// <summary>
    /// Records a completed search together with its elapsed duration in milliseconds.
    /// </summary>
    /// <param name="enteredAtTimestamp">The timestamp returned by <see cref="EnterSearchScope"/>.</param>
    /// <param name="resolvedSteps">The reconstructed path steps to return to the caller.</param>
    /// <returns>The supplied <paramref name="resolvedSteps"/> list.</returns>
    internal static List<PathResultNode> RecordSuccess(long enteredAtTimestamp, List<PathResultNode> resolvedSteps)
    {
        SucceededRunsCounter.Add(1L);
        SucceededLatencyHistogram.Record(Stopwatch.GetElapsedTime(enteredAtTimestamp).TotalMilliseconds);
        return resolvedSteps;
    }

    /// <summary>
    /// Records a failed search together with its elapsed duration in milliseconds.
    /// </summary>
    /// <param name="enteredAtTimestamp">The timestamp returned by <see cref="EnterSearchScope"/>.</param>
    /// <returns>Always <c>null</c> for convenient caller return expressions.</returns>
    internal static IList<PathResultNode>? RecordRejection(long enteredAtTimestamp)
    {
        RejectedRunsCounter.Add(1L);
        RejectedLatencyHistogram.Record(Stopwatch.GetElapsedTime(enteredAtTimestamp).TotalMilliseconds);
        return null;
    }
}
