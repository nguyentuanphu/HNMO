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
    /// <summary>Legacy config file name stored beside old client installs.</summary>
    public const string LegacyConfigFileName = "config.ini";

    /// <summary>Canonical per-user client config file name.</summary>
    public const string UserConfigFileName = "client.ini";

    /// <summary>Per-user config directory name under AppData / Application Support / XDG config.</summary>
    public const string UserConfigFolderName = "HNMO";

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
    /// Resolves the per-user directory holding <c>client.ini</c>:
    /// Windows <c>%APPDATA%\HNMO</c> (fallback <c>%LOCALAPPDATA%\HNMO</c>, then temp),
    /// macOS <c>$HOME/Library/Application Support/HNMO</c>,
    /// Linux <c>$XDG_CONFIG_HOME/HNMO</c> or <c>$HOME/.config/HNMO</c>.
    /// </summary>
    /// <param name="userConfigRoot">Optional explicit directory override for deterministic tests.</param>
    /// <returns>Full path to the per-user config directory.</returns>
    public static string GetUserConfigDirectory(string? userConfigRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(userConfigRoot))
        {
            return Path.GetFullPath(userConfigRoot);
        }

        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(appData))
            {
                return Path.Combine(appData, UserConfigFolderName);
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(localAppData, UserConfigFolderName);
            }

            return Path.Combine(Path.GetTempPath(), UserConfigFolderName);
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home))
            {
                home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            return !string.IsNullOrWhiteSpace(home)
                ? Path.Combine(home, "Library", "Application Support", UserConfigFolderName)
                : Path.Combine(Path.GetTempPath(), UserConfigFolderName);
        }

        var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig) && Path.IsPathFullyQualified(xdgConfig))
        {
            return Path.Combine(xdgConfig, UserConfigFolderName);
        }

        var linuxHome = Environment.GetEnvironmentVariable("HOME");
        if (string.IsNullOrWhiteSpace(linuxHome))
        {
            linuxHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return !string.IsNullOrWhiteSpace(linuxHome)
            ? Path.Combine(linuxHome, ".config", UserConfigFolderName)
            : Path.Combine(Path.GetTempPath(), UserConfigFolderName);
    }

    /// <summary>
    /// Resolves the canonical per-user <c>client.ini</c> path.
    /// </summary>
    /// <param name="userConfigRoot">Optional explicit directory override for deterministic tests.</param>
    /// <returns>Path to <c>client.ini</c>.</returns>
    public static string GetUserConfigIniPath(string? userConfigRoot = null) =>
        Path.Combine(GetUserConfigDirectory(userConfigRoot), UserConfigFileName);

    /// <summary>
    /// Resolves legacy <c>config.ini</c> path under <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <returns>Path to legacy <c>config.ini</c>.</returns>
    public static string GetConfigIniPath(string clientRoot) =>
        Path.Combine(Path.GetFullPath(clientRoot), LegacyConfigFileName);

    /// <summary>
    /// Resolves the INI path to read without triggering migration: prefers user <c>client.ini</c> when it exists,
    /// otherwise falls back to legacy <c>&lt;clientRoot&gt;/config.ini</c> (or distinct <paramref name="legacyExeDirectory"/>).
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <param name="userConfigRoot">Optional explicit directory override for deterministic tests.</param>
    /// <param name="legacyExeDirectory">Optional distinct executable directory to check for legacy <c>config.ini</c>.</param>
    /// <returns>Path to read.</returns>
    public static string ResolveConfigIniPathForRead(
        string clientRoot,
        string? userConfigRoot = null,
        string? legacyExeDirectory = null)
    {
        var userPath = GetUserConfigIniPath(userConfigRoot);
        if (File.Exists(userPath))
        {
            return userPath;
        }

        var legacyPath = FindLegacyConfigIniPath(clientRoot, legacyExeDirectory);
        return legacyPath ?? userPath;
    }

    /// <summary>
    /// Resolves user <c>client.ini</c> and safely migrates legacy <c>&lt;clientRoot&gt;/config.ini</c>
    /// (or distinct <paramref name="legacyExeDirectory"/>) on first start without ever overwriting an existing <c>client.ini</c>.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <param name="legacyExeDirectory">Optional distinct executable directory to check for legacy <c>config.ini</c>.</param>
    /// <param name="userConfigRoot">Optional explicit user config directory holding <c>client.ini</c> for deterministic tests.</param>
    /// <param name="warningSink">Optional callback receiving non-fatal migration warnings.</param>
    /// <returns>Active config path (<c>client.ini</c>, or legacy fallback if target directory cannot be created or migration fails).</returns>
    public static string ResolveAndMigrateConfigIniPath(
        string clientRoot,
        string? legacyExeDirectory = null,
        string? userConfigRoot = null,
        Action<string>? warningSink = null)
    {
        var targetDir = GetUserConfigDirectory(userConfigRoot);
        var targetPath = Path.Combine(targetDir, UserConfigFileName);
        var legacyPath = FindLegacyConfigIniPath(clientRoot, legacyExeDirectory);

        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            warningSink?.Invoke($"Could not create user config directory '{targetDir}': {ex.Message}");
            return legacyPath ?? targetPath;
        }

        if (File.Exists(targetPath))
        {
            return targetPath;
        }

        if (legacyPath is null)
        {
            return targetPath;
        }

        var tmpPath = Path.Combine(targetDir, $"{UserConfigFileName}.tmp-{Environment.ProcessId}");
        try
        {
            var sourceBytes = SanitizeLegacyConfigBytes(File.ReadAllBytes(legacyPath));
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(sourceBytes, 0, sourceBytes.Length);
                fs.Flush(flushToDisk: true);
            }

            var tmpBytes = File.ReadAllBytes(tmpPath);
            if (!tmpBytes.AsSpan().SequenceEqual(sourceBytes))
            {
                TryDeleteQuietly(tmpPath);
                warningSink?.Invoke($"Migration temp verification failed for '{tmpPath}'; keeping legacy '{legacyPath}'.");
                return legacyPath;
            }

            try
            {
                File.Move(tmpPath, targetPath, overwrite: false);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                // Another launcher/client created client.ini first; preserve theirs.
                TryDeleteQuietly(tmpPath);
                return targetPath;
            }

            var destBytes = File.ReadAllBytes(targetPath);
            if (!destBytes.AsSpan().SequenceEqual(sourceBytes))
            {
                warningSink?.Invoke($"Destination verification failed for '{targetPath}'; keeping legacy '{legacyPath}'.");
                return legacyPath;
            }

            try
            {
                File.Delete(legacyPath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Read-only install directory is non-fatal once client.ini is safely written and verified.
                warningSink?.Invoke($"Migrated '{legacyPath}' to '{targetPath}', but could not delete legacy file: {ex.Message}");
            }

            return targetPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteQuietly(tmpPath);
            warningSink?.Invoke($"Failed migrating '{legacyPath}' to '{targetPath}': {ex.Message}");
            return File.Exists(targetPath) ? targetPath : legacyPath;
        }
    }

    /// <summary>
    /// Tests whether the user <c>client.ini</c> (or its parent directory) can be written cleanly without permission errors.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory (kept for API compatibility).</param>
    /// <returns><c>true</c> if writable; otherwise <c>false</c>.</returns>
    public static bool IsConfigWritable(string clientRoot) =>
        IsConfigFileWritable(GetUserConfigIniPath());

    /// <summary>
    /// Tests whether <paramref name="iniPath"/> (or its nearest existing parent directory) can be written cleanly.
    /// </summary>
    /// <param name="iniPath">Target INI file path.</param>
    /// <returns><c>true</c> if writable; otherwise <c>false</c>.</returns>
    public static bool IsConfigFileWritable(string iniPath)
    {
        if (string.IsNullOrWhiteSpace(iniPath))
        {
            return false;
        }

        var fullIniPath = Path.GetFullPath(iniPath);
        var dir = Path.GetDirectoryName(fullIniPath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            return false;
        }

        try
        {
            if (File.Exists(fullIniPath))
            {
                var attrs = File.GetAttributes(fullIniPath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    return false;
                }

                using var probe = File.Open(fullIniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                return true;
            }

            var probeDir = dir;
            while (!Directory.Exists(probeDir))
            {
                var parent = Path.GetDirectoryName(probeDir);
                if (string.IsNullOrWhiteSpace(parent) || string.Equals(parent, probeDir, StringComparison.Ordinal))
                {
                    return false;
                }

                probeDir = parent;
            }

            var probeFile = Path.Combine(probeDir, $".write-probe-{Guid.NewGuid():N}.tmp");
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

    private static byte[] SanitizeLegacyConfigBytes(byte[] rawBytes)
    {
        ReadOnlySpan<byte> utf8Bom = [0xEF, 0xBB, 0xBF];
        using var output = new MemoryStream(rawBytes.Length);
        var modified = false;
        var inLoginSection = false;
        var pos = 0;
        var isFirstLine = true;

        while (pos < rawBytes.Length)
        {
            var lineStart = pos;
            var lineEnd = pos;
            while (lineEnd < rawBytes.Length && rawBytes[lineEnd] != (byte)'\r' && rawBytes[lineEnd] != (byte)'\n')
            {
                lineEnd++;
            }

            var nextPos = lineEnd;
            if (nextPos < rawBytes.Length)
            {
                if (rawBytes[nextPos] == (byte)'\r' && nextPos + 1 < rawBytes.Length && rawBytes[nextPos + 1] == (byte)'\n')
                {
                    nextPos += 2;
                }
                else
                {
                    nextPos++;
                }
            }

            var fullLine = rawBytes.AsSpan(lineStart, lineEnd - lineStart);
            var lineEnding = rawBytes.AsSpan(lineEnd, nextPos - lineEnd);
            var content = fullLine;
            var bomOffset = 0;
            if (isFirstLine && content.StartsWith(utf8Bom))
            {
                content = content[utf8Bom.Length..];
                bomOffset = utf8Bom.Length;
            }

            isFirstLine = false;
            var trimmed = TrimAscii(content);
            if (TryParseSectionHeader(trimmed, out var sectionName))
            {
                inLoginSection = EqualsIgnoreCaseAscii(sectionName, "LOGIN"u8);
                output.Write(fullLine);
                output.Write(lineEnding);
                pos = nextPos;
                continue;
            }

            if (inLoginSection && !trimmed.IsEmpty && trimmed[0] != (byte)';' && trimmed[0] != (byte)'#')
            {
                var eq = content.IndexOf((byte)'=');
                if (eq > 0)
                {
                    var key = TrimAscii(content[..eq]);
                    var value = TrimAscii(content[(eq + 1)..]);
                    if (IsPlaintextLoginKey(key))
                    {
                        modified = true;
                        pos = nextPos;
                        continue;
                    }

                    if (IsEncryptedLoginKey(key))
                    {
                        var shouldBlank = OperatingSystem.IsWindows()
                            ? !value.IsEmpty && !IsValidEvenHex(value)
                            : !value.IsEmpty;
                        if (shouldBlank)
                        {
                            output.Write(fullLine[..(bomOffset + eq + 1)]);
                            output.Write(lineEnding);
                            modified = true;
                            pos = nextPos;
                            continue;
                        }
                    }

                    if (!OperatingSystem.IsWindows() &&
                        EqualsIgnoreCaseAscii(key, "savepassword"u8) &&
                        !value.IsEmpty &&
                        !value.SequenceEqual("0"u8))
                    {
                        output.Write(fullLine[..(bomOffset + eq + 1)]);
                        output.WriteByte((byte)'0');
                        output.Write(lineEnding);
                        modified = true;
                        pos = nextPos;
                        continue;
                    }
                }
            }

            output.Write(fullLine);
            output.Write(lineEnding);
            pos = nextPos;
        }

        return modified ? output.ToArray() : rawBytes;
    }

    private static bool TryParseSectionHeader(ReadOnlySpan<byte> trimmedLine, out ReadOnlySpan<byte> sectionName)
    {
        sectionName = default;
        if (trimmedLine.Length < 2 || trimmedLine[0] != (byte)'[')
        {
            return false;
        }

        var closeBracket = trimmedLine[1..].IndexOf((byte)']');
        if (closeBracket < 0)
        {
            return false;
        }

        closeBracket += 1;
        var trailing = TrimAscii(trimmedLine[(closeBracket + 1)..]);
        if (!trailing.IsEmpty && trailing[0] != (byte)';' && trailing[0] != (byte)'#')
        {
            return false;
        }

        sectionName = TrimAscii(trimmedLine[1..closeBracket]);
        return true;
    }

    private static ReadOnlySpan<byte> TrimAscii(ReadOnlySpan<byte> span)
    {
        while (!span.IsEmpty && (span[0] == (byte)' ' || span[0] == (byte)'\t'))
        {
            span = span[1..];
        }

        while (!span.IsEmpty && (span[^1] == (byte)' ' || span[^1] == (byte)'\t'))
        {
            span = span[..^1];
        }

        return span;
    }

    private static bool EqualsIgnoreCaseAscii(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            var a = left[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(left[i] - 'A' + 'a') : left[i];
            var b = right[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(right[i] - 'A' + 'a') : right[i];
            if (a != b)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidEvenHex(ReadOnlySpan<byte> value)
    {
        if (value.Length < 2 || (value.Length % 2) != 0)
        {
            return false;
        }

        foreach (var b in value)
        {
            var isHex = b is (>= (byte)'0' and <= (byte)'9') or (>= (byte)'a' and <= (byte)'f') or (>= (byte)'A' and <= (byte)'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPlaintextLoginKey(ReadOnlySpan<byte> key) =>
        EqualsIgnoreCaseAscii(key, "username"u8) ||
        EqualsIgnoreCaseAscii(key, "password"u8) ||
        EqualsIgnoreCaseAscii(key, "id"u8) ||
        EqualsIgnoreCaseAscii(key, "pw"u8) ||
        EqualsIgnoreCaseAscii(key, "user"u8) ||
        EqualsIgnoreCaseAscii(key, "pass"u8) ||
        EqualsIgnoreCaseAscii(key, "pwd"u8);

    private static bool IsEncryptedLoginKey(ReadOnlySpan<byte> key) =>
        EqualsIgnoreCaseAscii(key, "encryptedusername"u8) ||
        EqualsIgnoreCaseAscii(key, "encryptedpassword"u8);

    private static string? FindLegacyConfigIniPath(string clientRoot, string? legacyExeDirectory)
    {
        var primary = string.IsNullOrWhiteSpace(clientRoot) ? null : GetConfigIniPath(clientRoot);
        if (primary is not null && File.Exists(primary))
        {
            return primary;
        }

        if (!string.IsNullOrWhiteSpace(legacyExeDirectory))
        {
            var secondary = GetConfigIniPath(legacyExeDirectory);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if ((primary is null || !string.Equals(Path.GetFullPath(secondary), Path.GetFullPath(primary), comparison)) &&
                File.Exists(secondary))
            {
                return secondary;
            }
        }

        return null;
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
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
