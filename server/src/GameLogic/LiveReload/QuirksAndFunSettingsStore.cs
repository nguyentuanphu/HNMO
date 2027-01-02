// <copyright file="QuirksAndFunSettingsStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.ItemTrail;
using HNMO.GameLogic.SeasonRules;
using HNMO.Interfaces;

/// <summary>
/// Persisted shared configuration store for <c>quirks-and-fun.json</c> under <c>save/</c>,
/// shared between <c>QuirksAndFunAdminService</c>, <see cref="ClassicQuirksEvaluator"/>,
/// <see cref="S6S9QuirksEvaluator"/>, <see cref="FunLuckyModeService"/>,
/// and <see cref="PersistedPublicItemTrailConfigStore"/>.
/// </summary>
public static class QuirksAndFunSettingsStore
{
    /// <summary>Default settings file name under the <c>save/</c> directory.</summary>
    public const string DefaultFileName = "quirks-and-fun.json";

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private const long CacheTtlMs = 1000;
    private static readonly Lock CacheLock = new();
    private static readonly Lock FileLock = new();
    private static string? _settingsPathOverrideForTests;
    private static string? _cachedPath;
    private static bool _cachedExists;
    private static long _cachedWriteTicks;
    private static long _cachedLength;
    private static long _cachedCheckedTickMs;
    private static QuirksAndFunPersistedDocument _cachedDocument = new();

    /// <summary>Gets or sets an optional path override for deterministic unit tests.</summary>
    internal static string? SettingsPathOverrideForTests
    {
        get => Volatile.Read(ref _settingsPathOverrideForTests);
        set
        {
            Volatile.Write(ref _settingsPathOverrideForTests, value);
            InvalidateCache();
        }
    }

    /// <summary>Resolves the default <c>save/quirks-and-fun.json</c> path.</summary>
    /// <returns>The full path to <c>quirks-and-fun.json</c>.</returns>
    public static string ResolveDefaultSettingsPath()
    {
        if (Volatile.Read(ref _settingsPathOverrideForTests) is { } overridePath && !string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        var settingsPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var saveDir = Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? Path.Combine(AppContext.BaseDirectory, "save");
        return Path.Combine(saveDir, DefaultFileName);
    }

    /// <summary>Invalidates the in-process file cache.</summary>
    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _cachedPath = null;
            _cachedExists = false;
            _cachedWriteTicks = 0;
            _cachedLength = 0;
            _cachedCheckedTickMs = 0;
            _cachedDocument = new QuirksAndFunPersistedDocument();
        }
    }

    /// <summary>Loads the persisted document (all toggles default OFF when missing or unreadable).</summary>
    /// <param name="filePath">Optional explicit file path.</param>
    /// <returns>The loaded document.</returns>
    public static QuirksAndFunPersistedDocument Load(string? filePath = null)
    {
        var useTtlCache = string.IsNullOrWhiteSpace(filePath);
        if (useTtlCache)
        {
            var nowMs = Environment.TickCount64;
            lock (CacheLock)
            {
                if (_cachedPath is not null && (nowMs - _cachedCheckedTickMs) < CacheTtlMs)
                {
                    return _cachedDocument;
                }
            }
        }

        var path = useTtlCache ? ResolveDefaultSettingsPath() : Path.GetFullPath(filePath!);
        var (exists, writeTicks, length) = ProbeFile(path);

        lock (CacheLock)
        {
            if (string.Equals(_cachedPath, path, StringComparison.OrdinalIgnoreCase)
                && _cachedExists == exists
                && _cachedWriteTicks == writeTicks
                && _cachedLength == length)
            {
                if (useTtlCache)
                {
                    _cachedCheckedTickMs = Environment.TickCount64;
                }

                return _cachedDocument;
            }
        }

        QuirksAndFunPersistedDocument loaded;
        if (!exists)
        {
            loaded = new QuirksAndFunPersistedDocument();
        }
        else
        {
            try
            {
                lock (FileLock)
                {
                    var json = File.ReadAllText(path);
                    loaded = JsonSerializer.Deserialize<QuirksAndFunPersistedDocument>(json, ReadJsonOptions)
                        ?? new QuirksAndFunPersistedDocument();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                loaded = new QuirksAndFunPersistedDocument();
            }
        }

        lock (CacheLock)
        {
            _cachedPath = path;
            _cachedExists = exists;
            _cachedWriteTicks = writeTicks;
            _cachedLength = length;
            _cachedCheckedTickMs = Environment.TickCount64;
            _cachedDocument = loaded;
        }

        return loaded;
    }

    /// <summary>Gets the persisted <see cref="PublicItemTrailSeasonConfig"/> for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Normalized realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</param>
    /// <param name="filePath">Optional explicit file path.</param>
    /// <returns>The per-realm configuration (defaults to <c>Enabled = false</c>).</returns>
    public static PublicItemTrailSeasonConfig GetPublicItemTrailConfig(string? realmKey, string? filePath = null)
    {
        if (!PublicItemTrailWriter.TryNormalizeRealm(realmKey, out var normalized))
        {
            return new PublicItemTrailSeasonConfig();
        }

        var doc = Load(filePath);
        if (doc.PublicItemTrailByRealm is { Count: > 0 } byRealm
            && byRealm.TryGetValue(normalized, out var realmCfg)
            && realmCfg is not null)
        {
            return new PublicItemTrailSeasonConfig
            {
                Enabled = realmCfg.Enabled,
                MaskCharacterNames = realmCfg.MaskCharacterNames,
                RetentionDays = Math.Clamp(realmCfg.RetentionDays, PublicItemTrailWriter.MinRetentionDays, PublicItemTrailWriter.MaxRetentionDays),
            };
        }

        if (doc.PublicItemTrail is { Enabled: true } fallback
            && (doc.PublicItemTrailByRealm is null || doc.PublicItemTrailByRealm.Count == 0))
        {
            return new PublicItemTrailSeasonConfig
            {
                Enabled = fallback.Enabled,
                MaskCharacterNames = fallback.MaskCharacterNames,
                RetentionDays = Math.Clamp(fallback.RetentionDays, PublicItemTrailWriter.MinRetentionDays, PublicItemTrailWriter.MaxRetentionDays),
            };
        }

        return new PublicItemTrailSeasonConfig();
    }

    /// <summary>Persists <see cref="PublicItemTrailSeasonConfig"/> for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="config">Configuration to persist.</param>
    /// <param name="filePath">Optional explicit file path.</param>
    public static void SetPublicItemTrailConfig(string realmKey, PublicItemTrailSeasonConfig config, string? filePath = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!PublicItemTrailWriter.TryNormalizeRealm(realmKey, out var normalized))
        {
            return;
        }

        var path = string.IsNullOrWhiteSpace(filePath) ? ResolveDefaultSettingsPath() : Path.GetFullPath(filePath);
        var sanitized = new PublicItemTrailSeasonConfig
        {
            Enabled = config.Enabled,
            MaskCharacterNames = config.MaskCharacterNames,
            RetentionDays = Math.Clamp(config.RetentionDays, PublicItemTrailWriter.MinRetentionDays, PublicItemTrailWriter.MaxRetentionDays),
        };

        lock (FileLock)
        {
            QuirksAndFunPersistedDocument doc;
            if (File.Exists(path))
            {
                try
                {
                    doc = JsonSerializer.Deserialize<QuirksAndFunPersistedDocument>(File.ReadAllText(path), ReadJsonOptions)
                        ?? new QuirksAndFunPersistedDocument();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    doc = new QuirksAndFunPersistedDocument();
                }
            }
            else
            {
                doc = new QuirksAndFunPersistedDocument();
            }

            doc.PublicItemTrailByRealm ??= new Dictionary<string, PublicItemTrailSeasonConfig>(StringComparer.OrdinalIgnoreCase);
            doc.PublicItemTrailByRealm[normalized] = sanitized;
            doc.PublicItemTrail = sanitized;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(doc, WriteJsonOptions));
        }

        InvalidateCache();
    }

    /// <summary>
    /// Runs the one-time Classic 0.97d Auto Play switch consolidation directly at server start
    /// (without waiting for any admin page and without being blocked by the Hub quirks gate).
    /// "Was ON" means: legacy Quirks toggle ON, OR (<c>MuHelperFeaturePlugIn</c> active AND <c>Enabled == true</c>).
    /// Saves the plugin configuration first, then atomically writes the migration mark and clears the legacy flag.
    /// </summary>
    /// <param name="gameConfiguration">The live game configuration containing <c>PlugInConfigurations</c>.</param>
    /// <param name="persistAsync">Optional async callback to persist changes to <paramref name="gameConfiguration"/> when mutated.</param>
    /// <param name="quirksFilePath">Optional explicit path to <c>quirks-and-fun.json</c>.</param>
    /// <param name="isClassicOverride">Optional Classic realm override for tests.</param>
    /// <returns><see langword="true"/> if migration ran and persisted its mark; <see langword="false"/> if skipped or failed.</returns>
    public static async ValueTask<bool> TryMigrateClassicAutoPlayAtStartAsync(
        HNMO.DataModel.Configuration.GameConfiguration gameConfiguration,
        Func<HNMO.PlugIns.PlugInConfiguration, ValueTask<bool>>? persistRowAsync = null,
        string? quirksFilePath = null,
        bool? isClassicOverride = null)
    {
        ArgumentNullException.ThrowIfNull(gameConfiguration);
        var isClassic = isClassicOverride ?? HNMO.GameLogic.PlugIns.ClassicRules.Active;
        if (!isClassic)
        {
            return false;
        }

        var path = string.IsNullOrWhiteSpace(quirksFilePath) ? ResolveDefaultSettingsPath() : Path.GetFullPath(quirksFilePath);
        QuirksAndFunPersistedDocument doc;
        lock (FileLock)
        {
            if (File.Exists(path))
            {
                try
                {
                    var text = File.ReadAllText(path);
                    doc = JsonSerializer.Deserialize<QuirksAndFunPersistedDocument>(text, ReadJsonOptions)
                        ?? throw new JsonException("quirks-and-fun.json deserialized to null.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    // Never overwrite an unreadable or corrupt quirks file.
                    return false;
                }
            }
            else
            {
                doc = new QuirksAndFunPersistedDocument();
            }
        }

        if (doc.ClassicQuirks.ClassicAutoPlayMigrated)
        {
            return false;
        }

        var plugInId = typeof(HNMO.GameLogic.MuHelper.MuHelperFeaturePlugIn).GUID;
        var row = gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == plugInId);
        var rowActive = row?.IsActive is true;
        HNMO.GameLogic.MuHelper.MuHelperConfiguration? parsedCfg = null;
        if (!string.IsNullOrWhiteSpace(row?.CustomConfiguration))
        {
            try
            {
                parsedCfg = JsonSerializer.Deserialize<HNMO.GameLogic.MuHelper.MuHelperConfiguration>(row.CustomConfiguration, ReadJsonOptions);
            }
            catch (JsonException)
            {
                parsedCfg = null;
            }
        }

        var muHelperWasOn = rowActive && parsedCfg?.Enabled is true;
        var (finalEnabled, _) = ClassicQuirksConfig.MigrateClassicAutoPlayOnce(
            muHelperWasOn,
            doc.ClassicQuirks.ClassicAllowMuHelperAutoPlay,
            alreadyMigrated: false);

        if (finalEnabled)
        {
            if (row is null)
            {
                // Cannot switch Auto Play ON without its plugin row; leave unmigrated so we retry safely.
                return false;
            }

            if (!row.IsActive || parsedCfg?.Enabled is not true)
            {
                var updatedJson = SetEnabledInConfigurationJson(row.CustomConfiguration, parsedCfg);
                if (persistRowAsync is not null)
                {
                    var prevActive = row.IsActive;
                    var prevJson = row.CustomConfiguration;
                    row.IsActive = true;
                    row.CustomConfiguration = updatedJson;
                    bool persisted;
                    try
                    {
                        persisted = await persistRowAsync(row).ConfigureAwait(false);
                    }
                    catch
                    {
                        row.IsActive = prevActive;
                        row.CustomConfiguration = prevJson;
                        throw;
                    }

                    if (!persisted)
                    {
                        row.IsActive = prevActive;
                        row.CustomConfiguration = prevJson;
                        return false;
                    }
                }
                else
                {
                    row.IsActive = true;
                    row.CustomConfiguration = updatedJson;
                }
            }
        }

        // Write migration mark only after plugin config update succeeded, bypassing Hub gate checks.
        lock (FileLock)
        {
            doc.ClassicQuirks.ClassicAllowMuHelperAutoPlay = false;
            doc.ClassicQuirks.ClassicAutoPlayMigrated = true;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tempPath, JsonSerializer.Serialize(doc, WriteJsonOptions));
                File.Move(tempPath, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        InvalidateCache();
        return true;
    }

    private static string SetEnabledInConfigurationJson(
        string? existingJson,
        HNMO.GameLogic.MuHelper.MuHelperConfiguration? parsedCfg)
    {
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(existingJson) is System.Text.Json.Nodes.JsonObject obj)
                {
                    if (obj.ContainsKey("enabled"))
                    {
                        obj["enabled"] = true;
                    }
                    else
                    {
                        obj["Enabled"] = true;
                    }

                    return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                }
            }
            catch (JsonException)
            {
            }
        }

        var updated = parsedCfg ?? new HNMO.GameLogic.MuHelper.MuHelperConfiguration();
        updated.Enabled = true;
        return JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true });
    }

    private static (bool Exists, long WriteTicks, long Length) ProbeFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? (true, info.LastWriteTimeUtc.Ticks, info.Length) : (false, 0L, 0L);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, 0L, 0L);
        }
    }
}

/// <summary>
/// Persisted <see cref="IPublicItemTrailConfigStore"/> backed by <c>save/quirks-and-fun.json</c>.
/// </summary>
public sealed class PersistedPublicItemTrailConfigStore : IPublicItemTrailConfigStore
{
    private readonly string? _filePath;

    /// <summary>Initializes a new instance of the <see cref="PersistedPublicItemTrailConfigStore"/> class.</summary>
    /// <param name="filePath">Optional explicit settings file path (defaults to <see cref="QuirksAndFunSettingsStore.ResolveDefaultSettingsPath"/>).</param>
    public PersistedPublicItemTrailConfigStore(string? filePath = null)
    {
        this._filePath = filePath;
    }

    /// <inheritdoc />
    public PublicItemTrailSeasonConfig GetSeasonConfig(string realmKey)
        => QuirksAndFunSettingsStore.GetPublicItemTrailConfig(realmKey, this._filePath);

    /// <inheritdoc />
    public void SetSeasonConfig(string realmKey, PublicItemTrailSeasonConfig config)
        => QuirksAndFunSettingsStore.SetPublicItemTrailConfig(realmKey, config, this._filePath);
}

/// <summary>
/// Obfuscar-safe JSON document schema for <c>save/quirks-and-fun.json</c>.
/// </summary>
public sealed class QuirksAndFunPersistedDocument
{
    /// <summary>Gets or sets Classic 0.97d quirks config.</summary>
    [JsonPropertyName("classicQuirks")]
    public ClassicQuirksConfig ClassicQuirks { get; set; } = new();

    /// <summary>Gets or sets S6.3/S9 quirks config.</summary>
    [JsonPropertyName("s6S9Quirks")]
    public S6S9QuirksConfig S6S9Quirks { get; set; } = new();

    /// <summary>Gets or sets Fun / Lucky x2 config.</summary>
    [JsonPropertyName("funLucky")]
    public FunLuckyModeConfig FunLucky { get; set; } = new();

    /// <summary>Gets or sets the active Public Item Trail config.</summary>
    [JsonPropertyName("publicItemTrail")]
    public PublicItemTrailSeasonConfig PublicItemTrail { get; set; } = new();

    /// <summary>Gets or sets per-realm Public Item Trail configs keyed by <c>s6</c>/<c>s9</c>/<c>classic</c>/<c>arena</c>.</summary>
    [JsonPropertyName("publicItemTrailByRealm")]
    public Dictionary<string, PublicItemTrailSeasonConfig>? PublicItemTrailByRealm { get; set; }
}
