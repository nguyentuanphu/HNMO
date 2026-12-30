// <copyright file="ConfigPresetTransferHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Deterministic, secret-free gameplay/rates/events preset exporter and fail-closed import validator.
/// Strips DB passwords, OAuth/Stripe keys, host tokens, and IPs on export, and enforces schema version,
/// allowlisted keys, and numeric bounds on import.
/// </summary>
public static class ConfigPresetTransferHelper
{
    /// <summary>Current supported preset schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly HashSet<string> AllowedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "gameplay",
        "rates",
        "events",
    };

    private static readonly string[] ForbiddenKeyMarkers =
    [
        "password",
        "secret",
        "token",
        "connectionstring",
        "apikey",
        "privatekey",
        "webhook",
        "stripe",
        "oauth",
        "clientid",
        "clientsecret",
        "ipaddress",
        "hostip",
        "bindip",
        "serverip",
        "endpoint",
    ];

    private static readonly Dictionary<string, (double Min, double Max)> DefaultNumericBounds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ExpMultiplier"] = (0.1, 1000.0),
        ["DropRatePercent"] = (0.0, 100.0),
        ["ZenMultiplier"] = (0.1, 1000.0),
        ["MaxResets"] = (0.0, 100_000.0),
        ["MasterLevelCap"] = (1.0, 1000.0),
        ["ChaosMixBonusPercent"] = (0.0, 100.0),
        ["EventDurationMinutes"] = (1.0, 240.0),
        ["MinPlayers"] = (1.0, 500.0),
    };

    /// <summary>Serialized preset envelope.</summary>
    /// <param name="SchemaVersion">Schema version (must be <see cref="CurrentSchemaVersion"/>).</param>
    /// <param name="Category">Preset category (<c>gameplay</c>, <c>rates</c>, or <c>events</c>).</param>
    /// <param name="PresetName">Human-readable preset name.</param>
    /// <param name="ExportedAtUtc">UTC timestamp of export.</param>
    /// <param name="Settings">Deterministic sorted map of sanitized settings.</param>
    public sealed record PresetEnvelope(
        int SchemaVersion,
        string Category,
        string PresetName,
        DateTime ExportedAtUtc,
        IReadOnlyDictionary<string, JsonElement> Settings);

    /// <summary>Result of validating and importing a preset JSON payload.</summary>
    /// <param name="IsValid"><c>true</c> if all schema, trust, and numeric bound checks passed.</param>
    /// <param name="Preset">The validated preset when valid; otherwise <c>null</c>.</param>
    /// <param name="ErrorsEn">English validation errors.</param>
    /// <param name="ErrorsVi">Vietnamese validation errors.</param>
    public sealed record PresetImportResult(
        bool IsValid,
        PresetEnvelope? Preset,
        IReadOnlyList<string> ErrorsEn,
        IReadOnlyList<string> ErrorsVi);

    /// <summary>
    /// Exports a gameplay/rates/events configuration JSON object into a deterministic, secret-free preset JSON string.
    /// </summary>
    /// <param name="category">Preset category (<c>gameplay</c>, <c>rates</c>, or <c>events</c>).</param>
    /// <param name="presetName">Human-readable preset name.</param>
    /// <param name="rawConfigJson">Raw configuration JSON.</param>
    /// <param name="exportedAtUtc">Optional timestamp for deterministic tests.</param>
    /// <returns>Serialized <see cref="PresetEnvelope"/> JSON.</returns>
    public static string ExportPresetJson(string category, string presetName, string? rawConfigJson, DateTime? exportedAtUtc = null)
    {
        if (!AllowedCategories.Contains(category))
        {
            throw new ArgumentException($"Unsupported preset category '{category}'.", nameof(category));
        }

        if (string.IsNullOrWhiteSpace(presetName))
        {
            throw new ArgumentException("Preset name is required.", nameof(presetName));
        }

        var sanitized = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(rawConfigJson))
        {
            var node = JsonNode.Parse(rawConfigJson) as JsonObject
                ?? throw new ArgumentException("Configuration JSON must be a JSON object.", nameof(rawConfigJson));
            foreach (var (key, value) in node)
            {
                if (IsForbiddenOrUntrustedKey(key) || value is null)
                {
                    continue;
                }

                var cleaned = StripForbiddenNested(value);
                using var doc = JsonDocument.Parse(cleaned.ToJsonString());
                sanitized[key] = doc.RootElement.Clone();
            }
        }

        var envelope = new PresetEnvelope(
            CurrentSchemaVersion,
            category.ToLowerInvariant(),
            presetName.Trim(),
            exportedAtUtc ?? DateTime.UtcNow,
            sanitized);
        return JsonSerializer.Serialize(envelope);
    }

    /// <summary>
    /// Validates and imports a preset JSON payload, failing closed on malformed JSON, unsupported schema,
    /// untrusted/secret keys, or out-of-range numeric values.
    /// </summary>
    /// <param name="presetJson">The preset JSON string.</param>
    /// <param name="additionalNumericBounds">Optional extra numeric bounds keyed by setting name.</param>
    /// <returns>The validation result.</returns>
    public static PresetImportResult TryImportPreset(
        string? presetJson,
        IReadOnlyDictionary<string, (double Min, double Max)>? additionalNumericBounds = null)
    {
        if (string.IsNullOrWhiteSpace(presetJson))
        {
            return Fail("Preset JSON is empty.", "Dữ liệu preset bị trống.");
        }

        PresetEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<PresetEnvelope>(presetJson);
        }
        catch (JsonException)
        {
            return Fail("Preset JSON is malformed or truncated.", "Dữ liệu JSON của preset bị lỗi hoặc cắt cụt.");
        }

        if (envelope is null || envelope.Settings is null)
        {
            return Fail("Preset payload is incomplete.", "Dữ liệu preset không đầy đủ.");
        }

        if (envelope.SchemaVersion != CurrentSchemaVersion)
        {
            return Fail(
                $"Unsupported preset schema version {envelope.SchemaVersion}.",
                $"Phiên bản lược đồ preset {envelope.SchemaVersion} không được hỗ trợ.");
        }

        if (string.IsNullOrWhiteSpace(envelope.Category) || !AllowedCategories.Contains(envelope.Category))
        {
            return Fail(
                $"Untrusted preset category '{envelope.Category}'.",
                $"Danh mục preset '{envelope.Category}' không hợp lệ.");
        }

        if (string.IsNullOrWhiteSpace(envelope.PresetName))
        {
            return Fail("Preset name is missing.", "Thiếu tên preset.");
        }

        var errorsEn = new List<string>();
        var errorsVi = new List<string>();
        foreach (var (key, value) in envelope.Settings)
        {
            if (IsForbiddenOrUntrustedKey(key))
            {
                errorsEn.Add($"Forbidden or untrusted key '{key}' is not allowed in presets.");
                errorsVi.Add($"Khóa bị cấm hoặc không tin cậy '{key}' không được phép trong preset.");
                continue;
            }

            if (value.ValueKind == JsonValueKind.Number)
            {
                if (!value.TryGetDouble(out var numeric) || double.IsNaN(numeric) || double.IsInfinity(numeric))
                {
                    errorsEn.Add($"Setting '{key}' has an invalid numeric value.");
                    errorsVi.Add($"Cài đặt '{key}' có giá trị số không hợp lệ.");
                    continue;
                }

                if (TryGetBounds(key, additionalNumericBounds, out var bounds) && (numeric < bounds.Min || numeric > bounds.Max))
                {
                    errorsEn.Add($"Setting '{key}' value {numeric} is outside allowed range [{bounds.Min}, {bounds.Max}].");
                    errorsVi.Add($"Giá trị {numeric} của '{key}' nằm ngoài khoảng cho phép [{bounds.Min}, {bounds.Max}].");
                }
            }
        }

        return errorsEn.Count > 0
            ? new PresetImportResult(false, null, errorsEn, errorsVi)
            : new PresetImportResult(true, envelope, [], []);
    }

    private static PresetImportResult Fail(string en, string vi) => new(false, null, [en], [vi]);

    private static bool TryGetBounds(
        string key,
        IReadOnlyDictionary<string, (double Min, double Max)>? extra,
        out (double Min, double Max) bounds)
    {
        if (extra is not null && extra.TryGetValue(key, out bounds))
        {
            return true;
        }

        return DefaultNumericBounds.TryGetValue(key, out bounds);
    }

    private static bool IsForbiddenOrUntrustedKey(string key) =>
        string.IsNullOrWhiteSpace(key)
        || key.StartsWith('$')
        || ForbiddenKeyMarkers.Any(marker => key.Contains(marker, StringComparison.OrdinalIgnoreCase))
        || string.Equals(key, "Ip", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("Ip", StringComparison.Ordinal);

    private static JsonNode StripForbiddenNested(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            var copy = new JsonObject();
            foreach (var (key, val) in obj.OrderBy(kvp => kvp.Key, StringComparer.Ordinal))
            {
                if (IsForbiddenOrUntrustedKey(key) || val is null)
                {
                    continue;
                }

                copy[key] = StripForbiddenNested(val);
            }

            return copy;
        }

        if (node is JsonArray array)
        {
            var copy = new JsonArray();
            foreach (var item in array)
            {
                if (item is not null)
                {
                    copy.Add(StripForbiddenNested(item));
                }
            }

            return copy;
        }

        return node.DeepClone();
    }
}
