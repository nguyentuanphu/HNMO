// <copyright file="PanelSaveDiffFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Produces a deterministic, human-readable <c>Before -&gt; After</c> change preview for Undo/Restore,
/// with strict secret/password/token redaction (<c>[REDACTED]</c>) and EN/VI formatting.
/// </summary>
public static class PanelSaveDiffFormatter
{
    private const string RedactedValue = "[REDACTED]";

    private static readonly string[] SecretFieldMarkers =
    [
        "password",
        "secret",
        "token",
        "connectionstring",
        "apikey",
        "privatekey",
        "webhook",
    ];

    /// <summary>Kind of difference between the current state and the target snapshot.</summary>
    public enum DiffKind
    {
        /// <summary>A key was added.</summary>
        Added,

        /// <summary>An existing key's value changed.</summary>
        Changed,

        /// <summary>A key was removed.</summary>
        Removed,

        /// <summary>The plug-in active switch changed.</summary>
        ActiveChanged,
    }

    /// <summary>A single deterministic diff entry with EN and VI formatted lines.</summary>
    /// <param name="Key">The setting key path.</param>
    /// <param name="Kind">The kind of change.</param>
    /// <param name="BeforeDisplay">Sanitized before value.</param>
    /// <param name="AfterDisplay">Sanitized after value.</param>
    /// <param name="LineEn">English <c>Before -&gt; After</c> preview line.</param>
    /// <param name="LineVi">Vietnamese <c>Before -&gt; After</c> preview line.</param>
    public sealed record DiffEntry(
        string Key,
        DiffKind Kind,
        string BeforeDisplay,
        string AfterDisplay,
        string LineEn,
        string LineVi)
    {
        /// <summary>Gets the localized line for the current UI culture.</summary>
        public string LocalizedLine => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? this.LineVi : this.LineEn;
    }

    /// <summary>Formats all differences for a <see cref="PanelPlugInChange"/>.</summary>
    /// <param name="change">The plug-in change.</param>
    /// <returns>Deterministic sorted diff entries.</returns>
    public static IReadOnlyList<DiffEntry> Format(PanelPlugInChange change)
    {
        var entries = new List<DiffEntry>();
        if (change.Before.IsActive != change.After.IsActive)
        {
            var beforeEn = change.Before.IsActive ? "On" : "Off";
            var afterEn = change.After.IsActive ? "On" : "Off";
            var beforeVi = change.Before.IsActive ? "Bật" : "Tắt";
            var afterVi = change.After.IsActive ? "Bật" : "Tắt";
            entries.Add(new DiffEntry(
                "IsActive",
                DiffKind.ActiveChanged,
                beforeEn,
                afterEn,
                $"Feature: {beforeEn} -> {afterEn}",
                $"Tính năng: {beforeVi} -> {afterVi}"));
        }

        entries.AddRange(FormatJson(change.Before.Settings, change.After.Settings));
        return entries;
    }

    /// <summary>Formats all differences between two JSON configuration strings.</summary>
    /// <param name="beforeJson">The before JSON.</param>
    /// <param name="afterJson">The after JSON.</param>
    /// <returns>Deterministic sorted diff entries.</returns>
    public static IReadOnlyList<DiffEntry> FormatJson(string? beforeJson, string? afterJson)
    {
        var before = Flatten(ParseObject(beforeJson));
        var after = Flatten(ParseObject(afterJson));
        var keys = before.Keys.Union(after.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
        var entries = new List<DiffEntry>();

        foreach (var key in keys)
        {
            var hasBefore = before.TryGetValue(key, out var beforeVal);
            var hasAfter = after.TryGetValue(key, out var afterVal);
            if (hasBefore && hasAfter && string.Equals(beforeVal, afterVal, StringComparison.Ordinal))
            {
                continue;
            }

            var isSecret = IsSecretKey(key);
            if (!hasBefore && hasAfter)
            {
                var afterDisplay = isSecret ? RedactedValue : afterVal!;
                entries.Add(new DiffEntry(
                    key,
                    DiffKind.Added,
                    "(none)",
                    afterDisplay,
                    $"{key}: (none) -> {afterDisplay}",
                    $"{key}: (không có) -> {afterDisplay}"));
            }
            else if (hasBefore && !hasAfter)
            {
                var beforeDisplay = isSecret ? RedactedValue : beforeVal!;
                entries.Add(new DiffEntry(
                    key,
                    DiffKind.Removed,
                    beforeDisplay,
                    "(none)",
                    $"{key}: {beforeDisplay} -> (none)",
                    $"{key}: {beforeDisplay} -> (không có)"));
            }
            else
            {
                var beforeDisplay = isSecret ? RedactedValue : beforeVal!;
                var afterDisplay = isSecret ? RedactedValue : afterVal!;
                entries.Add(new DiffEntry(
                    key,
                    DiffKind.Changed,
                    beforeDisplay,
                    afterDisplay,
                    $"{key}: {beforeDisplay} -> {afterDisplay}",
                    $"{key}: {beforeDisplay} -> {afterDisplay}"));
            }
        }

        return entries;
    }

    private static bool IsSecretKey(string keyPath) =>
        keyPath.Split('.').Any(segment => SecretFieldMarkers.Any(marker => segment.Contains(marker, StringComparison.OrdinalIgnoreCase)));

    private static JsonObject ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    private static Dictionary<string, string> Flatten(JsonObject root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        FlattenInto(root, string.Empty, map);
        return map;
    }

    private static void FlattenInto(JsonObject obj, string prefix, Dictionary<string, string> map)
    {
        foreach (var (name, value) in obj)
        {
            if (name.StartsWith('$'))
            {
                continue;
            }

            var path = string.IsNullOrEmpty(prefix) ? name : $"{prefix}.{name}";
            if (value is JsonObject nested)
            {
                FlattenInto(nested, path, map);
            }
            else if (value is JsonArray array)
            {
                map[path] = $"[{array.Count} items]";
            }
            else
            {
                map[path] = value?.ToJsonString() ?? "null";
            }
        }
    }
}
