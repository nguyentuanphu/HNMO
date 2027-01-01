// <copyright file="HubBrainSettingsStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.IO;
using System.Text.Json;

/// <summary>
/// Persists and loads per-host Hub Brain opt-in toggles (<c>save/hub-brain-settings.json</c>, all DEFAULT OFF).
/// </summary>
public static class HubBrainSettingsStore
{
    /// <summary>Default filename inside the server save directory.</summary>
    public const string DefaultFileName = "hub-brain-settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Per-host Hub Brain opt-in settings (all DEFAULT OFF).</summary>
    public sealed class HubBrainHostSettings
    {
        /// <summary>Gets or sets a value indicating whether the host opts in to the Public Server Directory (<c>hnmo.au/servers</c>).</summary>
        public bool DirectoryOptIn { get; set; }

        /// <summary>Gets or sets a value indicating whether the host opts in to Hub Holiday/Seasonal packs.</summary>
        public bool HolidayOptIn { get; set; }

        /// <summary>Gets or sets the local enforcement mode for the Anti-Cheat Reputation Feed (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>).</summary>
        public string ReputationFeedMode { get; set; } = "off";
    }

    /// <summary>Normalizes the reputation feed mode to <c>off</c>, <c>warn_only</c>, or <c>auto_block</c>.</summary>
    /// <param name="mode">Raw mode string.</param>
    /// <returns>Normalized mode (<c>off</c> by default).</returns>
    public static string NormalizeReputationMode(string? mode)
    {
        return mode?.Trim().ToLowerInvariant() switch
        {
            "warn_only" => "warn_only",
            "auto_block" => "auto_block",
            _ => "off",
        };
    }

    /// <summary>Resolves <c>hub-brain-settings.json</c> next to <paramref name="hnmoStateFilePath"/>.</summary>
    /// <param name="hnmoStateFilePath">Path to <c>hnmo-state.json</c> (or a file in the save directory).</param>
    /// <returns>Full path to <c>hub-brain-settings.json</c>, or <see langword="null"/> if unset.</returns>
    public static string? ResolvePathNextToStateFile(string? hnmoStateFilePath)
    {
        if (string.IsNullOrWhiteSpace(hnmoStateFilePath))
        {
            return null;
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(hnmoStateFilePath));
        return string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, DefaultFileName);
    }

    /// <summary>
    /// Loads Hub Brain settings; returns <c>true</c> with all-OFF defaults when the file is absent,
    /// and <c>false</c> (fail-closed) when an existing file cannot be read or parsed.
    /// </summary>
    /// <param name="settingsFilePath">Path to <c>hub-brain-settings.json</c>.</param>
    /// <param name="settings">Loaded or default settings.</param>
    /// <returns><c>true</c> if absent or valid; <c>false</c> if existing file is unreadable or corrupt.</returns>
    public static bool TryLoad(string? settingsFilePath, out HubBrainHostSettings settings)
    {
        settings = new HubBrainHostSettings();
        if (string.IsNullOrWhiteSpace(settingsFilePath) || !File.Exists(settingsFilePath))
        {
            return true;
        }

        try
        {
            var json = File.ReadAllText(settingsFilePath);
            var parsed = JsonSerializer.Deserialize<HubBrainHostSettings>(json, JsonOptions);
            if (parsed is null)
            {
                return false;
            }

            parsed.ReputationFeedMode = NormalizeReputationMode(parsed.ReputationFeedMode);
            settings = parsed;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>Atomically saves normalized per-host opt-in settings via a temp file and move.</summary>
    /// <param name="settingsFilePath">Target file path.</param>
    /// <param name="settings">Settings to persist.</param>
    public static void Save(string settingsFilePath, HubBrainHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settingsFilePath);
        ArgumentNullException.ThrowIfNull(settings);

        var normalized = new HubBrainHostSettings
        {
            DirectoryOptIn = settings.DirectoryOptIn,
            HolidayOptIn = settings.HolidayOptIn,
            ReputationFeedMode = NormalizeReputationMode(settings.ReputationFeedMode),
        };

        var fullPath = Path.GetFullPath(settingsFilePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = Path.Combine(dir ?? ".", $"{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(normalized, JsonOptions));
            File.Move(tempPath, fullPath, overwrite: true);
            HolidayRuntimeState.NotifySettingsChanged();
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch (IOException) { }
            }
        }
    }
}
