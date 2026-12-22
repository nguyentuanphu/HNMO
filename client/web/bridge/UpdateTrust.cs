// The trust rules of HNMO updates (release signing, i172): which keys may sign an update manifest, how a signed manifest
// and its detached signature (manifest.json.sig, written by tools/package-signing.py) are checked, and which file paths
// an update may name. The update manifest is checked on its exact bytes; the updater keeps those bytes and the signature
// and installs them unchanged (a signed manifest is never rebuilt from a reduced object).
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;

/// <summary>The keys that may sign HNMO update manifests, and the ones withdrawn.</summary>
internal sealed class UpdateTrust
{
    private static readonly Lazy<UpdateTrust> EmbeddedTrust = new(LoadEmbedded);

    /// <summary>Initializes a new instance of the <see cref="UpdateTrust"/> class.</summary>
    /// <param name="publicKeysPem">The trusted Ed25519 public keys (PEM).</param>
    /// <param name="revokedKeyIds">The ids of withdrawn keys (never trusted, even when listed above).</param>
    public UpdateTrust(IEnumerable<byte[]> publicKeysPem, IEnumerable<string>? revokedKeyIds = null)
    {
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pem in publicKeysPem)
        {
            if (KeyIdOf(pem) is { } id)
            {
                keys[id] = pem;
            }
        }

        this.Keys = keys;
        this.Revoked = new HashSet<string>(revokedKeyIds ?? [], StringComparer.Ordinal);
    }

    /// <summary>Gets the trust built into this program: the package signing key (integrity-pub.pem) and the rotation keys.</summary>
    public static UpdateTrust Embedded => EmbeddedTrust.Value;

    /// <summary>Gets the trusted keys by key id.</summary>
    public IReadOnlyDictionary<string, byte[]> Keys { get; }

    /// <summary>Gets the withdrawn key ids.</summary>
    public IReadOnlySet<string> Revoked { get; }

    /// <summary>The id of a public key: the first 16 hex digits of the SHA-256 of its DER bytes (as package-signing.py).</summary>
    /// <param name="publicKeyPem">The key (PEM).</param>
    /// <returns>The id, or <c>null</c> for text that isn't a PEM key.</returns>
    public static string? KeyIdOf(byte[] publicKeyPem)
    {
        try
        {
            var body = string.Concat(Encoding.ASCII.GetString(publicKeyPem)
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
            return Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(body))).ToLowerInvariant()[..16];
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Checks a detached signature file (manifest.json.sig) over the exact manifest bytes.</summary>
    /// <param name="manifest">The manifest bytes as received.</param>
    /// <param name="signatureFile">The signature file bytes, or <c>null</c>.</param>
    /// <returns><c>null</c> when valid, else why not.</returns>
    public string? CheckSignature(byte[] manifest, byte[]? signatureFile)
    {
        if (signatureFile is null || signatureFile.Length == 0)
        {
            return "the update manifest has no signature";
        }

        string? keyId;
        byte[] signature;
        try
        {
            using var doc = JsonDocument.Parse(signatureFile);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != 1
                || !root.TryGetProperty("algorithm", out var alg) || alg.GetString() != "Ed25519"
                || !root.TryGetProperty("keyId", out var kid) || kid.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("signature", out var sig) || sig.ValueKind != JsonValueKind.String)
            {
                return "the signature file has an unknown format";
            }

            keyId = kid.GetString();
            signature = Convert.FromBase64String(sig.GetString()!);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return "the signature file can't be read";
        }

        if (signature.Length != 64 || keyId is not { Length: 16 })
        {
            return "the signature file has an unknown format";
        }

        if (this.Revoked.Contains(keyId))
        {
            return $"the update is signed with a withdrawn key ({keyId})";
        }

        if (!this.Keys.TryGetValue(keyId, out var pem))
        {
            return $"the update is signed with an unknown key ({keyId})";
        }

        return HNMO.Security.Core.Ed25519Verifier.VerifyPem(manifest, signature, pem)
            && IntegrityVerifier.VerifySignature(manifest, signature, pem)
            ? null
            : "the update manifest's signature is invalid (the manifest was changed)";
    }

    private static UpdateTrust LoadEmbedded()
    {
        var keys = new List<byte[]>();
        if (IntegrityVerifier.LoadEmbeddedPublicKeyPem() is { } main)
        {
            keys.Add(main);
        }

        var revoked = new List<string>();
        var assembly = typeof(UpdateTrust).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("update-keys/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            if (name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase))
            {
                keys.Add(memory.ToArray());
            }
            else if (name.EndsWith("revoked.txt", StringComparison.OrdinalIgnoreCase))
            {
                revoked.AddRange(Encoding.UTF8.GetString(memory.ToArray()).Split('\n')
                    .Select(l => l.Split('#')[0].Trim().ToLowerInvariant())
                    .Where(l => l.Length == 16));
            }
        }

        return new UpdateTrust(keys, revoked);
    }
}

/// <summary>A parsed update manifest (manifest.json), with its exact bytes.</summary>
/// <param name="Bytes">The exact bytes.</param>
/// <param name="Version">The release version.</param>
/// <param name="Build">The build stamp.</param>
/// <param name="Files">Every file of the release.</param>
/// <param name="BuildMetadata">The buildMetadata object (raw JSON), if any.</param>
/// <param name="Channel">The release channel, if any.</param>
internal sealed record ParsedManifest(byte[] Bytes, string Version, string? Build, List<UpdateFile> Files, JsonNode? BuildMetadata, string? Channel)
{
    /// <summary>Gets the package target of the build metadata.</summary>
    public string? PackageTarget => this.Text("packageTarget");

    /// <summary>Gets the platform of the build metadata.</summary>
    public string? Platform => this.Text("platform");

    /// <summary>Gets the architecture of the build metadata.</summary>
    public string? Architecture => this.Text("architecture");

    /// <summary>Parses manifest bytes strictly (types, hashes, sizes, paths).</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="problem">Why it was refused.</param>
    /// <returns>The manifest, or <c>null</c>.</returns>
    public static ParsedManifest? TryParse(byte[] bytes, out string? problem)
    {
        problem = null;
        try
        {
            var root = JsonNode.Parse(bytes) as JsonObject;
            if (root?["version"] is not JsonValue v || !v.TryGetValue<string>(out var version) || string.IsNullOrWhiteSpace(version))
            {
                problem = "the manifest has no version";
                return null;
            }

            string? build = root["build"] is JsonValue b && b.TryGetValue<string>(out var bs) ? bs : null;
            string? channel = root["channel"] is JsonValue c && c.TryGetValue<string>(out var cs) ? cs : null;
            if (root["files"] is not JsonArray array || array.Count == 0)
            {
                problem = "the manifest lists no files";
                return null;
            }

            var files = new List<UpdateFile>(array.Count);
            foreach (var item in array)
            {
                if (item is not JsonObject f
                    || f["path"] is not JsonValue p || !p.TryGetValue<string>(out var path)
                    || f["sha256"] is not JsonValue h || !h.TryGetValue<string>(out var sha)
                    || f["size"] is not JsonValue s || !s.TryGetValue<long>(out var size))
                {
                    problem = "a manifest entry is incomplete";
                    return null;
                }

                var exec = f["exec"] is JsonValue e && e.TryGetValue<bool>(out var ex) && ex;
                files.Add(new UpdateFile(path, size, sha, exec));
            }

            if (UpdatePaths.CheckFiles(files) is { } fileProblem)
            {
                problem = fileProblem;
                return null;
            }

            var meta = root["buildMetadata"] as JsonObject;
            return new ParsedManifest(bytes, version, build, files, meta?.DeepClone(), channel);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            problem = "the manifest can't be read";
            return null;
        }
    }

    private string? Text(string key) => this.BuildMetadata?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

/// <summary>The rules for the file paths, sizes and hashes an update may name.</summary>
internal static class UpdatePaths
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Package files the host's computer changes after installation (the admin panel writes logging and Discord settings to
    // server/appsettings.json; older folders kept host settings in web/appsettings.json and server/ConnectionSettings.xml).
    // They are not in the integrity manifest and are not "repaired" when the installed copy differs from the old manifest.
    private static readonly HashSet<string> HostMutableFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "server/appsettings.json", "web/appsettings.json", "server/ConnectionSettings.xml",
    };

    /// <summary>Whether a package file is changed by the host after installation (see <see cref="HostMutableFiles"/>).</summary>
    /// <param name="path">The manifest path.</param>
    /// <returns><c>true</c> for a host-owned setting file.</returns>
    public static bool IsHostMutable(string path) => HostMutableFiles.Contains(path);

    /// <summary>Why a manifest path is refused, or <c>null</c> for a safe relative path inside the folder.</summary>
    /// <param name="path">The path (forward slashes).</param>
    /// <returns>The problem.</returns>
    public static string? Problem(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "an empty path";
        }

        if (path.Any(ch => ch < 0x20 || ch == 0x7f))
        {
            return $"a control character in {Show(path)}";
        }

        if (path.Contains('\\', StringComparison.Ordinal))
        {
            return $"a backslash in {Show(path)}";
        }

        if (path.Contains(':', StringComparison.Ordinal))
        {
            return $"a drive or alternate data stream in {Show(path)}";
        }

        if (path.StartsWith('/'))
        {
            return $"an absolute path {Show(path)}";
        }

        var parts = path.Split('/');
        foreach (var part in parts)
        {
            if (part.Length == 0 || part == "." || part == "..")
            {
                return $"an empty, '.' or '..' part in {Show(path)}";
            }

            if (part.EndsWith('.') || part.EndsWith(' ') || part.StartsWith(' '))
            {
                return $"a name Windows would change in {Show(path)}";
            }

            if (DeviceNames.Contains(part.Split('.')[0]))
            {
                return $"a device name in {Show(path)}";
            }

            if (part.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0)
            {
                return $"a character Windows doesn't allow in {Show(path)}";
            }
        }

        if (parts[0].Equals("save", StringComparison.OrdinalIgnoreCase))
        {
            return $"a path in the save folder {Show(path)}";
        }

        if (parts.Length == 1 && (path.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || path.Equals("manifest.json.sig", StringComparison.OrdinalIgnoreCase)))
        {
            return $"the update manifest itself as a file ({Show(path)})";
        }

        return null;
    }

    /// <summary>Why a file list is refused: a bad path, size or hash, a duplicate or a case-insensitive collision.</summary>
    /// <param name="files">The files.</param>
    /// <returns>The problem, or <c>null</c>.</returns>
    public static string? CheckFiles(IReadOnlyList<UpdateFile> files)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (Problem(file.Path) is { } problem)
            {
                return problem;
            }

            if (file.Size < 0)
            {
                return $"a negative size for {Show(file.Path)}";
            }

            if (file.Sha256 is not { Length: 64 } || !file.Sha256.All(Uri.IsHexDigit))
            {
                return $"an invalid SHA-256 for {Show(file.Path)}";
            }

            if (!seen.Add(file.Path))
            {
                return $"{Show(file.Path)} is listed twice (or two names differ only in case)";
            }
        }

        return null;
    }

    /// <summary>Whether a symbolic link or reparse point lies between the folder and a path in it (or is the path).</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="full">A full path inside it.</param>
    /// <returns><c>true</c> when the path goes through a link.</returns>
    public static bool GoesThroughLink(string root, string full)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = Path.GetFullPath(full).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        while (current.Length > rootFull.Length
            && current.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
            && (current[rootFull.Length] == Path.DirectorySeparatorChar || current[rootFull.Length] == Path.AltDirectorySeparatorChar))
        {
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            var attrs = info.Attributes;
            if (info.LinkTarget is not null || (attrs != (FileAttributes)(-1) && attrs.HasFlag(FileAttributes.ReparsePoint)))
            {
                return true;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent is null || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return false;
    }

    /// <summary>
    /// Whether a package of this platform and architecture runs on this computer (portable: everywhere; the macOS package,
    /// "macos"/"multi", carries the Apple silicon and the Intel runtime: every Mac; the Windows x64 package also runs on
    /// Windows on ARM64, through its x64 emulation, SF2).
    /// </summary>
    /// <param name="platform">windows, linux, macos or portable.</param>
    /// <param name="architecture">x64, arm64, multi.</param>
    /// <returns><c>true</c> if it fits.</returns>
    public static bool FitsThisComputer(string? platform, string? architecture)
    {
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "other";
        return Fits(platform, architecture, os, RuntimeInformation.OSArchitecture);
    }

    /// <summary>The rule of <see cref="FitsThisComputer"/> for a given computer.</summary>
    /// <param name="platform">The package's platform.</param>
    /// <param name="architecture">The package's architecture.</param>
    /// <param name="hostOs">windows, macos, linux.</param>
    /// <param name="hostArchitecture">The computer's architecture.</param>
    /// <returns><c>true</c> if it fits.</returns>
    internal static bool Fits(string? platform, string? architecture, string hostOs, Architecture hostArchitecture)
    {
        if (platform == "portable")
        {
            return true;
        }

        if (platform != hostOs)
        {
            return false;
        }

        if (platform == "macos" && architecture == "multi")
        {
            return true;
        }

        return architecture switch
        {
            "x64" => hostArchitecture == Architecture.X64 || (hostOs == "windows" && hostArchitecture == Architecture.Arm64),
            "arm64" => hostArchitecture == Architecture.Arm64,
            _ => false,
        };
    }

    private static string Show(string path) => path.Length > 80 ? path[..80] + "..." : path;
}

/// <summary>An update that must not be installed (a refused signature, redirect, path or plan); never retried.</summary>
internal sealed class UpdateRefusedException(string message) : IOException(message);
