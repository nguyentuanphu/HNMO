// <copyright file="ClientSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Persisted launcher preferences stored per-user under Application Support / LocalAppData.
/// </summary>
public sealed class ClientSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Gets or sets the launcher UI language code (<c>en</c> or <c>vi</c>).</summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    /// <summary>Gets or sets the last selected server stable key.</summary>
    [JsonPropertyName("selectedServerKey")]
    public string? SelectedServerKey { get; set; }

    /// <summary>Gets or sets the optional user-overridden client data directory.</summary>
    [JsonPropertyName("customClientDirectory")]
    public string? CustomClientDirectory { get; set; }

    /// <summary>Gets or sets the last non-zero sound volume (<c>1..10</c>) for unmute restoration.</summary>
    [JsonPropertyName("lastAudibleSoundVolume")]
    public int LastAudibleSoundVolume { get; set; } = 10;

    /// <summary>Gets or sets the last non-zero music volume (<c>1..10</c>) for unmute restoration.</summary>
    [JsonPropertyName("lastAudibleMusicVolume")]
    public int LastAudibleMusicVolume { get; set; } = 10;

    /// <summary>
    /// Computes the default settings file path.
    /// </summary>
    /// <param name="overrideUserDir">Optional user data directory override.</param>
    /// <returns>Full path to <c>launcher-settings.json</c>.</returns>
    public static string GetDefaultFilePath(string? overrideUserDir = null) =>
        Path.Combine(HostProfileLoader.GetUserDataDirectory(overrideUserDir), "launcher-settings.json");

    /// <summary>
    /// Loads launcher settings from disk, returning defaults if missing or invalid.
    /// </summary>
    /// <param name="settingsPath">Optional settings file path override.</param>
    /// <returns>Loaded or default <see cref="ClientSettings"/>.</returns>
    public static ClientSettings Load(string? settingsPath = null)
    {
        var path = string.IsNullOrWhiteSpace(settingsPath) ? GetDefaultFilePath() : settingsPath;
        if (!File.Exists(path))
        {
            return new ClientSettings();
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<ClientSettings>(json, JsonOptions) ?? new ClientSettings();
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new ClientSettings();
        }
    }

    /// <summary>
    /// Saves launcher settings atomically.
    /// </summary>
    /// <param name="settings">Settings instance to save.</param>
    /// <param name="settingsPath">Optional settings file path override.</param>
    public static void Save(ClientSettings settings, string? settingsPath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var path = string.IsNullOrWhiteSpace(settingsPath) ? GetDefaultFilePath() : settingsPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = path + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tmpPath, json, Encoding.UTF8);
        File.Move(tmpPath, path, overwrite: true);
    }
}
