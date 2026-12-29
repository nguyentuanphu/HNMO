// <copyright file="RealmDataIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.Persistence.Initialization.RealmData;

/// <summary>Offline synthetic tests for manifest serialization, directory containment, and SHA-256 bundle verification.</summary>
[TestFixture]
internal sealed class RealmDataIntegrationTests
{
    private string _tempDir = null!;

    /// <summary>Creates an isolated temporary bundle folder.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-realmdata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Removes the temporary bundle folder.</summary>
    [TearDown]
    public void DeleteTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Manifest JSON round-trips cleanly and rejects malformed or incomplete payloads.</summary>
    [Test]
    public void ManifestSerializerRoundTripsAndRejectsInvalidJson()
    {
        var manifest = BuildManifest("s6", HashOf([1, 2, 3]), HashOf([4, 5]), HashOf([6, 7]));
        var json = RealmDataManifestSerializer.Serialize(manifest);
        var decoded = RealmDataManifestSerializer.Deserialize(json);

        Assert.Multiple(() =>
        {
            Assert.That(decoded.Season, Is.EqualTo("s6"));
            Assert.That(decoded.SchemaVersion, Is.EqualTo(1));
            Assert.That(decoded.TableCounts.Count, Is.EqualTo(manifest.TableCounts.Count));
            Assert.That(decoded.TerrainAssets, Is.EqualTo(manifest.TerrainAssets));
            Assert.That(decoded.LocalizationBundles, Is.EqualTo(manifest.LocalizationBundles));
        });

        Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize([]));
        Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("{bad"u8));
        Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("""{"season":"s6"}"""u8));
    }

    /// <summary>Serializer round-trips faithfully across all four supported seasons.</summary>
    /// <param name="season">The realm season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void ManifestSerializerRoundTripsAllFourSeasons(string season)
    {
        var manifest = BuildManifest(season, HashOf([1]), HashOf([2]), HashOf([3]));
        var decoded = RealmDataManifestSerializer.Deserialize(RealmDataManifestSerializer.Serialize(manifest));

        Assert.Multiple(() =>
        {
            Assert.That(decoded.Season, Is.EqualTo(season));
            Assert.That(decoded.SchemaVersion, Is.EqualTo(manifest.SchemaVersion));
            Assert.That(decoded.TableCounts, Is.EqualTo(manifest.TableCounts));
            Assert.That(decoded.TerrainAssets, Is.EqualTo(manifest.TerrainAssets));
            Assert.That(decoded.LocalizationBundles, Is.EqualTo(manifest.LocalizationBundles));
        });
    }

    /// <summary>Serializer strictly rejects whitespace-only, literal null, comments, trailing commas, and unmapped extra fields.</summary>
    [Test]
    public void ManifestSerializerRejectsWhitespaceNullAndExtraFields()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("   \r\n\t "u8));
            Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("null"u8));
            Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("""{"season":"s6","schemaVersion":1,"tableCounts":{},"terrainAssets":[],"localizationBundles":[],"extra":"nope"}"""u8));
            Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("""{"season":"s6",/*c*/"schemaVersion":1,"tableCounts":{},"terrainAssets":[],"localizationBundles":[]}"""u8));
            Assert.Throws<InvalidDataException>(() => RealmDataManifestSerializer.Deserialize("""{"season":"s6","schemaVersion":1,"tableCounts":{},"terrainAssets":[],"localizationBundles":[],}"""u8));
        });
    }

    /// <summary>Directory source handles missing root folders cleanly and returns false/null on unsafe paths.</summary>
    [Test]
    public void DirectoryRealmDataSourceHandlesMissingRootAndUnsafePaths()
    {
        var missingRoot = Path.Combine(this._tempDir, "does-not-exist");
        var source = new DirectoryRealmDataSource(missingRoot);

        Assert.Multiple(() =>
        {
            Assert.That(source.Exists("terrains/Terrain1.att"), Is.False);
            Assert.That(source.ReadAsset("terrains/Terrain1.att"), Is.Null);
            Assert.That(source.Exists("../escape.att"), Is.False);
            Assert.That(source.Exists("/abs/path.att"), Is.False);
            Assert.That(source.Exists(@"C:\abs\path.att"), Is.False);
            Assert.That(source.Exists("bad\0name.att"), Is.False);
            Assert.Throws<InvalidDataException>(() => source.GetManifest());
        });
    }

    /// <summary>Directory source serves contained files, blocks traversal/rooted paths, and passes full SHA-256 verification.</summary>
    [Test]
    public void DirectoryRealmDataSourceAndVerifierValidateBundle()
    {
        var terrainBytes = new byte[] { 0, 255, 255, 0 };
        var enBytes = "hello"u8.ToArray();
        var viBytes = "xin chao"u8.ToArray();
        WriteFile("terrains/Terrain1.att", terrainBytes);
        WriteFile("loc/en.json", enBytes);
        WriteFile("loc/vi.json", viBytes);

        var manifest = BuildManifest("s9", HashOf(terrainBytes), HashOf(enBytes), HashOf(viBytes));
        WriteFile(RealmDataManifestSerializer.DefaultFileName, RealmDataManifestSerializer.Serialize(manifest));

        var source = new DirectoryRealmDataSource(this._tempDir);
        var verifier = new RealmDataSourceVerifier();

        Assert.Multiple(() =>
        {
            Assert.That(verifier.Verify(source), Is.Empty);
            Assert.That(source.Exists("terrains/Terrain1.att"), Is.True);
            Assert.That(source.ReadAsset("terrains/Terrain1.att"), Is.EqualTo(terrainBytes));
            Assert.That(source.Exists("../outside.txt"), Is.False);
            Assert.That(source.ReadAsset("/etc/passwd"), Is.Null);
            Assert.That(source.ReadAsset(@"C:\Windows\win.ini"), Is.Null);
        });
    }

    /// <summary>Verifier reports tampered asset hashes, missing assets, disallowed locales, and oversized terrain files.</summary>
    [Test]
    public void VerifierReportsTamperedMissingAndOversizedAssets()
    {
        var terrainBytes = new byte[] { 1, 2, 3 };
        var enBytes = "en"u8.ToArray();
        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
            TerrainAssets = [new("terrains/Terrain1.att", HashOf([9, 9, 9]))],
            LocalizationBundles =
            [
                new("loc/en.json", HashOf(enBytes), "en"),
                new("loc/vi.json", HashOf([0]), "vi"),
                new("loc/de.json", HashOf(enBytes), "de"),
            ],
        };

        var source = new InMemoryRealmDataSource(
            manifest,
            new Dictionary<string, byte[]>
            {
                ["terrains/Terrain1.att"] = terrainBytes,
                ["loc/en.json"] = enBytes,
                ["loc/de.json"] = enBytes,
            });

        var errors = new RealmDataSourceVerifier().Verify(source);
        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Some.Contains("SHA-256 mismatch"));
            Assert.That(errors, Has.Some.Contains("is missing from the data source"));
            Assert.That(errors, Has.Some.Contains("disallowed non-R0 locale 'de'"));
        });

        var oversized = new byte[TerrainFiles.MaximumLength + 1];
        var oversizedManifest = BuildManifest("s6", HashOf(oversized), HashOf(enBytes), HashOf(enBytes));
        var oversizedSource = new InMemoryRealmDataSource(
            oversizedManifest,
            new Dictionary<string, byte[]>
            {
                ["terrains/Terrain1.att"] = oversized,
                ["loc/en.json"] = enBytes,
                ["loc/vi.json"] = enBytes,
            });
        Assert.That(new RealmDataSourceVerifier().Verify(oversizedSource), Has.Some.Contains("exceeds maximum terrain length"));
    }

    private static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static RealmDataManifest BuildManifest(string season, string terrainHash, string enHash, string viHash) => new()
    {
        Season = season,
        SchemaVersion = 1,
        TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
        TerrainAssets = [new("terrains/Terrain1.att", terrainHash)],
        LocalizationBundles =
        [
            new("loc/en.json", enHash, "en"),
            new("loc/vi.json", viHash, "vi"),
        ],
    };

    private void WriteFile(string relativePath, byte[] data)
    {
        var full = Path.Combine(this._tempDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, data);
    }
}
