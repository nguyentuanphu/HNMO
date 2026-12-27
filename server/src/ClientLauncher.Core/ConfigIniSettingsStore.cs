// <copyright file="ConfigIniSettingsStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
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
    /// Windows <c>%APPDATA%\HNMO</c> (fallback <c>%LOCALAPPDATA%\HNMO</c>),
    /// macOS <c>$HOME/Library/Application Support/HNMO</c>,
    /// Linux <c>$XDG_CONFIG_HOME/HNMO</c> or <c>$HOME/.config/HNMO</c>.
    /// Returns <see cref="string.Empty"/> when per-user environment variables are unset (never falls back to shared temp storage).
    /// </summary>
    /// <param name="userConfigRoot">Optional explicit directory override for deterministic tests.</param>
    /// <returns>Full path to the per-user config directory, or <see cref="string.Empty"/> when unavailable.</returns>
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

            return string.Empty;
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetEnvironmentVariable("HOME");
            return !string.IsNullOrWhiteSpace(home)
                ? Path.Combine(home, "Library", "Application Support", UserConfigFolderName)
                : string.Empty;
        }

        var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig) && Path.IsPathFullyQualified(xdgConfig))
        {
            return Path.Combine(xdgConfig, UserConfigFolderName);
        }

        var linuxHome = Environment.GetEnvironmentVariable("HOME");
        return !string.IsNullOrWhiteSpace(linuxHome)
            ? Path.Combine(linuxHome, ".config", UserConfigFolderName)
            : string.Empty;
    }

    /// <summary>
    /// Resolves the canonical per-user <c>client.ini</c> path.
    /// </summary>
    /// <param name="userConfigRoot">Optional explicit directory override for deterministic tests.</param>
    /// <returns>Path to <c>client.ini</c>, or <see cref="string.Empty"/> when per-user config directory is unavailable.</returns>
    public static string GetUserConfigIniPath(string? userConfigRoot = null)
    {
        var dir = GetUserConfigDirectory(userConfigRoot);
        return string.IsNullOrWhiteSpace(dir) ? string.Empty : Path.Combine(dir, UserConfigFileName);
    }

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
        if (!string.IsNullOrWhiteSpace(userPath) && File.Exists(userPath))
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
        var legacyPath = FindLegacyConfigIniPath(clientRoot, legacyExeDirectory);
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            warningSink?.Invoke("Per-user config directory is unavailable; refusing migration to avoid shared temp storage.");
            return legacyPath ?? string.Empty;
        }

        var targetPath = Path.Combine(targetDir, UserConfigFileName);
        try
        {
            EnsureSecureUserConfigDirectory(targetDir);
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

        string? tmpPath = null;
        var moved = false;
        try
        {
            var rawBytes = File.ReadAllBytes(legacyPath);
            if (!TrySanitizeLegacyConfigBytes(rawBytes, out var sourceBytes, out var sanitizeError))
            {
                warningSink?.Invoke($"Could not sanitize legacy '{legacyPath}' ({sanitizeError}); keeping legacy file.");
                return legacyPath;
            }

            WriteAllBytesExclusiveFlushed(targetDir, UserConfigFileName, sourceBytes, out tmpPath);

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
                moved = true;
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
                var cleanupNote = TryRemoveOrQuarantineCorruptTarget(targetPath);
                warningSink?.Invoke($"Destination verification failed for '{targetPath}' ({cleanupNote}); keeping legacy '{legacyPath}'.");
                return legacyPath;
            }

            return targetPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (moved)
            {
                var cleanupNote = TryRemoveOrQuarantineCorruptTarget(targetPath);
                warningSink?.Invoke($"Failed verifying migrated '{targetPath}' ({cleanupNote}): {ex.Message}");
                return legacyPath;
            }

            if (tmpPath is not null)
            {
                TryDeleteQuietly(tmpPath);
            }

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
    /// <param name="defaultLocale">Optional fallback locale (<c>en</c> or <c>vi</c>) used when no saved language exists.</param>
    /// <returns>Populated <see cref="ConfigIniSettings"/> instance.</returns>
    public static ConfigIniSettings Load(string iniPath, string? defaultLocale = null)
    {
        var resolvedDefaultLocale = string.Equals(defaultLocale, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        var settings = new ConfigIniSettings
        {
            Locale = resolvedDefaultLocale,
        };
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
        else if (TryGetString(values, "LOGIN", "LanguageSelection", out var loginLang))
        {
            settings.Locale = loginLang.StartsWith("Vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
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
    /// Ensures <paramref name="iniPath"/> records <paramref name="launcherLanguage"/> when no saved language choice exists yet.
    /// Does not modify an existing file that already specifies <c>[UI] Locale</c> or <c>[LOGIN] LanguageSelection</c>.
    /// </summary>
    /// <param name="iniPath">Target <c>client.ini</c> or <c>config.ini</c> path.</param>
    /// <param name="launcherLanguage">Active launcher language (<c>en</c> or <c>vi</c>).</param>
    /// <returns><c>true</c> if the file was written; <c>false</c> if a saved language already existed or the write was skipped.</returns>
    public static bool EnsureDefaultLocaleBeforeLaunch(string iniPath, string? launcherLanguage)
    {
        if (string.IsNullOrWhiteSpace(iniPath))
        {
            return false;
        }

        try
        {
            if (File.Exists(iniPath))
            {
                var values = ParseIniMap(File.ReadAllLines(iniPath, Encoding.UTF8));
                if (TryGetString(values, "UI", "Locale", out _) ||
                    TryGetString(values, "LOGIN", "LanguageSelection", out _))
                {
                    return false;
                }
            }

            var settings = Load(iniPath, launcherLanguage);
            Save(iniPath, settings);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or NotSupportedException or ArgumentException)
        {
            return false;
        }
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

        var fullIniPath = Path.GetFullPath(iniPath);
        var dir = Path.GetDirectoryName(fullIniPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            if (IsUserConfigDirectory(dir))
            {
                EnsureSecureUserConfigDirectory(dir);
            }
            else
            {
                Directory.CreateDirectory(dir);
            }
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

        var lines = ReadLinesForSave(iniPath);

        var writtenKeys = new HashSet<(string Section, string Key)>(new SectionKeyComparer());
        var sectionsFound = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var currentSection = string.Empty;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (TryParseSectionHeader(trimmed.AsSpan(), out var parsedSection))
            {
                currentSection = parsedSection;
                if (currentSection.Length > 0)
                {
                    sectionsFound[currentSection] = i;
                }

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

        var targetDir = !string.IsNullOrWhiteSpace(dir) ? dir : Environment.CurrentDirectory;
        var payload = Encoding.Latin1
            .GetBytes(string.Join(Environment.NewLine, lines) + Environment.NewLine);
        WriteAllBytesExclusiveFlushed(targetDir, Path.GetFileName(fullIniPath), payload, out var tmpPath);
        try
        {
            File.Move(tmpPath, fullIniPath, overwrite: true);
        }
        catch
        {
            TryDeleteQuietly(tmpPath);
            throw;
        }
    }

    internal static bool TryParseSectionHeader(ReadOnlySpan<char> trimmedLine, out string sectionName)
    {
        sectionName = string.Empty;
        if (trimmedLine.Length < 2 || trimmedLine[0] != '[')
        {
            return false;
        }

        var closeBracket = trimmedLine[1..].IndexOf(']');
        if (closeBracket < 0)
        {
            return false;
        }

        closeBracket += 1;
        var trailing = trimmedLine[(closeBracket + 1)..].Trim();
        if (!trailing.IsEmpty && trailing[0] != ';' && trailing[0] != '#')
        {
            return false;
        }

        sectionName = trimmedLine[1..closeBracket].Trim().ToString();
        return true;
    }

    private static bool TrySanitizeLegacyConfigBytes(byte[] rawBytes, out byte[] sanitizedBytes, out string errorMessage)
    {
        sanitizedBytes = Array.Empty<byte>();
        errorMessage = string.Empty;

        ReadOnlySpan<byte> utf8Bom = [0xEF, 0xBB, 0xBF];
        ReadOnlySpan<byte> utf32LeBom = [0xFF, 0xFE, 0x00, 0x00];
        ReadOnlySpan<byte> utf32BeBom = [0x00, 0x00, 0xFE, 0xFF];
        ReadOnlySpan<byte> utf16LeBom = [0xFF, 0xFE];
        ReadOnlySpan<byte> utf16BeBom = [0xFE, 0xFF];

        var rawSpan = rawBytes.AsSpan();
        if (rawSpan.StartsWith(utf32LeBom) || rawSpan.StartsWith(utf32BeBom))
        {
            errorMessage = "unsupported UTF-32 legacy config encoding";
            return false;
        }

        var workingBytes = rawBytes;
        var convertedFromUtf16 = false;
        if (rawSpan.StartsWith(utf16LeBom) || rawSpan.StartsWith(utf16BeBom))
        {
            var payloadLength = rawBytes.Length - 2;
            if ((payloadLength % 2) != 0)
            {
                errorMessage = "malformed odd-length UTF-16 legacy config";
                return false;
            }

            var bigEndian = rawSpan.StartsWith(utf16BeBom);
            var utf16 = new UnicodeEncoding(bigEndian, byteOrderMark: false, throwOnInvalidBytes: false);
            var decoded = utf16.GetString(rawBytes, 2, payloadLength);
            workingBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(decoded);
            convertedFromUtf16 = true;
        }

        using var output = new MemoryStream(workingBytes.Length);
        var modified = false;
        var inLoginSection = false;
        var pos = 0;
        var isFirstLine = true;

        while (pos < workingBytes.Length)
        {
            var lineStart = pos;
            var lineEnd = pos;
            while (lineEnd < workingBytes.Length && workingBytes[lineEnd] != (byte)'\r' && workingBytes[lineEnd] != (byte)'\n')
            {
                lineEnd++;
            }

            var nextPos = lineEnd;
            if (nextPos < workingBytes.Length)
            {
                if (workingBytes[nextPos] == (byte)'\r' && nextPos + 1 < workingBytes.Length && workingBytes[nextPos + 1] == (byte)'\n')
                {
                    nextPos += 2;
                }
                else
                {
                    nextPos++;
                }
            }

            var fullLine = workingBytes.AsSpan(lineStart, lineEnd - lineStart);
            var lineEnding = workingBytes.AsSpan(lineEnd, nextPos - lineEnd);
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

        sanitizedBytes = (convertedFromUtf16 || modified) ? output.ToArray() : workingBytes;
        return true;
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

    private static bool IsUserConfigDirectory(string directory)
    {
        var userDir = GetUserConfigDirectory();
        if (string.IsNullOrWhiteSpace(userDir))
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var normUserDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(userDir));
        return string.Equals(normDir, normUserDir, comparison);
    }

    private static void EnsureSecureUserConfigDirectory(string targetDir)
    {
        var fullDir = Path.GetFullPath(targetDir);
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(fullDir);
            return;
        }

        var trimmed = fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalized = string.IsNullOrEmpty(trimmed) ? fullDir : trimmed;
        var existingInfo = new DirectoryInfo(normalized);
        if ((existingInfo.Exists || File.Exists(normalized)) && existingInfo.LinkTarget is not null)
        {
            throw new IOException($"User config directory '{normalized}' must not be a symlink.");
        }

        var parent = Path.GetDirectoryName(normalized);
        if (!string.IsNullOrEmpty(parent) && !string.Equals(parent, normalized, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(parent);
        }

        const UnixFileMode ownerOnlyDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(normalized, ownerOnlyDir);
        if (new DirectoryInfo(normalized).LinkTarget is not null)
        {
            throw new IOException($"User config directory '{normalized}' must not be a symlink.");
        }

        // File.SetUnixFileMode relies on the OS rejecting foreign owners with UnauthorizedAccessException/IOException
        // (avoids adding a native stat.st_uid P/Invoke dependency in ClientLauncher.Core).
        var currentMode = File.GetUnixFileMode(normalized);
        const UnixFileMode groupOrOther =
            UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        if ((currentMode & groupOrOther) != 0)
        {
            File.SetUnixFileMode(normalized, ownerOnlyDir);
        }
    }

    private static void WriteAllBytesExclusiveFlushed(string directory, string baseFileName, byte[] bytes, out string tmpPath)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        for (var attempt = 0; attempt < 16; attempt++)
        {
            var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            var candidate = Path.Combine(directory, $"{baseFileName}.tmp-{suffix}");
            FileStream fs;
            try
            {
                fs = new FileStream(candidate, options);
            }
            catch (IOException) when (File.Exists(candidate))
            {
                continue;
            }

            try
            {
                using (fs)
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                tmpPath = candidate;
                return;
            }
            catch
            {
                TryDeleteQuietly(candidate);
                throw;
            }
        }

        throw new IOException($"Could not allocate a unique temp file in '{directory}'.");
    }

    private static string TryRemoveOrQuarantineCorruptTarget(string targetPath)
    {
        try
        {
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }

            return "removed corrupt destination";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
            var name = Path.GetFileName(targetPath);
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                var quarantine = Path.Combine(dir, $"{name}.corrupt-{suffix}");
                try
                {
                    File.Move(targetPath, quarantine, overwrite: false);
                    return $"quarantined corrupt destination to '{quarantine}'";
                }
                catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
                {
                }
            }

            return $"could not remove or quarantine corrupt destination: {ex.Message}";
        }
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

    // One byte is one character, so names and paths which the game wrote in the player's code page survive a save unchanged.
    // Everything the launcher itself writes is ASCII. A UTF-8 mark is not written back: the game can't find the first section behind it.
    private static List<string> ReadLinesForSave(string iniPath)
    {
        var lines = new List<string>();
        if (!File.Exists(iniPath))
        {
            return lines;
        }

        var bytes = File.ReadAllBytes(iniPath);
        var text = bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble)
            ? Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(Encoding.Unicode.GetString(bytes.AsSpan(Encoding.Unicode.Preamble.Length))))
            : Encoding.Latin1.GetString(bytes.AsSpan(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0));
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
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

            if (TryParseSectionHeader(trimmed.AsSpan(), out var parsedSection))
            {
                currentSection = parsedSection;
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
