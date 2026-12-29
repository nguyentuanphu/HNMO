// <copyright file="RealmDataSourceVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

using System.Security.Cryptography;

/// <summary>Validates a realm data bundle manifest together with actual asset existence, SHA-256 digests, and terrain size bounds.</summary>
/// <param name="manifestValidator">Optional manifest validator (defaults to <see cref="RealmDataValidator"/>).</param>
public sealed class RealmDataSourceVerifier(IRealmDataValidator? manifestValidator = null)
{
    private readonly IRealmDataValidator _manifestValidator = manifestValidator ?? new RealmDataValidator();

    /// <summary>Verifies <paramref name="source"/> and returns any validation or integrity errors.</summary>
    /// <param name="source">The realm data source to inspect.</param>
    /// <returns>An empty list if valid; otherwise all detected errors.</returns>
    public IReadOnlyList<string> Verify(IRealmDataSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        IRealmDataManifest manifest;
        try
        {
            manifest = source.GetManifest();
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException)
        {
            return [ex.Message];
        }

        var errors = new List<string>(this._manifestValidator.Validate(manifest));
        if (manifest.TerrainAssets is not null)
        {
            VerifyAssets(source, manifest.TerrainAssets, "TerrainAssets", checkTerrainSize: true, errors);
        }

        if (manifest.LocalizationBundles is not null)
        {
            VerifyAssets(source, manifest.LocalizationBundles, "LocalizationBundles", checkTerrainSize: false, errors);
        }

        return errors;
    }

    private static void VerifyAssets(
        IRealmDataSource source,
        IReadOnlyList<RealmDataAssetEntry> entries,
        string label,
        bool checkTerrainSize,
        List<string> errors)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || !RealmDataValidator.IsSafeRelativePath(entry.RelativePath))
            {
                continue;
            }

            var bytes = source.ReadAsset(entry.RelativePath);
            if (bytes is null)
            {
                errors.Add($"{label}[{i}] asset '{entry.RelativePath}' is missing from the data source.");
                continue;
            }

            if (checkTerrainSize && bytes.Length > TerrainFiles.MaximumLength)
            {
                errors.Add($"{label}[{i}] asset '{entry.RelativePath}' length {bytes.Length} exceeds maximum terrain length {TerrainFiles.MaximumLength}.");
            }

            if (RealmDataValidator.IsValidSha256Hex(entry.Sha256))
            {
                var actualHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (!string.Equals(actualHash, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"{label}[{i}] asset '{entry.RelativePath}' SHA-256 mismatch (expected {entry.Sha256}, actual {actualHash}).");
                }
            }
        }
    }
}
