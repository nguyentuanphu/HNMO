// <copyright file="RealmCrashRecoveryPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>Decision returned when a realm process exits unexpectedly (<c>HVR-110-CRASH-RECOVERY</c>).</summary>
public sealed record CrashRecoveryDecision(
    bool ShouldRestart,
    bool IsCircuitOpen,
    TimeSpan RestartDelay,
    int RecentCrashCount,
    string AlertEn,
    string AlertVi);

/// <summary>
/// Deterministic realm process watchdog and crash-loop circuit breaker with exponential backoff (<c>5s -&gt; 15s -&gt; 60s</c>),
/// tripping after <c>5</c> crashes within <c>10</c> minutes and supporting manual reset.
/// </summary>
public sealed class RealmCrashRecoveryPolicy
{
    /// <summary>Maximum crashes allowed inside <see cref="CrashWindow"/> before opening the circuit breaker.</summary>
    public const int MaxCrashesInWindow = 5;

    /// <summary>Sliding window used to detect crash loops (10 minutes).</summary>
    public static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan[] BackoffSchedule =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
    ];

    private readonly Queue<DateTimeOffset> _crashTimestamps = new();
    private readonly string _seasonKey;
    private bool _isCircuitOpen;

    /// <summary>Initializes a new instance of the <see cref="RealmCrashRecoveryPolicy"/> class.</summary>
    /// <param name="seasonKey">Canonical season key for EN/VI alert messages.</param>
    public RealmCrashRecoveryPolicy(string seasonKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seasonKey);
        this._seasonKey = seasonKey;
    }

    /// <summary>Gets a value indicating whether the crash-loop circuit breaker is currently open.</summary>
    public bool IsCircuitOpen => this._isCircuitOpen;

    /// <summary>Records an unexpected realm exit at <paramref name="nowUtc"/> and returns the deterministic recovery decision.</summary>
    public CrashRecoveryDecision RecordCrash(DateTimeOffset nowUtc)
    {
        this.PruneExpired(nowUtc);
        this._crashTimestamps.Enqueue(nowUtc);

        var count = this._crashTimestamps.Count;
        if (this._isCircuitOpen || count >= MaxCrashesInWindow)
        {
            this._isCircuitOpen = true;
            return new CrashRecoveryDecision(
                ShouldRestart: false,
                IsCircuitOpen: true,
                RestartDelay: TimeSpan.Zero,
                RecentCrashCount: count,
                AlertEn: string.Create(CultureInfo.InvariantCulture, $"Realm {this._seasonKey} entered a crash loop ({count} crashes in 10 min). Auto-restart paused; fix the issue and reset manually."),
                AlertVi: string.Create(CultureInfo.InvariantCulture, $"Season {this._seasonKey} bị lỗi lặp liên tục ({count} lần trong 10 phút). Đã tạm dừng tự khởi động lại; hãy kiểm tra lỗi rồi đặt lại thủ công."));
        }

        var backoffIndex = Math.Min(count - 1, BackoffSchedule.Length - 1);
        var delay = BackoffSchedule[backoffIndex];
        return new CrashRecoveryDecision(
            ShouldRestart: true,
            IsCircuitOpen: false,
            RestartDelay: delay,
            RecentCrashCount: count,
            AlertEn: string.Create(CultureInfo.InvariantCulture, $"Realm {this._seasonKey} crashed (attempt {count}/{MaxCrashesInWindow}); restarting in {(int)delay.TotalSeconds}s."),
            AlertVi: string.Create(CultureInfo.InvariantCulture, $"Season {this._seasonKey} vừa dừng đột ngột (lần {count}/{MaxCrashesInWindow}); sẽ khởi động lại sau {(int)delay.TotalSeconds} giây."));
    }

    /// <summary>Resets the circuit breaker and clears recorded crash history so the host can restart the realm manually.</summary>
    public void Reset()
    {
        this._crashTimestamps.Clear();
        this._isCircuitOpen = false;
    }

    private void PruneExpired(DateTimeOffset nowUtc)
    {
        var cutoff = nowUtc - CrashWindow;
        while (this._crashTimestamps.Count > 0 && this._crashTimestamps.Peek() < cutoff)
        {
            this._crashTimestamps.Dequeue();
        }
    }
}
