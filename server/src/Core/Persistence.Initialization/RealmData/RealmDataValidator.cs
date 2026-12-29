// <copyright file="RealmDataValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

using System.IO;
using System.Text.RegularExpressions;
using HNMO.Persistence.Initialization.Tables;

/// <summary>Validates <see cref="IRealmDataManifest"/> bundles for supported realms, required tables, safe paths, SHA-256 digests, and R0 locales.</summary>
public sealed partial class RealmDataValidator : IRealmDataValidator
{
    /// <summary>Gets the supported realm season identifiers.</summary>
    public static IReadOnlySet<string> SupportedSeasons { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "s6",
        "s9",
        "arena",
        "classic",
    };

    /// <summary>Gets the R0-allowed localization bundle locales (<c>en</c> and <c>vi</c>).</summary>
    public static IReadOnlySet<string> AllowedLocales { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "en",
        "vi",
    };

    /// <summary>Gets the required table keys derived from <see cref="GameTableSchema.Tables"/>.</summary>
    public static IReadOnlySet<string> RequiredTableKeys { get; } = GameTableSchema.Tables
        .Select(static table => table.Name)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Determines whether <paramref name="relativePath"/> is a non-empty relative path with no rooting or <c>..</c> traversal segments.</summary>
    /// <param name="relativePath">The path to inspect.</param>
    /// <returns><c>true</c> if the path is safe and relative; otherwise, <c>false</c>.</returns>
    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        if (relativePath.StartsWith('/') || relativePath.StartsWith('\\') || Path.IsPathRooted(relativePath))
        {
            return false;
        }

        // Reject Windows drive prefixes (for example, "C:foo") even on non-Windows hosts.
        if (relativePath.Length >= 2 && char.IsAsciiLetter(relativePath[0]) && relativePath[1] == ':')
        {
            return false;
        }

        var segments = relativePath.Split(['/', '\\']);
        foreach (var segment in segments)
        {
            if (segment == "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Determines whether <paramref name="sha256"/> is a 64-character hexadecimal SHA-256 digest.</summary>
    /// <param name="sha256">The checksum string to inspect.</param>
    /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
    public static bool IsValidSha256Hex(string? sha256)
        => !string.IsNullOrEmpty(sha256) && Sha256HexRegex().IsMatch(sha256);

    /// <inheritdoc />
    public IReadOnlyList<string> Validate(IRealmDataManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(manifest.Season) || !SupportedSeasons.Contains(manifest.Season))
        {
            errors.Add($"Unsupported season '{manifest.Season}'. Expected one of: {string.Join(", ", SupportedSeasons)}.");
        }

        if (manifest.SchemaVersion < 1)
        {
            errors.Add($"SchemaVersion must be positive, but was {manifest.SchemaVersion}.");
        }

        ValidateTableCounts(manifest.TableCounts, errors);
        ValidateTerrainAssets(manifest.TerrainAssets, errors);
        ValidateLocalizationBundles(manifest.LocalizationBundles, errors);

        return errors;
    }

    private static void ValidateTableCounts(IReadOnlyDictionary<string, int> tableCounts, List<string> errors)
    {
        if (tableCounts is null)
        {
            errors.Add("TableCounts must not be null.");
            return;
        }

        foreach (var required in RequiredTableKeys.Order(StringComparer.Ordinal))
        {
            if (!tableCounts.ContainsKey(required))
            {
                errors.Add($"Missing required table key '{required}'.");
            }
        }

        foreach (var (key, count) in tableCounts.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            if (count < 0)
            {
                errors.Add($"Table '{key}' has negative row count {count}.");
            }
        }
    }

    private static void ValidateTerrainAssets(IReadOnlyList<RealmDataAssetEntry> terrainAssets, List<string> errors)
    {
        if (terrainAssets is null || terrainAssets.Count == 0)
        {
            errors.Add("TerrainAssets must contain at least one .att entry.");
            return;
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < terrainAssets.Count; i++)
        {
            var entry = terrainAssets[i];
            if (entry is null)
            {
                errors.Add($"TerrainAssets[{i}] must not be null.");
                continue;
            }

            ValidateAssetPathAndHash(entry, $"TerrainAssets[{i}]", seenPaths, errors);
            if (IsSafeRelativePath(entry.RelativePath) && !entry.RelativePath.EndsWith(".att", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"TerrainAssets[{i}] path '{entry.RelativePath}' must end with '.att'.");
            }

            if (entry.Locale is not null && !AllowedLocales.Contains(entry.Locale))
            {
                errors.Add($"TerrainAssets[{i}] specifies disallowed locale '{entry.Locale}'. Only {string.Join(", ", AllowedLocales)} are allowed.");
            }
        }
    }

    private static void ValidateLocalizationBundles(IReadOnlyList<RealmDataAssetEntry> bundles, List<string> errors)
    {
        if (bundles is null || bundles.Count == 0)
        {
            errors.Add("LocalizationBundles must contain EN and VI entries.");
            return;
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLocales = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bundles.Count; i++)
        {
            var entry = bundles[i];
            if (entry is null)
            {
                errors.Add($"LocalizationBundles[{i}] must not be null.");
                continue;
            }

            ValidateAssetPathAndHash(entry, $"LocalizationBundles[{i}]", seenPaths, errors);
            if (string.IsNullOrWhiteSpace(entry.Locale))
            {
                errors.Add($"LocalizationBundles[{i}] must specify a locale ('en' or 'vi').");
            }
            else if (!AllowedLocales.Contains(entry.Locale))
            {
                errors.Add($"LocalizationBundles[{i}] specifies disallowed non-R0 locale '{entry.Locale}'. Only {string.Join(", ", AllowedLocales)} are allowed.");
            }
            else
            {
                seenLocales.Add(entry.Locale);
            }
        }

        foreach (var requiredLocale in AllowedLocales.Order(StringComparer.Ordinal))
        {
            if (!seenLocales.Contains(requiredLocale))
            {
                errors.Add($"LocalizationBundles is missing required R0 locale '{requiredLocale}'.");
            }
        }
    }

    private static void ValidateAssetPathAndHash(RealmDataAssetEntry entry, string label, HashSet<string> seenPaths, List<string> errors)
    {
        if (!IsSafeRelativePath(entry.RelativePath))
        {
            errors.Add($"{label} has invalid or unsafe relative path '{entry.RelativePath}'.");
        }
        else if (!seenPaths.Add(entry.RelativePath.Replace('\\', '/')))
        {
            errors.Add($"{label} duplicates relative path '{entry.RelativePath}'.");
        }

        if (!IsValidSha256Hex(entry.Sha256))
        {
            errors.Add($"{label} has invalid SHA-256 checksum '{entry.Sha256}'.");
        }
    }

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256HexRegex();
}
