// <copyright file="RepeatedWarning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;

/// <summary>
/// Keeps a warning which comes back every few seconds from filling the log: the same one is written once per interval.
/// </summary>
/// <param name="time">The clock.</param>
/// <param name="interval">How long the same warning stays quiet.</param>
internal sealed class RepeatedWarning(TimeProvider time, TimeSpan interval)
{
    /// <summary>Visitors choose the port they ask for, so the memory must have an end.</summary>
    internal const int MaximumRemembered = 256;

    private readonly ConcurrentDictionary<(int Port, string? Reason), DateTimeOffset> _written = new();

    /// <summary>Whether this warning should be written now.</summary>
    /// <param name="port">The port it is about.</param>
    /// <param name="reason">The reason.</param>
    /// <returns><c>true</c> the first time, and again after the interval.</returns>
    public bool ShouldLog(int port, string? reason)
    {
        var now = time.GetUtcNow();
        var key = (port, reason);
        if (this._written.TryGetValue(key, out var last))
        {
            return now - last >= interval && this._written.TryUpdate(key, now, last);
        }

        if (this._written.Count >= MaximumRemembered)
        {
            this._written.Clear();
        }

        return this._written.TryAdd(key, now);
    }
}
