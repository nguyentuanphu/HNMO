// <copyright file="HostDiagnosticsBundleBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// Deterministic, read-only host diagnostics bundle exporter with strict secret and PII redaction (<c>HVR-110-REMOTE-DIAG</c>).
/// </summary>
public static partial class HostDiagnosticsBundleBuilder
{
    private static readonly JsonSerializerOptions DeterministicJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Builds a deterministic, strictly redacted diagnostics snapshot for <paramref name="settings"/>.
    /// </summary>
    public static HostDiagnosticsBundle Build(
        HostSettings settings,
        int? pgMaxConnections = null,
        IReadOnlyList<int>? portConflicts = null,
        IReadOnlyDictionary<string, int>? recentErrorCounts = null,
        string? osDescriptionOverride = null,
        string? frameworkDescriptionOverride = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var enabledSeasons = HnmoSeasonInstance.EnabledPlayableSeasons(settings)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var activePorts = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            ["adminPort"] = settings.AdminPort,
            ["connectServerPort"] = settings.ConnectServerPort,
            ["databasePort"] = settings.DatabasePort,
            ["webPort"] = settings.WebPort,
        };

        var poolBudget = Pg16PoolBudgetTelemetryDto.FromHostSettings(settings, pgMaxConnections);

        var normalizedConflicts = (portConflicts ?? [])
            .Distinct()
            .OrderBy(p => p)
            .ToArray();

        var sanitizedErrors = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (recentErrorCounts is not null)
        {
            foreach (var kv in recentErrorCounts.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var safeKey = RedactSensitiveText(kv.Key);
                sanitizedErrors[safeKey] = Math.Max(0, kv.Value);
            }
        }

        return new HostDiagnosticsBundle(
            SchemaVersion: "hnmo-diag-v1",
            ActiveSeasons: enabledSeasons,
            ActivePorts: activePorts,
            PoolBudget: new Pg16PoolBudgetTelemetryDto(
                ConfiguredRealms: poolBudget.ConfiguredRealms,
                PerRealmMaxPool: poolBudget.PerRealmMaxPool,
                ReservedHeadroom: poolBudget.ReservedHeadroom,
                PgMaxConnections: poolBudget.PgMaxConnections,
                IsOverBudget: poolBudget.IsOverBudget,
                WarningEn: poolBudget.WarningEn is null ? null : RedactSensitiveText(poolBudget.WarningEn),
                WarningVi: poolBudget.WarningVi is null ? null : RedactSensitiveText(poolBudget.WarningVi)),
            PortConflicts: normalizedConflicts,
            OsDescription: RedactSensitiveText(osDescriptionOverride ?? RuntimeInformation.OSDescription),
            RuntimeDescription: RedactSensitiveText(frameworkDescriptionOverride ?? RuntimeInformation.FrameworkDescription),
            RecentErrorCounts: sanitizedErrors);
    }

    /// <summary>Serializes the diagnostics bundle to deterministic, strictly redacted JSON.</summary>
    public static string BuildJson(
        HostSettings settings,
        int? pgMaxConnections = null,
        IReadOnlyList<int>? portConflicts = null,
        IReadOnlyDictionary<string, int>? recentErrorCounts = null,
        string? osDescriptionOverride = null,
        string? frameworkDescriptionOverride = null)
    {
        var bundle = Build(
            settings,
            pgMaxConnections,
            portConflicts,
            recentErrorCounts,
            osDescriptionOverride,
            frameworkDescriptionOverride);
        return JsonSerializer.Serialize(bundle, DeterministicJsonOptions);
    }

    /// <summary>Redacts DB passwords, connection strings, OAuth/Stripe secrets, PEM keys, emails, and raw IPv4 addresses.</summary>
    public static string RedactSensitiveText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var text = input;
        text = PemBlockRegex().Replace(text, "[REDACTED_PRIVATE_KEY]");
        text = ConnectionStringSecretRegex().Replace(text, "$1=[REDACTED]");
        text = StripeSecretRegex().Replace(text, "[REDACTED_STRIPE_SECRET]");
        text = OAuthOrBearerRegex().Replace(text, "$1[REDACTED_TOKEN]");
        text = EmailRegex().Replace(text, "[REDACTED_EMAIL]");
        text = IpAddressRegex().Replace(text, "[REDACTED_IP]");
        return text;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.CultureInvariant)]
    private static partial Regex PemBlockRegex();

    [GeneratedRegex(@"(?i)(Password|Pwd|Secret|ClientSecret|ApiKey|Token|WebhookSecret)\s*=\s*[^;\r\n""']+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringSecretRegex();

    [GeneratedRegex(@"\b(?:sk|rk|whsec)_(?:live|test)_[A-Za-z0-9]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex StripeSecretRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+|oauth_token=|client_secret=)[A-Za-z0-9._\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex OAuthOrBearerRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d\d?)\.){3}(?:25[0-5]|2[0-4]\d|1?\d\d?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex IpAddressRegex();
}

/// <summary>Deterministic, redacted host diagnostics snapshot.</summary>
public sealed record HostDiagnosticsBundle(
    string SchemaVersion,
    IReadOnlyList<string> ActiveSeasons,
    IReadOnlyDictionary<string, int> ActivePorts,
    Pg16PoolBudgetTelemetryDto PoolBudget,
    IReadOnlyList<int> PortConflicts,
    string OsDescription,
    string RuntimeDescription,
    IReadOnlyDictionary<string, int> RecentErrorCounts);
