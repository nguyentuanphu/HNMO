// <copyright file="HostTelemetryPayloadFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Result of filtering a host telemetry payload (<c>HVR-110-TELEMETRY-OPTIN</c>).</summary>
public sealed record TelemetryFilterResult(
    bool ShouldSend,
    string? PayloadJson,
    int PayloadByteCount,
    bool WasTruncated);

/// <summary>
/// Deterministic host telemetry opt-in gate &amp; strict PII-redaction filter:
/// drops payloads when opt-in is disabled, strips player/account/character names, IPs, emails, and secrets,
/// clamps numeric counters to finite non-negative integers, and enforces a strict <c>&lt;= 8192</c> byte cap.
/// </summary>
public static partial class HostTelemetryPayloadFilter
{
    /// <summary>Strict maximum serialized payload size in UTF-8 bytes (8 KiB).</summary>
    public const int MaxPayloadBytes = 8 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Filters counters and metadata lines when <paramref name="isOptedIn"/> is <c>true</c>;
    /// returns <c>ShouldSend = false</c> immediately when <paramref name="isOptedIn"/> is <c>false</c>.
    /// </summary>
    public static TelemetryFilterResult Filter(
        bool isOptedIn,
        string hostVersion,
        IReadOnlyDictionary<string, double>? counters,
        IReadOnlyDictionary<string, string>? attributes)
    {
        if (!isOptedIn)
        {
            return new TelemetryFilterResult(false, null, 0, false);
        }

        var safeCounters = new SortedDictionary<string, long>(StringComparer.Ordinal);
        if (counters is not null)
        {
            foreach (var (key, value) in counters.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (IsPiiKey(key))
                {
                    continue;
                }

                var clamped = double.IsFinite(value) && value > 0.0
                    ? (long)Math.Min(value, long.MaxValue)
                    : 0L;
                safeCounters[ScrubText(key)] = clamped;
            }
        }

        var safeAttributes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (attributes is not null)
        {
            foreach (var (key, value) in attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (IsPiiKey(key))
                {
                    continue;
                }

                safeAttributes[ScrubText(key)] = ScrubText(value);
            }
        }

        var wasTruncated = false;
        var cleanVersion = ScrubText(hostVersion);

        string Serialize() => JsonSerializer.Serialize(
            new FilteredTelemetryEnvelope(cleanVersion, safeCounters, safeAttributes),
            JsonOptions);

        var json = Serialize();
        while (Encoding.UTF8.GetByteCount(json) > MaxPayloadBytes && safeAttributes.Count > 0)
        {
            wasTruncated = true;
            var lastKey = safeAttributes.Keys.Last();
            safeAttributes.Remove(lastKey);
            json = Serialize();
        }

        while (Encoding.UTF8.GetByteCount(json) > MaxPayloadBytes && safeCounters.Count > 0)
        {
            wasTruncated = true;
            var lastKey = safeCounters.Keys.Last();
            safeCounters.Remove(lastKey);
            json = Serialize();
        }

        var byteCount = Encoding.UTF8.GetByteCount(json);
        return new TelemetryFilterResult(true, json, byteCount, wasTruncated);
    }

    private static bool IsPiiKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        var lower = key.Trim().ToLowerInvariant();
        return lower.Contains("player", StringComparison.Ordinal)
               || lower.Contains("account", StringComparison.Ordinal)
               || lower.Contains("character", StringComparison.Ordinal)
               || lower.Contains("login", StringComparison.Ordinal)
               || lower.Contains("email", StringComparison.Ordinal)
               || lower.Contains("password", StringComparison.Ordinal)
               || lower.Contains("secret", StringComparison.Ordinal)
               || lower.Contains("token", StringComparison.Ordinal)
               || lower.Contains("ip", StringComparison.Ordinal);
    }

    private static string ScrubText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        return HostDiagnosticsBundleBuilder.RedactSensitiveText(input);
    }

    private sealed record FilteredTelemetryEnvelope(
        string HostVersion,
        IReadOnlyDictionary<string, long> Counters,
        IReadOnlyDictionary<string, string> Attributes);
}
