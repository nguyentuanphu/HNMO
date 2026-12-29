// <copyright file="RealmDataManifestSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Serializes and strictly deserializes <see cref="IRealmDataManifest"/> JSON documents (<c>manifest.json</c>).</summary>
public static class RealmDataManifestSerializer
{
    /// <summary>The default manifest file name inside a realm data bundle folder.</summary>
    public const string DefaultFileName = "manifest.json";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Serializes <paramref name="manifest"/> to UTF-8 JSON bytes.</summary>
    /// <param name="manifest">The manifest to serialize.</param>
    /// <returns>UTF-8 JSON payload bytes.</returns>
    public static byte[] Serialize(IRealmDataManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(
            new ManifestDto
            {
                Season = manifest.Season,
                SchemaVersion = manifest.SchemaVersion,
                TableCounts = manifest.TableCounts?.ToDictionary(static kv => kv.Key, static kv => kv.Value, StringComparer.Ordinal),
                TerrainAssets = manifest.TerrainAssets?.ToList(),
                LocalizationBundles = manifest.LocalizationBundles?.ToList(),
            },
            WriteOptions);
    }

    /// <summary>Deserializes a UTF-8 JSON payload into a <see cref="RealmDataManifest"/>, rejecting malformed or incomplete documents.</summary>
    /// <param name="json">UTF-8 JSON bytes.</param>
    /// <returns>The deserialized manifest.</returns>
    /// <exception cref="InvalidDataException">The JSON payload is invalid or missing required fields.</exception>
    public static RealmDataManifest Deserialize(ReadOnlySpan<byte> json)
    {
        if (json.IsEmpty)
        {
            throw new InvalidDataException("Realm data manifest JSON payload is empty.");
        }

        ManifestDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ManifestDto>(json, ReadOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Realm data manifest JSON is malformed: {ex.Message}", ex);
        }

        if (dto is null)
        {
            throw new InvalidDataException("Realm data manifest JSON deserialized to null.");
        }

        if (dto.Season is null
            || dto.SchemaVersion is null
            || dto.TableCounts is null
            || dto.TerrainAssets is null
            || dto.LocalizationBundles is null)
        {
            throw new InvalidDataException("Realm data manifest JSON is missing one or more required fields (season, schemaVersion, tableCounts, terrainAssets, localizationBundles).");
        }

        return new RealmDataManifest
        {
            Season = dto.Season,
            SchemaVersion = dto.SchemaVersion.Value,
            TableCounts = dto.TableCounts,
            TerrainAssets = dto.TerrainAssets,
            LocalizationBundles = dto.LocalizationBundles,
        };
    }

    /// <summary>Reads and deserializes a manifest from <paramref name="source"/>.</summary>
    /// <param name="source">The realm data source.</param>
    /// <param name="manifestPath">Bundle-relative manifest path (defaults to <see cref="DefaultFileName"/>).</param>
    /// <returns>The deserialized manifest.</returns>
    /// <exception cref="InvalidDataException">The manifest file is missing, invalid, or incomplete.</exception>
    public static RealmDataManifest ReadFromSource(IRealmDataSource source, string manifestPath = DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(source);
        var bytes = source.ReadAsset(manifestPath)
            ?? throw new InvalidDataException($"Realm data manifest '{manifestPath}' was not found.");
        return Deserialize(bytes);
    }

    private sealed class ManifestDto
    {
        public string? Season { get; set; }

        public int? SchemaVersion { get; set; }

        public Dictionary<string, int>? TableCounts { get; set; }

        public List<RealmDataAssetEntry>? TerrainAssets { get; set; }

        public List<RealmDataAssetEntry>? LocalizationBundles { get; set; }
    }
}
