// <copyright file="HostSettingsStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

/// <summary>
/// Loads, migrates, and atomically saves <see cref="HostSettings"/> in <c>save/hnmo-settings.json</c>.
/// </summary>
public static class HostSettingsStore
{
    /// <summary>
    /// The exit code returned by the server process when a full restart is requested.
    /// </summary>
    public const int RestartExitCode = 75;

    /// <summary>
    /// The exit code returned by the server process when it refuses to start, because a newer version already moved the
    /// game data. Starting it again doesn't help.
    /// </summary>
    public const int NewerDataExitCode = 76;

    /// <summary>
    /// The exit code returned by the launcher and the server process when they refuse to start, because the host's settings
    /// file is there but can't be read (<see cref="HostSettingsUnreadableException"/>). Starting again doesn't help.
    /// </summary>
    public const int UnreadableSettingsExitCode = 77;

    /// <summary>How long a start waits for a settings file which another program holds.</summary>
    public static readonly TimeSpan StartBusyWait = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The launcher sets this environment variable to 1 for the game servers when the website's old welcome coins setting
    /// couldn't be taken over: nobody gets welcome coins then until the settings file holds the host's amount.
    /// </summary>
    public const string WelcomeCoinsWaitVariableName = "HNMO_WELCOME_COINS_WAIT";

    /// <summary>
    /// The default settings file name inside the <c>save</c> directory.
    /// </summary>
    public const string FileName = "hnmo-settings.json";

    /// <summary>
    /// The environment variable that points to <c>hnmo-settings.json</c>.
    /// </summary>
    public const string EnvironmentVariableName = "HNMO_SETTINGS_FILE";

    /// <summary>The loopback port of the launcher owning the primary admin process.</summary>
    public const string LauncherWebPortVariableName = "HNMO_LAUNCHER_WEB_PORT";

    /// <summary>Schema version stamped once when migrating legacy multi-season configurations.</summary>
    public const int CurrentGrandfatherSchemaVersion = 1;

    private const string GrandfatherSealKeyFileName = ".hnmo-settings-seal.key";
    private const string AdmissionSealFileName = ".hnmo-admission-seal.json";
    private const string GrandfatherHmacDomain = "HNMO-GRANDFATHER-V1";
    private const string AdmissionSealHmacDomain = "HNMO-ADMISSION-SEAL-V1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// The content of each settings file this process last read or saved. A program goes on with it when the file becomes
    /// unreadable while it runs, so that its limits and seasons don't jump to the defaults.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> LastRead = new();

    /// <summary>How long a read waits for a file which another program holds.</summary>
    private static readonly TimeSpan BusyWait = TimeSpan.FromMilliseconds(100);

    /// <summary>How long a read waits for a file which doesn't hold settings: an editor may be writing it just now.</summary>
    private static readonly TimeSpan DamagedWait = TimeSpan.FromMilliseconds(50);

    /// <summary>How long a save waits for a file which another program holds.</summary>
    private static readonly TimeSpan SaveBusyWait = TimeSpan.FromMilliseconds(700);

    private static long _saveSequence;

    /// <summary>Gets a monotonic counter incremented every time a settings file is written by this process.</summary>
    public static long SaveSequence => System.Threading.Volatile.Read(ref _saveSequence);

    private enum ReadResult
    {
        Missing,
        Read,
        Unreadable,
    }

    private sealed class AdmissionSealDocument
    {
        public int Version { get; set; }

        public string[] Seasons { get; set; } = [];

        public string Hmac { get; set; } = string.Empty;
    }

    /// <summary>
    /// Resolves the path to <c>save/hnmo-settings.json</c> from the environment or standard package layout.
    /// </summary>
    /// <param name="baseDirectory">The application base directory.</param>
    /// <returns>The resolved file path.</returns>
    public static string ResolveDefaultPath(string baseDirectory)
    {
        var fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv);
        }

        var parentSave = Path.GetFullPath(Path.Combine(baseDirectory, "..", "save"));
        if (Directory.Exists(parentSave))
        {
            return Path.Combine(parentSave, FileName);
        }

        // Tidy 1.1.0 layout (<root>/app/server/): always use <root>/save. Only below a folder named "app": the folder
        // above an HNMO of the old layout can hold a "save" of something else.
        var parent = Path.GetFullPath(Path.Combine(baseDirectory, ".."));
        var grandParent = Path.GetFullPath(Path.Combine(parent, ".."));
        var grandParentSave = Path.Combine(grandParent, "save");
        if (string.Equals(Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "app", StringComparison.OrdinalIgnoreCase)
            && (Directory.Exists(grandParentSave)
            || File.Exists(Path.Combine(grandParent, "HNMO Server.exe"))
            || File.Exists(Path.Combine(grandParent, "app", "manifest.json"))
            || File.Exists(Path.Combine(grandParent, "app", "version.json"))))
        {
            return Path.Combine(grandParentSave, FileName);
        }

        return Path.GetFullPath(Path.Combine(baseDirectory, "save", FileName));
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> if the file already exists; otherwise returns <c>null</c>. When the file can't be
    /// read, it returns the settings this process last read from it, or <c>null</c> if there are none.
    /// </summary>
    /// <param name="settingsPath">The path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The loaded settings or <c>null</c>.</returns>
    public static HostSettings? TryLoad(string settingsPath) => TryLoad(settingsPath, skipGrandfatherCheck: false);

    /// <summary>
    /// Loads <see cref="HostSettings"/> if the file already exists; otherwise returns <c>null</c>. When the file can't be
    /// read, it returns the settings this process last read from it, or <c>null</c> if there are none.
    /// </summary>
    /// <param name="settingsPath">The path to <c>hnmo-settings.json</c>.</param>
    /// <param name="skipGrandfatherCheck">When <see langword="true"/>, skips consulting <see cref="GrandfatherSealStore"/> (used by <c>-demo</c>).</param>
    /// <returns>The loaded settings or <c>null</c>.</returns>
    public static HostSettings? TryLoad(string settingsPath, bool skipGrandfatherCheck)
    {
        if (!File.Exists(settingsPath))
        {
            return LastReadOfMissingFile(settingsPath, skipGrandfatherCheck) ?? DefaultsWhenMissing?.Invoke();
        }

        if (TryLoadFile(settingsPath, out _, skipGrandfatherCheck) is { } settings)
        {
            return settings;
        }

        if (!LastRead.TryGetValue(Path.GetFullPath(settingsPath), out var lastRead))
        {
            return null;
        }

        var old = Parse(lastRead, settingsPath, out _, skipGrandfatherCheck);
        old.IsOldCopy = true;
        return old;
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> without waiting for another program which holds the file, for callers that answer a web request.
    /// </summary>
    /// <param name="settingsPath">The path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The loaded settings, or <c>null</c> if the file is missing or can't be read now.</returns>
    public static HostSettings? TryLoadOnce(string settingsPath)
        => Read(settingsPath, TimeSpan.Zero, out var raw, out _) == ReadResult.Read
            ? Parse(raw, settingsPath, out _, skipGrandfatherCheck: false)
            : null;

    /// <summary>
    /// Loads <see cref="HostSettings"/> from <paramref name="settingsPath"/>, returning a new instance only when the
    /// file does not exist yet and throwing <see cref="HostSettingsUnreadableException"/> if an existing file cannot be read.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns>The loaded or newly created settings.</returns>
    public static HostSettings LoadOrCreateStrict(string settingsPath)
    {
        return Read(settingsPath, BusyWait, out var raw, out var cause) switch
        {
            ReadResult.Read => Parse(raw, settingsPath, out _, skipGrandfatherCheck: false),
            ReadResult.Missing => LastReadOfMissingFile(settingsPath, skipGrandfatherCheck: false) ?? DefaultsWhenMissing?.Invoke() ?? new HostSettings(),
            _ => throw new HostSettingsUnreadableException(cause),
        };
    }

    /// <summary>
    /// Gets or sets the settings <see cref="TryLoad"/> returns when there is no settings file. Only the in-memory demo
    /// (<c>-demo</c>, whose data is gone when it stops) sets it, so its seeded game master accounts are the host's game
    /// accounts; a real install always has its own file.
    /// </summary>
    public static Func<HostSettings>? DefaultsWhenMissing { get; set; }

    /// <summary>
    /// The content of the settings file which this process last read or saved, for a restore over a damaged file.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns>The content, or <c>null</c> if this process never read the file.</returns>
    internal static string? GetLastRead(string settingsPath) => LastRead.GetValueOrDefault(Path.GetFullPath(settingsPath));

    /// <summary>
    /// Returns whether a content can be read as host settings: valid JSON with the right type for every setting.
    /// </summary>
    /// <param name="raw">The content.</param>
    /// <returns>Whether it can be read.</returns>
    internal static bool IsReadable(string raw)
    {
        try
        {
            return JsonSerializer.Deserialize<HostSettings>(raw.TrimStart('\uFEFF'), JsonOptions) is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns whether the settings file is there but can't be read, for the notices.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <param name="busyWait">How long to wait for a file which another program holds.</param>
    /// <returns><c>true</c> if the file is there and can't be read.</returns>
    public static bool IsUnreadable(string settingsPath, TimeSpan? busyWait = null) => Read(settingsPath, busyWait ?? BusyWait, out _, out _) == ReadResult.Unreadable;

    /// <summary>
    /// Throws when the settings file is there but can't be read. A program calls it before it starts, because ports,
    /// seasons and limits would all be wrong with default settings.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <param name="busyWait">How long to wait for a file which another program holds.</param>
    /// <exception cref="HostSettingsUnreadableException">The file can't be read.</exception>
    public static void ThrowIfUnreadable(string settingsPath, TimeSpan? busyWait = null)
    {
        if (Read(settingsPath, busyWait ?? BusyWait, out _, out var cause) == ReadResult.Unreadable)
        {
            throw new HostSettingsUnreadableException(cause);
        }
    }

    /// <summary>
    /// Throws when <paramref name="settings"/> can't be saved now: the file is there but can't be read, or the settings are
    /// a copy from memory or a stand-in from a time when it couldn't be read.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <param name="settings">The settings to save.</param>
    /// <exception cref="HostSettingsUnreadableException">Saving would lose settings of the host.</exception>
    public static void ThrowIfNotSavable(string settingsPath, HostSettings settings)
    {
        ThrowIfUnreadable(settingsPath, SaveBusyWait);
        if (settings.IsOldCopy || (settings.IsFromMissingFile && File.Exists(settingsPath)))
        {
            throw HostSettingsUnreadableException.ForOldCopy();
        }
    }

    /// <summary>
    /// Reads the file. One which another program holds, or which is just being written by an editor, gets a moment.
    /// </summary>
    private static ReadResult Read(string settingsPath, TimeSpan busyWait, out string raw, out Exception? cause)
    {
        raw = string.Empty;
        cause = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            if (!File.Exists(settingsPath))
            {
                return ReadResult.Missing;
            }

            TimeSpan wait;
            try
            {
                using var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                raw = reader.ReadToEnd();
                if (JsonSerializer.Deserialize<HostSettings>(raw, JsonOptions) is not null)
                {
                    LastRead[Path.GetFullPath(settingsPath)] = raw;
                    return ReadResult.Read;
                }

                cause = null;
                wait = DamagedWait;
            }
            catch (JsonException ex)
            {
                cause = ex;
                wait = DamagedWait;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                cause = ex;
                wait = busyWait;
            }

            if (watch.Elapsed >= wait)
            {
                return ReadResult.Unreadable;
            }

            System.Threading.Thread.Sleep(Math.Min(attempt * 10, 250));
        }
    }

    /// <summary>
    /// The settings this process last read, for a file which was taken away while HNMO runs. They may be saved as long as
    /// the file is missing; one which the host puts back counts more.
    /// </summary>
    private static HostSettings? LastReadOfMissingFile(string settingsPath, bool skipGrandfatherCheck)
    {
        if (!LastRead.TryGetValue(Path.GetFullPath(settingsPath), out var lastRead))
        {
            return null;
        }

        var settings = Parse(lastRead, settingsPath, out _, skipGrandfatherCheck);
        settings.IsFromMissingFile = true;
        return settings;
    }

    private static HostSettings? TryLoadFile(string settingsPath, out bool migrated, bool skipGrandfatherCheck = false)
    {
        migrated = false;
        return Read(settingsPath, BusyWait, out var raw, out _) == ReadResult.Read
            ? Parse(raw, settingsPath, out migrated, skipGrandfatherCheck)
            : null;
    }

    private static HostSettings Parse(string raw, string settingsPath, out bool migrated, bool skipGrandfatherCheck)
    {
        var loaded = JsonSerializer.Deserialize<HostSettings>(raw, JsonOptions)!;
        migrated = NormalizeLoadedSettings(loaded);
        loaded.IsSeasonNineDataMissing = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") == "0"; // the launcher tells its programs
        using var doc = JsonDocument.Parse(raw);
        if (skipGrandfatherCheck || GrandfatherSealStore.DisableForDemo)
        {
            ClearGrandfather(loaded);
        }
        else
        {
            ApplyGrandfatherAdmissionState(loaded, settingsPath, doc.RootElement);
        }

        return loaded;
    }

    /// <summary>
    /// Returns <c>true</c> when the existing settings file on disk still holds a legacy 1.0.7 configuration
    /// with <c>ArenaEnabled = true</c> while no other season (Season 6.3, Season 9, or Classic) is enabled, meaning <c>LoadOrMigrate</c>
    /// is holding Arena off in memory without silently rewriting the file on disk.
    /// </summary>
    /// <param name="settingsPath">Path to <c>hnmo-settings.json</c>.</param>
    /// <returns><c>true</c> if a pending auto-disable notice should be shown in the UI.</returns>
    public static bool HasPendingArenaAutoDisableNotice(string? settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath) || !File.Exists(settingsPath))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var raw = JsonSerializer.Deserialize<HostSettings>(stream, JsonOptions);
            return raw is not null && raw.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(raw);
        }
        catch
        {
            return false;
        }
    }

    private static bool NormalizeLoadedSettings(HostSettings? settings)
    {
        if (settings is null)
        {
            return false;
        }

        StripSecretExtensionKeys(settings);

        // Legacy 1.0.7 configs could persist ArenaEnabled=true without any other season (Season 6.3, Season 9, or Classic) enabled.
        if (settings.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(settings))
        {
            settings.ArenaEnabled = false;
            settings.ArenaAutoDisabledOnLoad = true;
            return true;
        }

        return false;
    }

    private static void StripSecretExtensionKeys(HostSettings settings)
    {
        if (settings.ExtensionData is null || settings.ExtensionData.Count == 0)
        {
            return;
        }

        foreach (var key in settings.ExtensionData.Keys.ToArray())
        {
            if (key.Equals("tunnelToken", StringComparison.OrdinalIgnoreCase)
                || key.Equals("tunnel_token", StringComparison.OrdinalIgnoreCase)
                || key.Equals("cloudflaredToken", StringComparison.OrdinalIgnoreCase)
                || key.Equals("cloudflared_token", StringComparison.OrdinalIgnoreCase)
                || key.Equals("TUNNEL_TOKEN", StringComparison.OrdinalIgnoreCase)
                || key.Equals("r2SecretAccessKey", StringComparison.OrdinalIgnoreCase)
                || key.Equals("r2_secret_access_key", StringComparison.OrdinalIgnoreCase)
                || key.Equals("cloudflareR2SecretAccessKey", StringComparison.OrdinalIgnoreCase)
                || key.Equals("r2SecretKey", StringComparison.OrdinalIgnoreCase))
            {
                settings.ExtensionData.Remove(key);
            }
        }
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> from <paramref name="settingsPath"/>, migrating from legacy
    /// <c>appsettings.json</c> and <c>ConnectionSettings.xml</c> on first run.
    /// </summary>
    /// <param name="settingsPath">The target <c>save/hnmo-settings.json</c> path.</param>
    /// <param name="webAppSettingsPath">Optional path to <c>web/appsettings.json</c>.</param>
    /// <param name="connectionSettingsXmlPath">Optional path to <c>server/ConnectionSettings.xml</c>.</param>
    /// <param name="busyWait">How long to wait for a file which another program holds.</param>
    /// <returns>The loaded or migrated <see cref="HostSettings"/>.</returns>
    /// <exception cref="HostSettingsUnreadableException">The file is there, but it can't be read. It is never written over.</exception>
    public static HostSettings LoadOrMigrate(
        string settingsPath,
        string? webAppSettingsPath = null,
        string? connectionSettingsXmlPath = null,
        TimeSpan? busyWait = null)
    {
        switch (Read(settingsPath, busyWait ?? BusyWait, out var raw, out var cause))
        {
            case ReadResult.Read:
                // N4: Never silently rewrite the host's existing file on load; legacy 1.0.7 ArenaEnabled
                // normalization is kept in memory and surfaced in the UI until the host saves explicitly.
                return Parse(raw, settingsPath, out _, skipGrandfatherCheck: false);
            case ReadResult.Unreadable:
                throw new HostSettingsUnreadableException(cause);
        }

        // Taken away while HNMO runs, for example a damaged file which the host renamed: HNMO goes on with what it last
        // read. Nothing is written, so a host who wants a new file gets one at the next start.
        if (LastReadOfMissingFile(settingsPath, skipGrandfatherCheck: false) is { } lastRead)
        {
            return lastRead;
        }

        // The first file starts from the demo's defaults when there are any, so writing it doesn't drop them.
        var settings = DefaultsWhenMissing?.Invoke() ?? new HostSettings();
        if (!string.IsNullOrWhiteSpace(webAppSettingsPath) && File.Exists(webAppSettingsPath))
        {
            MigrateFromWebAppSettings(settings, webAppSettingsPath);
        }

        if (!string.IsNullOrWhiteSpace(connectionSettingsXmlPath) && File.Exists(connectionSettingsXmlPath))
        {
            MigrateFromConnectionSettingsXml(settings, connectionSettingsXmlPath);
        }

        try
        {
            Write(settingsPath, settings, replace: false);
            return settings;
        }
        catch (IOException) when (File.Exists(settingsPath))
        {
            // Another program made the file, or the host put it back, since the look: that one counts.
            return LoadOrMigrate(settingsPath, webAppSettingsPath, connectionSettingsXmlPath, busyWait);
        }
    }

    /// <summary>
    /// Writes what this process last read back when the file was taken away. The launcher calls it before it starts a game
    /// server: a new program would take the missing file for a first start and write default settings for all of HNMO.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns><c>true</c> if the file was written.</returns>
    public static bool PutBackIfMissing(string settingsPath)
    {
        var fullPath = Path.GetFullPath(settingsPath);
        if (File.Exists(fullPath) || !LastRead.TryGetValue(fullPath, out var lastRead))
        {
            return false;
        }

        try
        {
            WriteText(fullPath, lastRead, replace: false);
            return true;
        }
        catch (IOException) when (File.Exists(fullPath))
        {
            // The host put it back at the same moment.
            return false;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="settingsPath"/> exists, parses as a JSON object, and explicitly
    /// contains a property named <paramref name="propertyName"/> (case-insensitive).
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <param name="propertyName">The JSON property name to check.</param>
    /// <returns><see langword="true"/> if the property is explicitly present; otherwise <see langword="false"/>.</returns>
    public static bool FileHasProperty(string settingsPath, string propertyName)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return false;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Loads the settings to change something in them and save them at once. It waits as long as a save for a file which
    /// another program holds, so that a short lock doesn't make the save impossible.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="HostSettingsUnreadableException">The file can't be read.</exception>
    public static HostSettings LoadToSave(string settingsPath) => LoadOrMigrate(settingsPath, busyWait: SaveBusyWait);

    /// <summary>
    /// Saves <paramref name="settings"/> atomically to <paramref name="settingsPath"/>. A file which is there but can't be
    /// read is never written over: it may hold all settings of the host.
    /// </summary>
    /// <param name="settingsPath">The destination file path.</param>
    /// <param name="settings">The settings to write.</param>
    /// <exception cref="HostSettingsUnreadableException">Saving would lose settings of the host.</exception>
    public static void Save(string settingsPath, HostSettings settings) => Write(settingsPath, settings, replace: true);

    /// <summary>
    /// Returns whether the settings file holds the amount of the welcome coins, which it doesn't before 1.0.8 saved it.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns><c>true</c> if the file can be read and holds the amount.</returns>
    public static bool HoldsWelcomeCoins(string settingsPath)
    {
        if (Read(settingsPath, BusyWait, out var raw, out _) != ReadResult.Read)
        {
            return false;
        }

        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.EnumerateObject().Any(value => value.Name.Equals(nameof(HostSettings.WelcomeCoins), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Writes the amount and coin type of the welcome coins into the settings file and leaves everything else in it as it is.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="coinType">The coin type.</param>
    /// <exception cref="HostSettingsUnreadableException">The file can't be read.</exception>
    internal static void SetWelcomeCoins(string settingsPath, int amount, string coinType)
    {
        lock (JsonOptions)
        {
            if (Read(settingsPath, SaveBusyWait, out var raw, out var cause) != ReadResult.Read)
            {
                throw new HostSettingsUnreadableException(cause);
            }

            var settings = System.Text.Json.Nodes.JsonNode.Parse(raw)!.AsObject();
            settings[nameof(HostSettings.WelcomeCoins)] = amount;
            settings[nameof(HostSettings.WelcomeCoinType)] = coinType;
            WriteText(Path.GetFullPath(settingsPath), settings.ToJsonString(JsonOptions), replace: true);
        }
    }

    private static void Write(string settingsPath, HostSettings settings, bool replace)
    {
        var fullPath = Path.GetFullPath(settingsPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        lock (JsonOptions)
        {
            ThrowIfNotSavable(fullPath, settings);
            var dir = Path.GetDirectoryName(fullPath);
            StripSecretExtensionKeys(settings);
            PrepareGrandfatherFieldsForSave(dir, settings);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            if (!settings.IsFromMissingFile)
            {
                WriteText(fullPath, json, replace);
                return;
            }

            try
            {
                WriteText(fullPath, json, replace: false);
                settings.IsFromMissingFile = false;
            }
            catch (IOException) when (File.Exists(fullPath))
            {
                throw HostSettingsUnreadableException.ForOldCopy();
            }
        }
    }

    private static void WriteText(string fullPath, string json, bool replace)
    {
        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = OwnerOnlyFilePermissions.CreateOwnerOnlyFile(tempPath))
            {
                fs.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                fs.Flush(flushToDisk: true);
            }

            for (var attempt = 0; attempt < 12; attempt++)
            {
                try
                {
                    File.Move(tempPath, fullPath, overwrite: replace);
                    OwnerOnlyFilePermissions.RestrictFile(fullPath);
                    LastRead[fullPath] = json;
                    System.Threading.Interlocked.Increment(ref _saveSequence);
                    break;
                }
                catch (Exception ex) when (attempt < 11 && (replace || !File.Exists(fullPath)) && ex is IOException or UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep((attempt + 1) * 10);
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void MigrateFromWebAppSettings(HostSettings settings, string webAppSettingsPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(webAppSettingsPath));
            var root = doc.RootElement;

            if (root.TryGetProperty("Urls", out var urls) && urls.GetString() is { } urlsStr && !string.IsNullOrWhiteSpace(urlsStr))
            {
                settings.WebUrls = urlsStr;
                var firstUrl = urlsStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                if (firstUrl is not null && Uri.TryCreate(firstUrl.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var webUri))
                {
                    settings.WebPort = webUri.Port;
                }
            }

            if (root.TryGetProperty("HNMO", out var hnmo))
            {
                if (hnmo.TryGetProperty("WebRoot", out var v) && v.GetString() is { } s)
                {
                    settings.WebRoot = s;
                }

                if (hnmo.TryGetProperty("DataPath", out v) && v.GetString() is { } d)
                {
                    settings.DataPath = d;
                }

                if (hnmo.TryGetProperty("VendorPath", out v) && v.GetString() is { } vp)
                {
                    settings.VendorPath = vp;
                }
            }

            if (root.TryGetProperty("Relay", out var relay))
            {
                if (relay.TryGetProperty("AllowedHosts", out var hosts) && hosts.ValueKind == JsonValueKind.Array)
                {
                    var list = hosts.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToArray();
                    if (list.Length > 0)
                    {
                        settings.RelayAllowedHosts = list;
                    }
                }

                if (relay.TryGetProperty("AllowLoopback", out var allow) && allow.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    settings.RelayAllowLoopback = allow.GetBoolean();
                }

                if (relay.TryGetProperty("ConnectTimeoutSeconds", out var timeout) && timeout.TryGetInt32(out var t))
                {
                    settings.RelayConnectTimeoutSeconds = t;
                }
            }

            if (root.TryGetProperty("Launcher", out var launcher))
            {
                if (launcher.TryGetProperty("Enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    settings.LauncherEnabled = en.GetBoolean();
                }

                if (launcher.TryGetProperty("PostgresPath", out var v) && v.GetString() is { } pg)
                {
                    settings.PostgresPath = pg;
                }

                if (launcher.TryGetProperty("SavePath", out v) && v.GetString() is { } sp)
                {
                    settings.SavePath = sp;
                }

                if (launcher.TryGetProperty("DatabasePort", out v) && v.TryGetInt32(out var dbPort))
                {
                    settings.DatabasePort = dbPort;
                }

                if (launcher.TryGetProperty("DatabasePassword", out v) && v.GetString() is { } dbPw)
                {
                    settings.DatabasePassword = dbPw;
                }

                if (launcher.TryGetProperty("ServerPath", out v) && v.GetString() is { } srv)
                {
                    settings.ServerPath = srv;
                }

                if (launcher.TryGetProperty("ServerProgram", out v) && v.GetString() is { } srvProg)
                {
                    settings.ServerProgram = srvProg;
                }

                if (launcher.TryGetProperty("AdminUrl", out v) && v.GetString() is { } adminUrl)
                {
                    if (Uri.TryCreate(adminUrl, UriKind.Absolute, out var adminUri))
                    {
                        settings.AdminPort = adminUri.Port;
                    }
                }

                if (launcher.TryGetProperty("ConnectServerPort", out v) && v.TryGetInt32(out var csPort))
                {
                    settings.ConnectServerPort = csPort;
                }

                if (launcher.TryGetProperty("OpenBrowserUrl", out v) && v.GetString() is { } openUrl)
                {
                    settings.OpenBrowserUrl = openUrl;
                    if (Uri.TryCreate(openUrl, UriKind.Absolute, out var openUri))
                    {
                        settings.PublicAddress = openUri.Host;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Keep defaults if legacy appsettings.json is malformed.
        }
    }

    private static void MigrateFromConnectionSettingsXml(HostSettings settings, string connectionSettingsXmlPath)
    {
        try
        {
            var doc = XDocument.Load(connectionSettingsXmlPath);
            var connStr = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "ConnectionString")
                ?.Value;
            if (string.IsNullOrWhiteSpace(connStr))
            {
                return;
            }

            foreach (var part in connStr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var key = part[..eq].Trim();
                var val = part[(eq + 1)..].Trim();
                if (key.Equals("Server", StringComparison.OrdinalIgnoreCase) || key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                {
                    settings.DatabaseHost = val;
                }
                else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out var port))
                {
                    settings.DatabasePort = port;
                }
                else if (key.Equals("Database", StringComparison.OrdinalIgnoreCase))
                {
                    settings.DatabaseName = val;
                }
                else if (key.Equals("User Id", StringComparison.OrdinalIgnoreCase) || key.Equals("Username", StringComparison.OrdinalIgnoreCase))
                {
                    settings.DatabaseUser = val;
                }
                else if (key.Equals("Password", StringComparison.OrdinalIgnoreCase))
                {
                    settings.DatabasePassword = val;
                }
            }
        }
        catch
        {
            // Keep defaults if legacy ConnectionSettings.xml cannot be parsed.
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="settings"/> carries a cryptographically verified
    /// pre-1.0.8 grandfathered entitlement for <paramref name="targetSeason"/>, or for all currently enabled playable
    /// seasons when no season is given. A season which is on but wasn't there before 1.0.8 stays off itself and never
    /// keeps an old one from running. Unverified/tampered JSON flags always return <see langword="false"/>.
    /// </summary>
    /// <param name="settings">Loaded or proposed host settings.</param>
    /// <param name="targetSeason">Optional canonical season key being started/checked.</param>
    /// <returns><see langword="true"/> when verified grandfathered entitlement admits the operation.</returns>
    public static bool IsGrandfatheredAllowedFor(HostSettings? settings, string? targetSeason = null)
    {
        if (settings is null
            || !settings.GrandfatheredMultiSeason
            || settings.VerifiedGrandfatheredSeasons is not { Count: > 1 } verified)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(targetSeason))
        {
            return verified.Contains(targetSeason);
        }

        return HnmoSeasonInstance.EnabledPlayableSeasons(settings).All(verified.Contains);
    }

    /// <summary>
    /// Gets or sets how the settings learn whether a save folder has a verified Hub link. The launcher and the server
    /// programs set it at their start; the check itself is in another library.
    /// </summary>
    public static Func<string, bool>? HubLinkReader { get; set; }

    /// <summary>Gets or sets a value indicating whether this is a server program, which follows <see cref="PrimarySeasonFile"/>.</summary>
    public static bool FollowsLauncher { get; set; }

    private static void ApplyGrandfatherAdmissionState(HostSettings loaded, string settingsPath, JsonElement root)
    {
        _ = root;
        var dir = Path.GetDirectoryName(Path.GetFullPath(settingsPath));
        if (string.IsNullOrWhiteSpace(dir))
        {
            ClearGrandfather(loaded);
            return;
        }

        var verifiedSeasons = GrandfatherSealStore.EvaluateOrRecordFirstStart(dir);
        loaded.OnlyOldSeason = GrandfatherSealStore.GetOnlyOldSeason(dir);
        loaded.HubLinkCheck = HubLinkReader is { } reader ? () => reader(dir) : null;
        loaded.LaunchedPrimaryCheck = FollowsLauncher ? () => PrimarySeasonFile.Read(dir)?.Season : null;
        if (verifiedSeasons.Length > 1 && !HostRulesNotice.IsOver(dir, DateTime.UtcNow))
        {
            loaded.GrandfatheredMultiSeason = true;
            loaded.GrandfatheredVersion = CurrentGrandfatherSchemaVersion;
            loaded.GrandfatheredSeasons = verifiedSeasons;
            loaded.VerifiedGrandfatheredSeasons = new HashSet<string>(verifiedSeasons, StringComparer.OrdinalIgnoreCase);
            return;
        }

        ClearGrandfather(loaded);
    }

    private static void PrepareGrandfatherFieldsForSave(string? directory, HostSettings settings)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            ClearGrandfather(settings);
            return;
        }

        var verifiedSeasons = GrandfatherSealStore.EvaluateOrRecordFirstStart(directory);
        if (verifiedSeasons.Length <= 1 || !settings.GrandfatheredMultiSeason || HostRulesNotice.IsOver(directory, DateTime.UtcNow))
        {
            ClearGrandfather(settings);
            return;
        }

        settings.GrandfatheredMultiSeason = true;
        settings.GrandfatheredVersion = CurrentGrandfatherSchemaVersion;
        settings.GrandfatheredSeasons = verifiedSeasons;
        settings.VerifiedGrandfatheredSeasons = new HashSet<string>(verifiedSeasons, StringComparer.OrdinalIgnoreCase);
    }

    private static void ClearGrandfather(HostSettings settings)
    {
        settings.GrandfatheredMultiSeason = false;
        settings.GrandfatheredVersion = 0;
        settings.GrandfatheredSeasons = null;
        settings.GrandfatheredSignature = null;
        settings.VerifiedGrandfatheredSeasons = null;
    }

    private static void StampInMemory(HostSettings settings, byte[] key, string[] canonicalSeasons)
    {
        settings.GrandfatheredMultiSeason = true;
        settings.GrandfatheredVersion = CurrentGrandfatherSchemaVersion;
        settings.GrandfatheredSeasons = canonicalSeasons;
        settings.GrandfatheredSignature = ComputeHmacHex(key, GrandfatherHmacDomain, CurrentGrandfatherSchemaVersion, canonicalSeasons);
        settings.VerifiedGrandfatheredSeasons = new HashSet<string>(canonicalSeasons, StringComparer.OrdinalIgnoreCase);
    }

    private static bool VerifyEmbeddedSignature(HostSettings settings, byte[] key, string[] sealedSeasons)
    {
        if (!settings.GrandfatheredMultiSeason
            || settings.GrandfatheredVersion != CurrentGrandfatherSchemaVersion
            || settings.GrandfatheredSeasons is null)
        {
            return false;
        }

        var candidate = NormalizeCanonicalSeasons(settings.GrandfatheredSeasons);
        if (candidate.Length <= 1 || !candidate.All(s => sealedSeasons.Contains(s, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        var expected = ComputeHmacHex(key, GrandfatherHmacDomain, settings.GrandfatheredVersion, candidate);
        return ConstantTimeEqualsHex(settings.GrandfatheredSignature, expected);
    }

    private static string[] NormalizeCanonicalSeasons(IEnumerable<string>? seasons)
    {
        if (seasons is null)
        {
            return [];
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in seasons)
        {
            if (HnmoSeasonInstance.TryParse(raw, out var canonical))
            {
                set.Add(canonical);
            }
        }

        return set.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ComputeHmacHex(byte[] key, string domain, int version, IReadOnlyList<string> canonicalSeasons)
    {
        var payload = $"{domain}|{version.ToString(CultureInfo.InvariantCulture)}|{string.Join(",", canonicalSeasons)}";
        var mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(mac).ToLowerInvariant();
    }

    private static bool ConstantTimeEqualsHex(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }

        var bytesA = Encoding.ASCII.GetBytes(a.Trim().ToLowerInvariant());
        var bytesB = Encoding.ASCII.GetBytes(b.Trim().ToLowerInvariant());
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }

    private static bool HasPropertyIgnoreCase(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static byte[]? LoadOrCreateSealKey(string directory, bool createIfMissing)
    {
        var keyPath = Path.Combine(directory, GrandfatherSealKeyFileName);
        try
        {
            if (File.Exists(keyPath))
            {
                var hex = File.ReadAllText(keyPath).Trim();
                var decoded = Convert.FromHexString(hex);
                return decoded.Length == 32 ? decoded : null;
            }

            if (!createIfMissing)
            {
                return null;
            }

            Directory.CreateDirectory(directory);
            var generated = RandomNumberGenerator.GetBytes(32);
            try
            {
                using (var fs = OwnerOnlyFilePermissions.CreateOwnerOnlyFile(keyPath))
                {
                    var ascii = Encoding.ASCII.GetBytes(Convert.ToHexString(generated).ToLowerInvariant());
                    fs.Write(ascii, 0, ascii.Length);
                    fs.Flush(flushToDisk: true);
                }

                return generated;
            }
            catch (IOException) when (File.Exists(keyPath))
            {
                var decoded = Convert.FromHexString(File.ReadAllText(keyPath).Trim());
                return decoded.Length == 32 ? decoded : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    private static bool TryReadVerifiedSeal(string directory, out string[]? sealedSeasons)
    {
        var sealPath = Path.Combine(directory, AdmissionSealFileName);
        if (!File.Exists(sealPath))
        {
            sealedSeasons = null;
            return false;
        }

        try
        {
            var key = LoadOrCreateSealKey(directory, createIfMissing: false);
            if (key is null)
            {
                sealedSeasons = null;
                return true;
            }

            var doc = JsonSerializer.Deserialize<AdmissionSealDocument>(File.ReadAllText(sealPath), JsonOptions);
            if (doc is null || doc.Version != CurrentGrandfatherSchemaVersion)
            {
                sealedSeasons = null;
                return true;
            }

            var normalized = NormalizeCanonicalSeasons(doc.Seasons);
            var expected = ComputeHmacHex(key, AdmissionSealHmacDomain, doc.Version, normalized);
            if (!ConstantTimeEqualsHex(doc.Hmac, expected))
            {
                sealedSeasons = null;
                return true;
            }

            sealedSeasons = normalized;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            sealedSeasons = null;
            return true;
        }
    }

    private static bool TryWriteVerifiedSeal(string directory, string[] canonicalSeasons, out byte[] key)
    {
        var loadedKey = LoadOrCreateSealKey(directory, createIfMissing: true);
        if (loadedKey is null)
        {
            key = [];
            return false;
        }

        key = loadedKey;
        var sealPath = Path.Combine(directory, AdmissionSealFileName);
        if (File.Exists(sealPath))
        {
            return true;
        }

        var normalized = NormalizeCanonicalSeasons(canonicalSeasons);
        var seal = new AdmissionSealDocument
        {
            Version = CurrentGrandfatherSchemaVersion,
            Seasons = normalized,
            Hmac = ComputeHmacHex(loadedKey, AdmissionSealHmacDomain, CurrentGrandfatherSchemaVersion, normalized),
        };
        var tmp = $"{sealPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = OwnerOnlyFilePermissions.CreateOwnerOnlyFile(tmp))
            {
                using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true))
                {
                    writer.Write(JsonSerializer.Serialize(seal, JsonOptions));
                    writer.Flush();
                }

                fs.Flush(flushToDisk: true);
            }

            File.Move(tmp, sealPath, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return File.Exists(sealPath);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
