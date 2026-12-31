// <copyright file="HostLogRetentionAndScrubbingPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>Metadata for a log file evaluated by <see cref="HostLogRetentionAndScrubbingPolicy"/>.</summary>
public sealed record HostLogFileDescriptor(
    string FileName,
    DateTimeOffset LastWriteUtc,
    long SizeBytes,
    bool IsActiveLog);

/// <summary>Retention and rotation decision for host log files (<c>HVR-110-LOG-ROTATION</c>).</summary>
public sealed record LogRetentionDecision(
    bool ShouldRotateActiveFile,
    IReadOnlyList<string> KeepFileNames,
    IReadOnlyList<string> PruneFileNames,
    long RetainedBytes);

/// <summary>
/// Deterministic host log rotation, disk-cap pruning, and secret-scrubbing policy.
/// Always preserves the active log file and scrubs DB passwords, connection strings, JWT/Bearer tokens,
/// Google/Stripe secrets, and PEM private keys before writing log lines.
/// </summary>
public static partial class HostLogRetentionAndScrubbingPolicy
{
    /// <summary>Default max size per log file (25 MiB).</summary>
    public const long DefaultMaxFileBytes = 25L * 1024 * 1024;

    /// <summary>Default max total size of the log directory (250 MiB).</summary>
    public const long DefaultMaxDirectoryBytes = 250L * 1024 * 1024;

    /// <summary>Default daily retention window in days.</summary>
    public const int DefaultMaxAgeDays = 14;

    /// <summary>
    /// Scrubs DB passwords, connection strings, JWT/Bearer tokens, Google/Stripe secrets, and PEM keys from a log line.
    /// </summary>
    public static string ScrubLogLine(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        var text = line;
        text = PemPrivateKeyRegex().Replace(text, "[REDACTED_PEM_KEY]");
        text = JwtRegex().Replace(text, "[REDACTED_JWT]");
        text = GoogleSecretRegex().Replace(text, "[REDACTED_GOOGLE_SECRET]");
        text = StripeSecretRegex().Replace(text, "[REDACTED_STRIPE_SECRET]");
        text = BearerTokenRegex().Replace(text, "$1[REDACTED_TOKEN]");
        text = ConnectionStringSecretRegex().Replace(text, "$1=[REDACTED]");
        return text;
    }

    /// <summary>
    /// Evaluates rotation for the active log file and daily/disk-cap pruning for rotated logs (always preserving the active log).
    /// </summary>
    public static LogRetentionDecision Evaluate(
        IReadOnlyList<HostLogFileDescriptor> files,
        DateTimeOffset nowUtc,
        long maxFileBytes = DefaultMaxFileBytes,
        long maxDirectoryBytes = DefaultMaxDirectoryBytes,
        int maxAgeDays = DefaultMaxAgeDays)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDirectoryBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAgeDays);

        var activeFile = files.FirstOrDefault(f => f.IsActiveLog);
        var shouldRotate = activeFile is not null && activeFile.SizeBytes >= maxFileBytes;

        var keep = new HashSet<string>(StringComparer.Ordinal);
        long retainedBytes = 0;

        if (activeFile is not null)
        {
            keep.Add(activeFile.FileName);
            retainedBytes += activeFile.SizeBytes;
        }

        var cutoff = nowUtc.AddDays(-maxAgeDays);
        var candidates = files
            .Where(f => !f.IsActiveLog && f.LastWriteUtc >= cutoff)
            .OrderByDescending(f => f.LastWriteUtc)
            .ThenBy(f => f.FileName, StringComparer.Ordinal)
            .ToArray();

        foreach (var file in candidates)
        {
            if (retainedBytes + file.SizeBytes > maxDirectoryBytes)
            {
                continue;
            }

            keep.Add(file.FileName);
            retainedBytes += file.SizeBytes;
        }

        var keepList = files.Where(f => keep.Contains(f.FileName)).Select(f => f.FileName).ToArray();
        var pruneList = files.Where(f => !keep.Contains(f.FileName)).Select(f => f.FileName).ToArray();

        return new LogRetentionDecision(shouldRotate, keepList, pruneList, retainedBytes);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.CultureInvariant)]
    private static partial Regex PemPrivateKeyRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(?:AIza[0-9A-Za-z_\-]{20,}|GOCSPX-[0-9A-Za-z_\-]{12,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex GoogleSecretRegex();

    [GeneratedRegex(@"\b(?:sk|rk|whsec)_(?:live|test)_[A-Za-z0-9]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex StripeSecretRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9._\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)(Password|Pwd|Secret|ClientSecret|ApiKey|Token|WebhookSecret)\s*=\s*[^;\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringSecretRegex();
}
