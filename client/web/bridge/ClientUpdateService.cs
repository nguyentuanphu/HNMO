// <copyright file="ClientUpdateService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace HNMO.Web;

/// <summary>
/// Manages host-published desktop client update manifests and file downloads (i130).
/// Files live under <c>save/client-update/files/</c> and each publish captures an immutable snapshot under
/// <c>save/client-update/generations/&lt;generationId&gt;/</c> so concurrent publishes never mix generations.
/// </summary>
internal static class ClientUpdateService
{
    private const int RetainedGenerations = 3;
    private static readonly ConcurrentDictionary<string, object> PublishLocks = new(StringComparer.OrdinalIgnoreCase);

    public sealed record ManifestFile(
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("size")] long Size);

    public sealed record Manifest(
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("minVersion")] string? MinVersion,
        [property: JsonPropertyName("forceUpdate")] bool ForceUpdate,
        [property: JsonPropertyName("brandName")] string? BrandName,
        [property: JsonPropertyName("publishedUtc")] string PublishedUtc,
        [property: JsonPropertyName("files")] IReadOnlyList<ManifestFile> Files,
        [property: JsonPropertyName("generationId")] string? GenerationId = null);

    public static string UpdateRoot(string saveDir) => Path.Combine(saveDir, "client-update");
    public static string FilesRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "files");
    public static string BlobsRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "blobs");
    public static string GenerationsRoot(string saveDir) => Path.Combine(UpdateRoot(saveDir), "generations");
    public static string ManifestPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json");
    public static string ManifestSigPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "manifest.json.sig");
    public static string SigningPrivateKeyPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "signing-key.pem");
    public static string SigningPublicKeyPath(string saveDir) => Path.Combine(UpdateRoot(saveDir), "signing-pub.pem");

    public static string? TryResolveManifestPath(string saveDir, string? generationId = null)
    {
        string path;
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null)
            {
                return null;
            }

            path = Path.Combine(genDir, "manifest.json");
        }
        else
        {
            path = ManifestPath(saveDir);
        }

        return File.Exists(path) ? path : null;
    }

    public static bool IsSafeGenerationId(string? generationId) =>
        generationId is { Length: >= 8 and <= 64 }
        && generationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string? TryResolveGenerationDir(string saveDir, string? generationId)
    {
        if (!IsSafeGenerationId(generationId))
        {
            return null;
        }

        var gensRoot = Path.GetFullPath(GenerationsRoot(saveDir));
        var candidate = Path.GetFullPath(Path.Combine(gensRoot, generationId!));
        return candidate.StartsWith(gensRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? candidate
            : null;
    }

    public static Manifest? ReadManifest(string saveDir, string? generationId = null)
    {
        string path;
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null)
            {
                return null;
            }

            path = Path.Combine(genDir, "manifest.json");
        }
        else
        {
            path = ManifestPath(saveDir);
        }

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public static string? TryResolveManifestSigPath(string saveDir, string? generationId = null)
    {
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null)
            {
                return null;
            }

            var genSig = Path.Combine(genDir, "manifest.json.sig");
            if (File.Exists(genSig))
            {
                return genSig;
            }

            var current = ReadManifest(saveDir);
            if (current is not null
                && string.Equals(current.GenerationId, generationId, StringComparison.Ordinal)
                && File.Exists(ManifestSigPath(saveDir)))
            {
                return ManifestSigPath(saveDir);
            }

            return null;
        }

        var rootSig = ManifestSigPath(saveDir);
        return File.Exists(rootSig) ? rootSig : null;
    }

    public static Manifest Publish(string saveDir, string version, string? minVersion, bool forceUpdate, string? brandName)
    {
        var cleanVersion = version.Trim();
        if (string.IsNullOrWhiteSpace(cleanVersion))
        {
            throw new ArgumentException("Version is required.", nameof(version));
        }

        var gate = PublishLocks.GetOrAdd(Path.GetFullPath(saveDir), static _ => new object());
        lock (gate)
        {
            var updateRoot = UpdateRoot(saveDir);
            var filesRoot = Path.GetFullPath(FilesRoot(saveDir));
            var blobsRoot = Path.GetFullPath(BlobsRoot(saveDir));
            Directory.CreateDirectory(updateRoot);
            Directory.CreateDirectory(filesRoot);
            Directory.CreateDirectory(blobsRoot);

            var generationId = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}"[..32];
            var genDir = TryResolveGenerationDir(saveDir, generationId)
                ?? throw new InvalidOperationException("Failed to resolve generation snapshot directory.");
            var genFilesDir = Path.Combine(genDir, "files");
            Directory.CreateDirectory(genFilesDir);

            var entries = new List<ManifestFile>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
                {
                    if (IsReparsePointOrLinksOutside(filesRoot, file))
                    {
                        continue;
                    }

                    var rel = Path.GetRelativePath(filesRoot, file).Replace('\\', '/');
                    if (rel.StartsWith('.') || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string hash;
                    long size;
                    string blobPath;
                    var tmpBlob = Path.Combine(blobsRoot, $".staging-{Guid.NewGuid():N}.tmp");
                    try
                    {
                        using (var sourceStream = File.OpenRead(file))
                        {
                            hash = Convert.ToHexString(SHA256.HashData(sourceStream));
                            size = new FileInfo(file).Length;
                        }

                        blobPath = Path.Combine(blobsRoot, hash.ToLowerInvariant());
                        if (!File.Exists(blobPath))
                        {
                            File.Copy(file, tmpBlob, overwrite: true);
                            using (var blobStream = File.OpenRead(tmpBlob))
                            {
                                hash = Convert.ToHexString(SHA256.HashData(blobStream));
                                size = new FileInfo(tmpBlob).Length;
                            }

                            blobPath = Path.Combine(blobsRoot, hash.ToLowerInvariant());
                            if (File.Exists(blobPath))
                            {
                                TryDeleteFile(tmpBlob);
                            }
                            else
                            {
                                File.Move(tmpBlob, blobPath, overwrite: false);
                            }
                        }
                    }
                    finally
                    {
                        TryDeleteFile(tmpBlob);
                    }

                    var snapshotPath = Path.Combine(genFilesDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
                    TryDeleteFile(snapshotPath);
                    CreateHardLinkOrCopy(blobPath, snapshotPath);
                    entries.Add(new ManifestFile(rel, hash, size));
                }

                entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
                var manifest = new Manifest(
                    cleanVersion,
                    string.IsNullOrWhiteSpace(minVersion) ? null : minVersion.Trim(),
                    forceUpdate,
                    string.IsNullOrWhiteSpace(brandName) ? null : brandName.Trim(),
                    DateTimeOffset.UtcNow.ToString("O"),
                    entries,
                    generationId);

                var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
                var manifestBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
                var (privateKeyPem, publicKeyPem) = EnsureSigningKeys(saveDir);
                var signatureBytes = BuildSignatureDocumentBytes(manifestBytes, privateKeyPem, publicKeyPem);

                var genManifest = Path.Combine(genDir, "manifest.json");
                WriteAtomically(genManifest, manifestBytes);
                WriteAtomically(Path.Combine(genDir, "manifest.json.sig"), signatureBytes);

                WriteAtomically(ManifestPath(saveDir), manifestBytes);
                WriteAtomically(ManifestSigPath(saveDir), signatureBytes);

                PruneOldGenerations(saveDir, keepGenerationId: generationId);
                return manifest;
            }
            catch
            {
                try
                {
                    if (Directory.Exists(genDir))
                    {
                        Directory.Delete(genDir, recursive: true);
                    }
                }
                catch
                {
                    // Keep primary publish failure accurate if cleanup fails.
                }

                throw;
            }
        }
    }

    public static string? TryResolveFile(string saveDir, string? relativePath) =>
        TryResolveFile(saveDir, relativePath, generationId: null);

    public static string? TryResolveFile(string saveDir, string? relativePath, string? generationId)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var clean = relativePath.TrimStart('/').Replace('\\', '/');
        if (clean.Length == 0 || clean.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        string baseRoot;
        if (generationId is not null)
        {
            var genDir = TryResolveGenerationDir(saveDir, generationId);
            if (genDir is null || !File.Exists(Path.Combine(genDir, "manifest.json")))
            {
                return null;
            }

            baseRoot = Path.GetFullPath(Path.Combine(genDir, "files"));
        }
        else
        {
            var activeGen = ReadManifest(saveDir)?.GenerationId;
            var activeGenFiles = activeGen is not null ? TryResolveGenerationDir(saveDir, activeGen) : null;
            if (activeGenFiles is not null)
            {
                var pinnedRoot = Path.GetFullPath(Path.Combine(activeGenFiles, "files"));
                var pinnedCandidate = TryResolveWithinRoot(pinnedRoot, clean);
                if (pinnedCandidate is not null)
                {
                    return pinnedCandidate;
                }
            }

            baseRoot = Path.GetFullPath(FilesRoot(saveDir));
        }

        return TryResolveWithinRoot(baseRoot, clean);
    }

    private static string? TryResolveWithinRoot(string rootFull, string normalizedRelPath)
    {
        var candidate = Path.GetFullPath(Path.Combine(rootFull, normalizedRelPath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!File.Exists(candidate) || IsReparsePointOrLinksOutside(rootFull, candidate))
        {
            return null;
        }

        return candidate;
    }

    private static bool IsReparsePointOrLinksOutside(string rootFull, string filePath)
    {
        var current = filePath;
        while (!string.IsNullOrEmpty(current) && current.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return true;
            }

            if (string.Equals(current, rootFull, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = Path.GetDirectoryName(current) ?? string.Empty;
        }

        return false;
    }

    private static void PruneOldGenerations(string saveDir, string keepGenerationId)
    {
        var gensRoot = GenerationsRoot(saveDir);
        if (!Directory.Exists(gensRoot))
        {
            return;
        }

        try
        {
            var ordered = Directory.EnumerateDirectories(gensRoot)
                .Select(d => new DirectoryInfo(d))
                .OrderByDescending(d => d.CreationTimeUtc)
                .ThenByDescending(d => d.Name, StringComparer.Ordinal)
                .ToList();

            var kept = 0;
            foreach (var dir in ordered)
            {
                if (string.Equals(dir.Name, keepGenerationId, StringComparison.Ordinal))
                {
                    kept++;
                    continue;
                }

                if (kept < RetainedGenerations)
                {
                    kept++;
                    continue;
                }

                try
                {
                    dir.Delete(recursive: true);
                }
                catch
                {
                    // Concurrent reader may still hold a handle; leave for later cleanup.
                }
            }
            PruneUnreferencedBlobs(saveDir);
        }
        catch
        {
            // Non-critical retention cleanup.
        }
    }

    private static void PruneUnreferencedBlobs(string saveDir)
    {
        var blobsRoot = BlobsRoot(saveDir);
        if (!Directory.Exists(blobsRoot))
        {
            return;
        }

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ReadManifest(saveDir) is { } current)
        {
            foreach (var entry in current.Files)
            {
                referenced.Add(entry.Sha256);
            }
        }

        var gensRoot = GenerationsRoot(saveDir);
        if (Directory.Exists(gensRoot))
        {
            foreach (var genDir in Directory.EnumerateDirectories(gensRoot))
            {
                var genManifestPath = Path.Combine(genDir, "manifest.json");
                if (!File.Exists(genManifestPath))
                {
                    continue;
                }

                try
                {
                    var genManifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(genManifestPath));
                    if (genManifest is not null)
                    {
                        foreach (var entry in genManifest.Files)
                        {
                            referenced.Add(entry.Sha256);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        foreach (var blobFile in Directory.EnumerateFiles(blobsRoot))
        {
            var name = Path.GetFileName(blobFile);
            if (!referenced.Contains(name))
            {
                TryDeleteFile(blobFile);
            }
        }
    }

    private static (byte[] PrivateKeyPem, byte[] PublicKeyPem) EnsureSigningKeys(string saveDir)
    {
        var envKey = Environment.GetEnvironmentVariable("HNMO_CLIENT_UPDATE_SIGNING_KEY");
        var envKeyFile = Environment.GetEnvironmentVariable("HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE");
        byte[] privateKeyPem;
        byte[] publicKeyPem;

        if (!string.IsNullOrWhiteSpace(envKey))
        {
            privateKeyPem = Encoding.UTF8.GetBytes(envKey.Trim());
            publicKeyPem = ExtractEd25519PublicKeyPem(privateKeyPem);
            WriteAtomically(SigningPublicKeyPath(saveDir), publicKeyPem);
            return (privateKeyPem, publicKeyPem);
        }

        if (!string.IsNullOrWhiteSpace(envKeyFile))
        {
            privateKeyPem = File.ReadAllBytes(envKeyFile.Trim());
            publicKeyPem = ExtractEd25519PublicKeyPem(privateKeyPem);
            WriteAtomically(SigningPublicKeyPath(saveDir), publicKeyPem);
            return (privateKeyPem, publicKeyPem);
        }

        var privPath = SigningPrivateKeyPath(saveDir);
        var pubPath = SigningPublicKeyPath(saveDir);
        if (File.Exists(privPath))
        {
            OwnerOnlyPermissions.RestrictFile(privPath);
            privateKeyPem = File.ReadAllBytes(privPath);
            publicKeyPem = ExtractEd25519PublicKeyPem(privateKeyPem);
            if (!File.Exists(pubPath) || !File.ReadAllBytes(pubPath).AsSpan().SequenceEqual(publicKeyPem))
            {
                WriteAtomically(pubPath, publicKeyPem);
            }

            return (privateKeyPem, publicKeyPem);
        }

        (publicKeyPem, privateKeyPem) = GenerateEd25519KeyPairPem();
        WriteAtomically(privPath, privateKeyPem, restrictOwnerOnly: true);
        WriteAtomically(pubPath, publicKeyPem);
        return (privateKeyPem, publicKeyPem);
    }

    private static byte[] BuildSignatureDocumentBytes(byte[] manifestBytes, byte[] privateKeyPem, byte[] publicKeyPem)
    {
        var keyId = UpdateTrust.KeyIdOf(publicKeyPem)
            ?? throw new InvalidOperationException("Failed to derive signing keyId.");
        var rawSig = SignMessage(manifestBytes, privateKeyPem);
        var json = JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                algorithm = "Ed25519",
                keyId,
                signature = Convert.ToBase64String(rawSig),
            },
            new JsonSerializerOptions { WriteIndented = true });
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
    }

    private static void CreateHardLinkOrCopy(string sourceBlobPath, string destinationPath)
    {
        if (TryCreateHardLink(sourceBlobPath, destinationPath))
        {
            return;
        }

        File.Copy(sourceBlobPath, destinationPath, overwrite: true);
    }

    private static bool TryCreateHardLink(string existingFilePath, string newLinkPath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return CreateHardLinkW(newLinkPath, existingFilePath, IntPtr.Zero);
            }

            return link(existingFilePath, newLinkPath) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int link(string oldpath, string newpath);

    private static void WriteAtomically(string path, byte[] bytes, bool restrictOwnerOnly = false)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        if (restrictOwnerOnly)
        {
            using (File.Create(tmp))
            {
            }

            OwnerOnlyPermissions.RestrictFile(tmp);
        }

        File.WriteAllBytes(tmp, bytes);
        if (restrictOwnerOnly)
        {
            OwnerOnlyPermissions.RestrictFile(tmp);
        }

        File.Move(tmp, path, overwrite: true);
        if (restrictOwnerOnly)
        {
            OwnerOnlyPermissions.RestrictFile(path);
        }
    }

    private static (byte[] PublicKeyPem, byte[] PrivateKeyPem) GenerateEd25519KeyPairPem()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        return (WritePemBytes(pair.Public), WritePemBytes(pair.Private));
    }

    private static byte[] ExtractEd25519PublicKeyPem(byte[] privateKeyPem)
    {
        var privateKey = ReadEd25519PrivateKey(privateKeyPem);
        return WritePemBytes(privateKey.GeneratePublicKey());
    }

    private static byte[] SignMessage(byte[] message, byte[] privateKeyPem)
    {
        var privateKey = ReadEd25519PrivateKey(privateKeyPem);
        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    private static Ed25519PrivateKeyParameters ReadEd25519PrivateKey(byte[] privateKeyPem)
    {
        using var reader = new StringReader(Encoding.UTF8.GetString(privateKeyPem));
        var obj = new PemReader(reader).ReadObject();
        return obj switch
        {
            Ed25519PrivateKeyParameters key => key,
            AsymmetricCipherKeyPair { Private: Ed25519PrivateKeyParameters key } => key,
            _ => throw new InvalidDataException("PEM does not contain an Ed25519 private key."),
        };
    }

    private static byte[] WritePemBytes(object keyObject)
    {
        using var writer = new StringWriter();
        var pemWriter = new PemWriter(writer);
        pemWriter.WriteObject(keyObject);
        pemWriter.Writer.Flush();
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(writer.ToString().Replace("\r\n", "\n"));
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}
