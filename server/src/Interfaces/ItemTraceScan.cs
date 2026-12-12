// <copyright file="ItemTraceScan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>The result of one missing-origin scan (K4).</summary>
/// <param name="StartedUtc">When the scan started.</param>
/// <param name="FinishedUtc">When the scan finished.</param>
/// <param name="BaselineUtc">When K4 tracking started on this database; items that existed then are not reported.</param>
/// <param name="MissingCount">How many items have a serial but no origin row.</param>
/// <param name="Missing">The first reported items (capped).</param>
/// <param name="ItemsWithoutSerial">How many items have no serial at all; these can't be checked.</param>
/// <param name="PagesRead">How many pages the scan read.</param>
/// <param name="Trigger">"Scheduled" or "Manual".</param>
/// <param name="Error">The error, when the scan failed.</param>
public sealed record ItemTraceScanResult(
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    DateTimeOffset? BaselineUtc,
    long MissingCount,
    IReadOnlyList<MissingOriginItemReport> Missing,
    long ItemsWithoutSerial,
    int PagesRead,
    string Trigger,
    string? Error = null);

/// <summary>Scans the item table for items without an origin row (K4).</summary>
public interface IItemTraceScanner
{
    /// <summary>
    /// Writes the K4 baseline once: every item that already exists gets a <see cref="ItemOriginKinds.PreK4"/> origin,
    /// so a later scan reports only items created after K4 without a recorded origin.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>When the baseline was written (now or earlier).</returns>
    Task<DateTimeOffset> EnsureBaselineAsync(CancellationToken cancellationToken);

    /// <summary>Scans the item table page by page.</summary>
    /// <param name="pageSize">Rows per page.</param>
    /// <param name="maxReported">How many missing items to keep in the result.</param>
    /// <param name="trigger">"Scheduled" or "Manual".</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    Task<ItemTraceScanResult> ScanAsync(int pageSize, int maxReported, string trigger, CancellationToken cancellationToken);
}

/// <summary>Holds the scanner of this process and its last result (K4).</summary>
public static class ItemTraceScan
{
    /// <summary>Rows per scan page.</summary>
    public const int PageSize = 2_000;

    /// <summary>The most missing items kept in a result.</summary>
    public const int MaxReported = 500;

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static IItemTraceScanner? _scanner;
    private static ItemTraceScanResult? _last;

    /// <summary>Gets a value indicating whether a scanner is configured (PostgreSQL).</summary>
    public static bool IsAvailable => _scanner is not null;

    /// <summary>Gets the last scan result of this process.</summary>
    public static ItemTraceScanResult? LastResult => _last;

    /// <summary>Gets a value indicating whether a scan is running.</summary>
    public static bool IsRunning => Gate.CurrentCount == 0;

    /// <summary>Configures the scanner.</summary>
    /// <param name="scanner">The scanner; <see langword="null"/> turns the scan off.</param>
    public static void Configure(IItemTraceScanner? scanner)
    {
        _scanner = scanner;
        _last = null;
    }

    /// <summary>Writes the baseline if it is missing.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The baseline time, or <see langword="null"/> without a scanner.</returns>
    public static async Task<DateTimeOffset?> EnsureBaselineAsync(CancellationToken cancellationToken = default)
        => _scanner is { } scanner ? await scanner.EnsureBaselineAsync(cancellationToken).ConfigureAwait(false) : null;

    /// <summary>Runs one scan unless one is already running.</summary>
    /// <param name="trigger">"Scheduled" or "Manual".</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new result, or <see langword="null"/> when no scanner is configured or a scan is already running.</returns>
    public static async Task<ItemTraceScanResult?> RunAsync(string trigger, CancellationToken cancellationToken = default)
    {
        if (_scanner is not { } scanner || !await Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var started = DateTimeOffset.UtcNow;
        try
        {
            _last = await scanner.ScanAsync(PageSize, MaxReported, trigger, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _last = new ItemTraceScanResult(started, DateTimeOffset.UtcNow, null, 0, [], 0, 0, trigger, ex.Message);
        }
        finally
        {
            Gate.Release();
        }

        return _last;
    }
}
