// <copyright file="LoggingConfigurationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Nito.AsyncEx;

/// <summary>Reads and updates the <c>Serilog</c> section of <c>appsettings.json</c> in place (§3.7).</summary>
public sealed class LoggingConfigurationService(string filePath)
{
    /// <summary>Root JSON section name.</summary>
    public static readonly string SectionName = "Serilog";

    /// <summary>Default minimum log level.</summary>
    public static readonly string DefaultLevel = "Information";

    /// <summary>Supported Serilog levels in detail order.</summary>
    public static readonly IReadOnlyList<string> Levels = ["Verbose", "Debug", "Information", "Warning", "Error", "Fatal"];

    private static readonly JsonDocumentOptions ReadDocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly AsyncLock _gate = new();

    /// <summary>Gets the target <c>appsettings.json</c> path.</summary>
    public string FilePath { get; } = filePath;

    /// <summary>Normalizes a level name or throws <see cref="ArgumentException"/> if unrecognized.</summary>
    /// <param name="level">The candidate level.</param>
    /// <returns>The canonical level string.</returns>
    public static string ValidateLevel(string? level)
    {
        var match = Levels.FirstOrDefault(l => string.Equals(l, level?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? throw new ArgumentException($"Unsupported log level '{level}'.", nameof(level));
    }

    /// <summary>Reads the current logging settings.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The logging settings snapshot.</returns>
    public async Task<LoggingSettings> ReadAsync(CancellationToken cancellationToken = default)
    {
        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);
        var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
        if (root[SectionName] is not JsonObject section)
        {
            return new LoggingSettings();
        }

        var defaultLevel = DefaultLevel;
        var overrides = new List<LogLevelOverride>();
        var minLevel = section["MinimumLevel"];
        if (minLevel is JsonValue scalar && scalar.TryGetValue<string>(out var raw))
        {
            defaultLevel = NormalizeOrDefault(raw);
        }
        else if (minLevel is JsonObject minObj)
        {
            if (minObj["Default"] is JsonValue defVal && defVal.TryGetValue<string>(out var defStr))
            {
                defaultLevel = NormalizeOrDefault(defStr);
            }

            if (minObj["Override"] is JsonObject ovObj)
            {
                foreach (var kvp in ovObj)
                {
                    if (kvp.Value is JsonValue ovVal && ovVal.TryGetValue<string>(out var ovStr))
                    {
                        overrides.Add(new LogLevelOverride(kvp.Key, NormalizeOrDefault(ovStr)));
                    }
                }
            }
        }

        return new LoggingSettings
        {
            DefaultLevel = defaultLevel,
            Overrides = overrides,
            SectionJson = section.ToJsonString(WriteJsonOptions),
        };
    }

    /// <summary>Updates the default minimum level while preserving short-form scalar when possible (§3.7).</summary>
    /// <param name="level">The new level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task SaveDefaultLevelAsync(string level, CancellationToken cancellationToken = default)
    {
        var canonical = ValidateLevel(level);
        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);
        var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
        var section = EnsureSection(root);

        if (section["MinimumLevel"] is JsonValue)
        {
            section["MinimumLevel"] = canonical;
        }
        else
        {
            var minObj = section["MinimumLevel"] as JsonObject ?? new JsonObject();
            minObj["Default"] = canonical;
            section["MinimumLevel"] = minObj;
        }

        await this.WriteRootAsync(root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates default level and overrides, keeping short-form scalar when overrides are empty (§3.7).</summary>
    /// <param name="defaultLevel">The default level.</param>
    /// <param name="overrides">The overrides.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task SaveMinimumLevelsAsync(string defaultLevel, IReadOnlyList<LogLevelOverride> overrides, CancellationToken cancellationToken = default)
    {
        var canonicalDefault = ValidateLevel(defaultLevel);
        var validated = overrides.Select(o => new LogLevelOverride(o.Source, ValidateLevel(o.Level))).ToList();

        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);
        var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
        var section = EnsureSection(root);

        if (section["MinimumLevel"] is JsonValue && validated.Count == 0)
        {
            section["MinimumLevel"] = canonicalDefault;
        }
        else
        {
            var minObj = section["MinimumLevel"] as JsonObject ?? new JsonObject();
            minObj["Default"] = canonicalDefault;
            if (validated.Count == 0)
            {
                minObj.Remove("Override");
            }
            else
            {
                var ovObj = new JsonObject();
                foreach (var ov in validated)
                {
                    ovObj[ov.Source] = ov.Level;
                }

                minObj["Override"] = ovObj;
            }

            section["MinimumLevel"] = minObj;
        }

        await this.WriteRootAsync(root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces the entire <c>Serilog</c> section JSON (§3.7).</summary>
    /// <param name="sectionJson">The raw JSON object text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task SaveSectionAsync(string sectionJson, CancellationToken cancellationToken = default)
    {
        var parsed = JsonNode.Parse(sectionJson, documentOptions: ReadDocOptions) as JsonObject
            ?? throw new JsonException("Logging section must be a JSON object.");

        using var lockHandle = await this._gate.LockAsync(cancellationToken).ConfigureAwait(false);
        var root = await this.ReadRootAsync(cancellationToken).ConfigureAwait(false);
        root[SectionName] = parsed;
        await this.WriteRootAsync(root, cancellationToken).ConfigureAwait(false);
    }

    private static string NormalizeOrDefault(string? level)
        => Levels.FirstOrDefault(l => string.Equals(l, level?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? DefaultLevel;

    private static JsonObject EnsureSection(JsonObject root)
    {
        if (root[SectionName] is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject();
        root[SectionName] = created;
        return created;
    }

    private async Task<JsonObject> ReadRootAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(this.FilePath))
        {
            return new JsonObject();
        }

        var text = await File.ReadAllTextAsync(this.FilePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new JsonObject();
        }

        return JsonNode.Parse(text, documentOptions: ReadDocOptions) as JsonObject ?? new JsonObject();
    }

    private async Task WriteRootAsync(JsonObject root, CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(this.FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = root.ToJsonString(WriteJsonOptions);
        await File.WriteAllTextAsync(this.FilePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
    }
}
