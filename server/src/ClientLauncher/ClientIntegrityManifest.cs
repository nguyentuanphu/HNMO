// <copyright file="ClientIntegrityManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using System.Text.Json;

/// <summary>
/// The signed list of all files of a client.
/// </summary>
/// <param name="Version">The version of the client.</param>
/// <param name="Files">The SHA-256 of each relative path.</param>
internal sealed record ClientIntegrityList(string? Version, IReadOnlyDictionary<string, string> Files);

/// <summary>
/// Shared reader for <c>hnmo.client.integrity.json</c>, used by both <see cref="PakRepairAndUpdater"/> and <see cref="RemoteClientArchive"/>.
/// </summary>
internal static class ClientIntegrityManifest
{
    /// <summary>Domain separation prefix for Ed25519 signatures over <c>hnmo.client.integrity.json</c>.</summary>
    internal const string SignDomain = "HNMO-CLIENT-INTEGRITY-V1\n";

    /// <summary>
    /// Reads the list of all files of a client, whose signature the caller has checked.
    /// </summary>
    /// <param name="integrityBytes">The content of <c>hnmo.client.integrity.json</c>.</param>
    /// <param name="problem">What is wrong with the list, or an empty text.</param>
    /// <returns>The version and the hash of each relative path, or <c>null</c>.</returns>
    internal static ClientIntegrityList? TryRead(byte[] integrityBytes, out string problem)
    {
        problem = "Client integrity manifest format is invalid.";
        using var doc = JsonDocument.Parse(integrityBytes);
        var root = doc.RootElement;
        if (!root.TryGetProperty("schemaVersion", out var schemaProp)
            || !schemaProp.TryGetInt32(out var schemaVersion)
            || schemaVersion != 1
            || !root.TryGetProperty("artifactType", out var typeProp)
            || !string.Equals(typeProp.GetString(), "hnmo-desktop-client-integrity", StringComparison.Ordinal)
            || !root.TryGetProperty("files", out var filesProp)
            || filesProp.ValueKind != JsonValueKind.Array
            || filesProp.GetArrayLength() == 0)
        {
            return null;
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in filesProp.EnumerateArray())
        {
            if (!entry.TryGetProperty("path", out var pProp)
                || !entry.TryGetProperty("sha256", out var hProp))
            {
                problem = "Malformed entry in client integrity manifest.";
                return null;
            }

            var rel = pProp.GetString();
            var expectedSha = hProp.GetString();
            if (string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(expectedSha) || !IsSafeRelativePath(rel))
            {
                problem = $"Unsafe path in client integrity manifest: {rel}";
                return null;
            }

            if (!files.TryAdd(rel, expectedSha))
            {
                problem = $"Duplicate path in client integrity manifest: {rel}";
                return null;
            }
        }

        problem = string.Empty;
        return new ClientIntegrityList(TryGetFirstString(root, "version"), files);
    }

    private static bool IsSafeRelativePath(string rel)
    {
        if (Path.IsPathRooted(rel) || rel.Contains('\\') || rel.Contains(':') || rel.StartsWith('/'))
        {
            return false;
        }

        foreach (var seg in rel.Split('/'))
        {
            if (string.IsNullOrEmpty(seg) || seg == "." || seg == "..")
            {
                return false;
            }
        }

        return true;
    }

    private static string? TryGetFirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                var value = prop.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }
}
