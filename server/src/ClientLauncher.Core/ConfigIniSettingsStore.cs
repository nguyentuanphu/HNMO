// <copyright file="ConfigIniSettingsStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

/// <summary>
/// Cross-platform <c>config.ini</c> reader and writer preserving existing comments, sections, and unrelated keys.
/// Compatible with C++ <c>GameConfig.cpp</c> (<c>[Window]</c>, <c>[Audio]</c>, <c>[UI]</c>, <c>[LOGIN]</c>, <c>[Render]</c>).
/// </summary>
public static class ConfigIniSettingsStore
{
    /// <summary>
    /// Standard resolution options offered in the Options dialog.
    /// </summary>
    public static readonly (int Width, int Height)[] StandardResolutions =
    {
        (800, 600),
        (1024, 768),
        (1280, 720),
        (1440, 900),
        (1600, 900),
        (1920, 1080),
        (2560, 1440),
    };

    /// <summary>
    /// Resolves <c>config.ini</c> path under <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <returns>Path to <c>config.ini</c>.</returns>
    public static string GetConfigIniPath(string clientRoot) =>
        Path.Combine(Path.GetFullPath(clientRoot), "config.ini");

    /// <summary>
    /// Tests whether <c>config.ini</c> (or its parent directory) can be written cleanly without permission errors.
    /// Useful when <c>HNMO.app</c> is launched from a read-only disk image or protected folder.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <returns><c>true</c> if writable; otherwise <c>false</c>.</returns>
    public static bool IsConfigWritable(string clientRoot)
    {
        var iniPath = GetConfigIniPath(clientRoot);
        var dir = Path.GetDirectoryName(iniPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return false;
        }

        try
        {
            if (File.Exists(iniPath))
            {
                var attrs = File.GetAttributes(iniPath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    return false;
                }

                using var probe = File.Open(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                return true;
            }

            var probeFile = Path.Combine(dir, $".write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probeFile, string.Empty);
            File.Delete(probeFile);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads player settings from <c>config.ini</c>, applying defaults for missing keys.
    /// </summary>
    /// <param name="iniPath">Path to <c>config.ini</c>.</param>
    /// <returns>Populated <see cref="ConfigIniSettings"/> instance.</returns>
    public static ConfigIniSettings Load(string iniPath)
    {
        var settings = new ConfigIniSettings();
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath))
        {
            return settings;
        }

        var values = ParseIniMap(File.ReadAllLines(iniPath, Encoding.UTF8));
        if (TryGetInt(values, "Window", "Width", out var width) && width >= 640)
        {
            settings.Width = width;
        }

        if (TryGetInt(values, "Window", "Height", out var height) && height >= 480)
        {
            settings.Height = height;
        }

        if (TryGetBool(values, "Window", "Windowed", out var windowed))
        {
            settings.Windowed = windowed;
        }

        if (TryGetInt(values, "Graphics", "ColorDepth", out var colorDepth))
        {
            settings.ColorDepth = colorDepth == 16 || colorDepth == 0 ? 16 : 32;
        }

        if (TryGetInt(values, "Audio", "SoundVolume", out var sound))
        {
            settings.SoundVolume = Math.Clamp(sound, 0, 10);
        }

        if (TryGetInt(values, "Audio", "MusicVolume", out var music))
        {
            settings.MusicVolume = Math.Clamp(music, 0, 10);
        }

        if (TryGetString(values, "UI", "Locale", out var locale))
        {
            settings.Locale = string.Equals(locale, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        }
        else if (TryGetString(values, "LOGIN", "LanguageSelection", out var loginLang) &&
                 loginLang.StartsWith("Vi", StringComparison.OrdinalIgnoreCase))
        {
            settings.Locale = "vi";
        }

        if (TryGetBool(values, "Render", "EnhancedLighting", out var lighting))
        {
            settings.EnhancedLighting = lighting;
        }

        if (TryGetBool(values, "Render", "DynamicLights", out var dynamicLights))
        {
            settings.DynamicLights = dynamicLights;
        }

        if (TryGetBool(values, "Render", "PostProcessing", out var postProc))
        {
            settings.PostProcessing = postProc;
        }

        return settings;
    }

    /// <summary>
    /// Updates the managed keys inside <paramref name="iniPath"/> while preserving all other sections,
    /// keys, comments, and formatting.
    /// </summary>
    /// <param name="iniPath">Target <c>config.ini</c> path.</param>
    /// <param name="settings">Settings to persist.</param>
    public static void Save(string iniPath, ConfigIniSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(iniPath))
        {
            throw new ArgumentException("INI path is required.", nameof(iniPath));
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(iniPath));
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var isVi = string.Equals(settings.Locale, "vi", StringComparison.OrdinalIgnoreCase);
        var updates = new Dictionary<(string Section, string Key), string>(new SectionKeyComparer())
        {
            [("Window", "Width")] = Math.Max(640, settings.Width).ToString(CultureInfo.InvariantCulture),
            [("Window", "Height")] = Math.Max(480, settings.Height).ToString(CultureInfo.InvariantCulture),
            [("Window", "Windowed")] = settings.Windowed ? "1" : "0",
            [("Graphics", "ColorDepth")] = settings.ColorDepth == 16 ? "16" : "32",
            [("Audio", "SoundVolume")] = Math.Clamp(settings.SoundVolume, 0, 10).ToString(CultureInfo.InvariantCulture),
            [("Audio", "MusicVolume")] = Math.Clamp(settings.MusicVolume, 0, 10).ToString(CultureInfo.InvariantCulture),
            [("UI", "Locale")] = isVi ? "vi" : "en",
            [("LOGIN", "LanguageSelection")] = isVi ? "Vi" : "En",
            [("Render", "EnhancedLighting")] = settings.EnhancedLighting ? "1" : "0",
            [("Render", "DynamicLights")] = settings.DynamicLights ? "1" : "0",
            [("Render", "PostProcessing")] = settings.PostProcessing ? "1" : "0",
        };

        var lines = File.Exists(iniPath)
            ? new List<string>(File.ReadAllLines(iniPath, Encoding.UTF8))
            : new List<string>();

        var writtenKeys = new HashSet<(string Section, string Key)>(new SectionKeyComparer());
        var sectionsFound = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var currentSection = string.Empty;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
            {
                currentSection = trimmed[1..^1].Trim();
                sectionsFound[currentSection] = i;
                continue;
            }

            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
            {
                continue;
            }

            var eq = lines[i].IndexOf('=');
            if (eq <= 0 || string.IsNullOrEmpty(currentSection))
            {
                continue;
            }

            var key = lines[i][..eq].Trim();
            if (updates.TryGetValue((currentSection, key), out var newValue))
            {
                lines[i] = $"{key}={newValue}";
                writtenKeys.Add((currentSection, key));
                sectionsFound[currentSection] = i;
            }
            else
            {
                sectionsFound[currentSection] = i;
            }
        }

        // Insert missing keys inside their existing section or create new sections cleanly at the end.
        foreach (var pair in updates)
        {
            if (writtenKeys.Contains(pair.Key))
            {
                continue;
            }

            var (section, key) = pair.Key;
            var formatted = $"{key}={pair.Value}";
            if (sectionsFound.TryGetValue(section, out var insertAfter))
            {
                lines.Insert(insertAfter + 1, formatted);
                AdjustSectionIndices(sectionsFound, insertAfter);
                sectionsFound[section] = insertAfter + 1;
            }
            else
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                {
                    lines.Add(string.Empty);
                }

                lines.Add($"[{section}]");
                lines.Add(formatted);
                sectionsFound[section] = lines.Count - 1;
            }
        }

        var tmpPath = iniPath + ".tmp";
        File.WriteAllLines(tmpPath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmpPath, iniPath, overwrite: true);
    }

    private static void AdjustSectionIndices(Dictionary<string, int> map, int insertedAfter)
    {
        var keys = new List<string>(map.Keys);
        foreach (var k in keys)
        {
            if (map[k] > insertedAfter)
            {
                map[k]++;
            }
        }
    }

    private static Dictionary<(string Section, string Key), string> ParseIniMap(IEnumerable<string> lines)
    {
        var map = new Dictionary<(string Section, string Key), string>(new SectionKeyComparer());
        var currentSection = string.Empty;
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
            {
                currentSection = trimmed[1..^1].Trim();
                continue;
            }

            var eq = trimmed.IndexOf('=');
            if (eq <= 0 || string.IsNullOrEmpty(currentSection))
            {
                continue;
            }

            var key = trimmed[..eq].Trim();
            var value = trimmed[(eq + 1)..].Trim();
            map[(currentSection, key)] = value;
        }

        return map;
    }

    private static bool TryGetString(Dictionary<(string Section, string Key), string> map, string section, string key, out string value) =>
        map.TryGetValue((section, key), out value!) && !string.IsNullOrWhiteSpace(value);

    private static bool TryGetInt(Dictionary<(string Section, string Key), string> map, string section, string key, out int value)
    {
        value = 0;
        return map.TryGetValue((section, key), out var raw) &&
               int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetBool(Dictionary<(string Section, string Key), string> map, string section, string key, out bool value)
    {
        value = false;
        if (!map.TryGetValue((section, key), out var raw))
        {
            return false;
        }

        if (raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (raw == "0" || string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        return false;
    }

    private sealed class SectionKeyComparer : IEqualityComparer<(string Section, string Key)>
    {
        public bool Equals((string Section, string Key) x, (string Section, string Key) y) =>
            string.Equals(x.Section, y.Section, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Key, y.Key, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Section, string Key) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Section),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Key));
    }
}
