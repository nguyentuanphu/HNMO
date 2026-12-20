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

        return Path.GetFullPath(Path.Combine(baseDirectory, "save", FileName));
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> if the file already exists; otherwise returns <c>null</c>.
    /// </summary>
    /// <param name="settingsPath">The path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The loaded settings or <c>null</c>.</returns>
    public static HostSettings? TryLoad(string settingsPath)
    {
        if (!File.Exists(settingsPath))
        {
            return DefaultsWhenMissing?.Invoke();
        }

        return TryLoadFile(settingsPath, out _);
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> from <paramref name="settingsPath"/>, returning a new instance only when the
    /// file does not exist yet and throwing <see cref="InvalidDataException"/> if an existing file cannot be read.
    /// </summary>
    /// <param name="settingsPath">The settings file path.</param>
    /// <returns>The loaded or newly created settings.</returns>
    public static HostSettings LoadOrCreateStrict(string settingsPath)
    {
        var loaded = TryLoad(settingsPath);
        if (loaded is not null)
        {
            return loaded;
        }

        if (File.Exists(settingsPath))
        {
            throw new InvalidDataException($"Host settings at {settingsPath} could not be read; refusing to fall back to defaults.");
        }

        return new HostSettings();
    }

    /// <summary>
    /// Gets or sets the settings <see cref="TryLoad"/> returns when there is no settings file. Only the in-memory demo
    /// (<c>-demo</c>, whose data is gone when it stops) sets it, so its seeded game master accounts are the host's game
    /// accounts; a real install always has its own file.
    /// </summary>
    public static Func<HostSettings>? DefaultsWhenMissing { get; set; }

    private static HostSettings? TryLoadFile(string settingsPath, out bool migrated)
    {
        migrated = false;
        if (!File.Exists(settingsPath))
        {
            return null;
        }

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var raw = reader.ReadToEnd();
                var loaded = JsonSerializer.Deserialize<HostSettings>(raw, JsonOptions);
                if (loaded is null)
                {
                    return null;
                }

                migrated = NormalizeLoadedSettings(loaded);
                using var doc = JsonDocument.Parse(raw);
                ApplyGrandfatherAdmissionState(loaded, settingsPath, doc.RootElement);
                return loaded;
            }
            catch (Exception ex) when (attempt < 4 && ex is IOException or UnauthorizedAccessException)
            {
                System.Threading.Thread.Sleep((attempt + 1) * 10);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns <c>true</c> when the existing settings file on disk still holds a legacy 1.0.7 configuration
    /// with <c>ArenaEnabled = true</c> while Season 6.3 or Season 9 is disabled, meaning <c>LoadOrMigrate</c>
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
            return raw is not null && raw.ArenaEnabled && (!raw.SeasonSixEnabled || !raw.SeasonNineEnabled);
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

        // Legacy 1.0.7 configs could persist ArenaEnabled=true before SeasonSixEnabled/SeasonNineEnabled existed or were enabled.
        if (settings.ArenaEnabled && (!settings.SeasonSixEnabled || !settings.SeasonNineEnabled))
        {
            settings.ArenaEnabled = false;
            settings.ArenaAutoDisabledOnLoad = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Loads <see cref="HostSettings"/> from <paramref name="settingsPath"/>, migrating from legacy
    /// <c>appsettings.json</c> and <c>ConnectionSettings.xml</c> on first run.
    /// </summary>
    /// <param name="settingsPath">The target <c>save/hnmo-settings.json</c> path.</param>
    /// <param name="webAppSettingsPath">Optional path to <c>web/appsettings.json</c>.</param>
    /// <param name="connectionSettingsXmlPath">Optional path to <c>server/ConnectionSettings.xml</c>.</param>
    /// <returns>The loaded or migrated <see cref="HostSettings"/>.</returns>
    public static HostSettings LoadOrMigrate(
        string settingsPath,
        string? webAppSettingsPath = null,
        string? connectionSettingsXmlPath = null)
    {
        var existing = TryLoadFile(settingsPath, out _);
        if (existing is not null)
        {
            // N4: Never silently rewrite the host's existing file on load; legacy 1.0.7 ArenaEnabled
            // normalization is kept in memory and surfaced in the UI until the host saves explicitly.
            return existing;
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

        Save(settingsPath, settings);
        return settings;
    }

    /// <summary>
    /// Saves <paramref name="settings"/> atomically to <paramref name="settingsPath"/>.
    /// </summary>
    /// <param name="settingsPath">The destination file path.</param>
    /// <param name="settings">The settings to write.</param>
    public static void Save(string settingsPath, HostSettings settings)
    {
        var fullPath = Path.GetFullPath(settingsPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        lock (JsonOptions)
        {
            var dir = Path.GetDirectoryName(fullPath);
            PrepareGrandfatherFieldsForSave(dir, settings);
            var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(settings, JsonOptions);
                using (var fs = OwnerOnlyFilePermissions.CreateOwnerOnlyFile(tempPath))
                {
                    using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true))
                    {
                        writer.Write(json);
                        writer.Flush();
                    }

                    fs.Flush(flushToDisk: true);
                }

                for (var attempt = 0; attempt < 12; attempt++)
                {
                    try
                    {
                        File.Move(tempPath, fullPath, overwrite: true);
                        OwnerOnlyFilePermissions.RestrictFile(fullPath);
                        break;
                    }
                    catch (Exception ex) when (attempt < 11 && ex is IOException or UnauthorizedAccessException)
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
    /// pre-1.0.8 grandfathered entitlement permitting all currently enabled playable seasons (and optional
    /// <paramref name="targetSeason"/>). Unverified/tampered JSON flags always return <see langword="false"/>.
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

        if (!string.IsNullOrWhiteSpace(targetSeason) && !verified.Contains(targetSeason))
        {
            return false;
        }

        return HnmoSeasonInstance.EnabledPlayableSeasons(settings).All(verified.Contains);
    }

    private static void ApplyGrandfatherAdmissionState(HostSettings loaded, string settingsPath, JsonElement root)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(settingsPath));
        if (string.IsNullOrWhiteSpace(dir))
        {
            ClearGrandfather(loaded);
            return;
        }

        var sealExists = TryReadVerifiedSeal(dir, out var sealedSeasons);
        if (sealExists)
        {
            if (sealedSeasons is null || sealedSeasons.Length <= 1)
            {
                ClearGrandfather(loaded);
                return;
            }

            var key = LoadOrCreateSealKey(dir, createIfMissing: false);
            if (key is null)
            {
                ClearGrandfather(loaded);
                return;
            }

            var hasAnyGrandfatherProp = HasPropertyIgnoreCase(root, "grandfatheredMultiSeason")
                || HasPropertyIgnoreCase(root, "grandfatheredVersion")
                || HasPropertyIgnoreCase(root, "grandfatheredSeasons")
                || HasPropertyIgnoreCase(root, "grandfatheredSignature");
            if (!hasAnyGrandfatherProp
                && !HasPropertyIgnoreCase(root, "seasonSixEnabled")
                && !HasPropertyIgnoreCase(root, "classicEnabled"))
            {
                StampInMemory(loaded, key, sealedSeasons);
                return;
            }

            if (VerifyEmbeddedSignature(loaded, key, sealedSeasons))
            {
                loaded.GrandfatheredMultiSeason = true;
                loaded.GrandfatheredVersion = CurrentGrandfatherSchemaVersion;
                loaded.GrandfatheredSeasons = sealedSeasons;
                loaded.VerifiedGrandfatheredSeasons = new HashSet<string>(sealedSeasons, StringComparer.OrdinalIgnoreCase);
                return;
            }

            ClearGrandfather(loaded);
            return;
        }

        var genuinePre108Shape = root.ValueKind == JsonValueKind.Object
            && !HasPropertyIgnoreCase(root, "grandfatheredMultiSeason")
            && !HasPropertyIgnoreCase(root, "grandfatheredVersion")
            && !HasPropertyIgnoreCase(root, "grandfatheredSeasons")
            && !HasPropertyIgnoreCase(root, "grandfatheredSignature")
            && !HasPropertyIgnoreCase(root, "seasonSixEnabled")
            && !HasPropertyIgnoreCase(root, "classicEnabled");
        var candidate = NormalizeCanonicalSeasons(HnmoSeasonInstance.EnabledPlayableSeasons(loaded));
        if (genuinePre108Shape
            && candidate.Length > 1
            && candidate.All(static s => s is HnmoSeasonInstance.SeasonSix or HnmoSeasonInstance.SeasonNine or HnmoSeasonInstance.Arena))
        {
            if (TryWriteVerifiedSeal(dir, candidate, out var key))
            {
                StampInMemory(loaded, key, candidate);
                return;
            }
        }
        else
        {
            _ = TryWriteVerifiedSeal(dir, [], out _);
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

        var sealExists = TryReadVerifiedSeal(directory, out var sealedSeasons);
        if (!sealExists)
        {
            _ = TryWriteVerifiedSeal(directory, [], out _);
            ClearGrandfather(settings);
            return;
        }

        if (sealedSeasons is null || sealedSeasons.Length <= 1 || !settings.GrandfatheredMultiSeason)
        {
            ClearGrandfather(settings);
            return;
        }

        var key = LoadOrCreateSealKey(directory, createIfMissing: false);
        if (key is null)
        {
            ClearGrandfather(settings);
            return;
        }

        if (settings.VerifiedGrandfatheredSeasons is { Count: > 1 } verified
            && verified.All(sealedSeasons.Contains)
            && sealedSeasons.All(verified.Contains))
        {
            StampInMemory(settings, key, sealedSeasons);
            return;
        }

        if (VerifyEmbeddedSignature(settings, key, sealedSeasons))
        {
            StampInMemory(settings, key, sealedSeasons);
            return;
        }

        ClearGrandfather(settings);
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
