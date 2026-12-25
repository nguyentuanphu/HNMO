// <copyright file="SecurityManifestVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

/// <summary>
/// Pure, reflection-free verifier for HNMO build integrity manifests (<c>HNMO.integrity.json</c> and <c>HNMO-INTEGRITY-V1</c>).
/// </summary>
public static class SecurityManifestVerifier
{
    /// <summary>Default integrity manifest filename.</summary>
    public const string ManifestFileName = "HNMO.integrity.json";

    /// <summary>Default detached signature filename.</summary>
    public const string SignatureFileName = "HNMO.integrity.sig";

    /// <summary>Gets the domain-separation prefix for <c>HNMO-INTEGRITY-V1</c> manifests.</summary>
    public static ReadOnlySpan<byte> IntegrityV1DomainPrefix => "HNMO-INTEGRITY-V1\n"u8;

    /// <summary>
    /// Verifies a signed integrity manifest against the specified public key and file hash reader.
    /// </summary>
    /// <param name="manifestBytes">Raw manifest bytes.</param>
    /// <param name="signature">Raw 64-byte Ed25519 signature.</param>
    /// <param name="publicKeyPem">Ed25519 public key in SPKI PEM format.</param>
    /// <param name="readFile">Delegate returning file contents for a manifest relative path, or <see langword="null"/> if missing.</param>
    /// <param name="mode">Whether the signature covers raw manifest bytes or the <c>HNMO-INTEGRITY-V1\n</c> domain prefix.</param>
    /// <param name="requireValidBuildStamp">When <see langword="true"/>, rejects manifests with an invalid or mismatched build stamp.</param>
    /// <returns>The integrity verification result.</returns>
    public static SecurityIntegrityResult Verify(
        byte[]? manifestBytes,
        byte[]? signature,
        byte[] publicKeyPem,
        Func<string, byte[]?> readFile,
        IntegritySignatureMode mode = IntegritySignatureMode.RawManifest,
        bool requireValidBuildStamp = false)
        => VerifyHashes(manifestBytes, signature, publicKeyPem, path => readFile(path) is { } bytes ? SHA256.HashData(bytes) : null, mode, requireValidBuildStamp);

    /// <summary>
    /// Verifies a signed integrity manifest with the hashes of the files, so none has to be held in memory whole.
    /// </summary>
    /// <param name="manifestBytes">Raw manifest bytes.</param>
    /// <param name="signature">Raw 64-byte Ed25519 signature.</param>
    /// <param name="publicKeyPem">Ed25519 public key in SPKI PEM format.</param>
    /// <param name="hashFile">Returns the SHA-256 of a file by its manifest path, or <see langword="null"/> if missing.</param>
    /// <param name="mode">Whether the signature covers raw manifest bytes or the <c>HNMO-INTEGRITY-V1\n</c> domain prefix.</param>
    /// <param name="requireValidBuildStamp">When <see langword="true"/>, rejects manifests with an invalid or mismatched build stamp.</param>
    /// <param name="unreadableFiles">
    /// Takes the files another program holds, which count as neither changed nor checked; without it the error is thrown.
    /// </param>
    /// <returns>The integrity verification result.</returns>
    public static SecurityIntegrityResult VerifyHashes(
        byte[]? manifestBytes,
        byte[]? signature,
        byte[] publicKeyPem,
        Func<string, byte[]?> hashFile,
        IntegritySignatureMode mode = IntegritySignatureMode.RawManifest,
        bool requireValidBuildStamp = false,
        ICollection<string>? unreadableFiles = null)
    {
        if (manifestBytes is null || manifestBytes.Length == 0 || signature is null || signature.Length == 0)
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.Unsigned,
                "HNMO integrity: no signed manifest found (unsigned/development build).",
                Array.Empty<string>());
        }

        var signatureValid = mode == IntegritySignatureMode.DomainSeparatedV1
            ? Ed25519Verifier.VerifyDomainSeparatedPem(IntegrityV1DomainPrefix, manifestBytes, signature, publicKeyPem)
            : Ed25519Verifier.VerifyPem(manifestBytes, signature, publicKeyPem);

        if (!signatureValid)
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.SignatureInvalid,
                "HNMO integrity: the manifest signature is INVALID — the manifest or signature was altered.",
                Array.Empty<string>());
        }

        if (!TryParseManifest(manifestBytes, out var buildStamp, out var entries))
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.ManifestInvalid,
                "HNMO integrity: the manifest could not be parsed.",
                Array.Empty<string>());
        }

        if (entries.Count == 0)
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.ManifestInvalid,
                "HNMO integrity: the signed manifest lists no files.",
                Array.Empty<string>(),
                buildStamp);
        }

        if (requireValidBuildStamp && !BuildStampValidator.IsValid(buildStamp))
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.ManifestInvalid,
                "HNMO integrity: the signed manifest has an invalid build stamp.",
                Array.Empty<string>(),
                buildStamp);
        }

        var mismatches = new List<string>();
        var creditMismatches = new List<string>();
        foreach (var entry in entries)
        {
            byte[]? sha;
            try
            {
                sha = hashFile(entry.Path);
            }
            catch (Exception ex) when (unreadableFiles is not null && ex is (IOException or UnauthorizedAccessException))
            {
                unreadableFiles.Add(entry.Path);
                continue;
            }

            if (sha is null)
            {
                var detail = entry.Path + " (missing)";
                mismatches.Add(detail);
                if (entry.IsCredit && !IsLauncherScriptPath(entry.Path))
                {
                    creditMismatches.Add(detail);
                }

                continue;
            }

            var actual = Convert.ToHexString(sha).ToLowerInvariant();
            if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                var detail = entry.Path + " (changed)";
                mismatches.Add(detail);
                if (entry.IsCredit)
                {
                    creditMismatches.Add(detail);
                }
            }
        }

        if (mismatches.Count > 0)
        {
            return new SecurityIntegrityResult(
                SecurityIntegrityStatus.FileMismatch,
                $"HNMO integrity: {mismatches.Count} file(s) do not match the signed manifest ({buildStamp}).",
                mismatches,
                buildStamp,
                entries.Count,
                creditMismatches);
        }

        return new SecurityIntegrityResult(
            SecurityIntegrityStatus.Ok,
            $"HNMO integrity: verified {entries.Count - (unreadableFiles?.Count ?? 0)} file(s) against the signed manifest ({buildStamp}).",
            Array.Empty<string>(),
            buildStamp,
            entries.Count);
    }

    private static bool IsLauncherScriptPath(string path) =>
        path.StartsWith("launcher/", StringComparison.OrdinalIgnoreCase)
        && (path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".vbs", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Parses a manifest JSON payload using zero-reflection <see cref="Utf8JsonReader"/>.
    /// </summary>
    /// <param name="manifestBytes">Raw JSON bytes.</param>
    /// <param name="buildStamp">Outputs the <c>buildStamp</c> field (empty string if omitted).</param>
    /// <param name="entries">Outputs the parsed file entries.</param>
    /// <returns><see langword="true"/> if JSON structure and entry fields were valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParseManifest(
        ReadOnlySpan<byte> manifestBytes,
        out string buildStamp,
        out IReadOnlyList<SecurityManifestEntry> entries)
    {
        buildStamp = string.Empty;
        entries = Array.Empty<SecurityManifestEntry>();

        if (manifestBytes.Length >= 3 && manifestBytes[0] == 0xEF && manifestBytes[1] == 0xBB && manifestBytes[2] == 0xBF)
        {
            manifestBytes = manifestBytes[3..];
        }

        try
        {
            var reader = new Utf8JsonReader(manifestBytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            var parsedEntries = new List<SecurityManifestEntry>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    entries = parsedEntries;
                    return true;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    return false;
                }

                if (reader.ValueTextEquals("buildStamp"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.String)
                    {
                        buildStamp = reader.GetString() ?? string.Empty;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("files"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        if (!TryParseFilesArray(ref reader, parsedEntries))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    reader.Skip();
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseFilesArray(ref Utf8JsonReader reader, List<SecurityManifestEntry> output)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return true;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            string? path = null;
            string? sha256 = null;
            string? role = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    return false;
                }

                if (reader.ValueTextEquals("path"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    path = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }
                else if (reader.ValueTextEquals("sha256"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    sha256 = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }
                else if (reader.ValueTextEquals("role"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    role = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }
                else
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    reader.Skip();
                }
            }

            if (reader.TokenType != JsonTokenType.EndObject || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(sha256))
            {
                return false;
            }

            output.Add(new SecurityManifestEntry(path, sha256, role));
        }

        return false;
    }
}
