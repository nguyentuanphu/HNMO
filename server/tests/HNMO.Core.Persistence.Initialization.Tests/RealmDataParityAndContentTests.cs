// <copyright file="RealmDataParityAndContentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.RealmData;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.InMemory;

/// <summary>Offline parity tests for <c>RealmData</c> sources, validators, deterministic ordering, and <see cref="TableGameContent.FromRealmDataSource"/> across all 4 realms.</summary>
[TestFixture]
internal sealed class RealmDataParityAndContentTests
{
    private static readonly byte[] DummySerial = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

    private string _tempDir = null!;

    /// <summary>Creates an isolated temporary folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-realm-parity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the temporary folder.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary><see cref="InMemoryRealmDataSource"/> rejects duplicate normalized/case-insensitive keys and copies input arrays defensively.</summary>
    [Test]
    public void InMemoryRealmDataSourceRejectsDuplicatesAndCopiesInput()
    {
        var payload = new byte[] { 10, 20, 30 };
        var manifest = BuildValidManifest("s6", payload);

        Assert.Throws<ArgumentException>(() => _ = new InMemoryRealmDataSource(
            manifest,
            new Dictionary<string, byte[]>
            {
                ["terrains/a.att"] = payload,
                ["terrains\\A.att"] = payload,
            }));

        var mutable = new byte[] { 1, 2, 3 };
        var source = new InMemoryRealmDataSource(manifest, new Dictionary<string, byte[]> { ["terrains/starter.att"] = mutable });
        mutable[0] = 99;
        var read = source.ReadAsset("terrains\\STARTER.ATT")!;
        Assert.That(read, Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    /// <summary><see cref="DirectoryRealmDataSource"/> rejects unsafe manifest paths, honors manifest overrides, and caches <c>GetManifest()</c>.</summary>
    [Test]
    public void DirectoryRealmDataSourceManifestOverrideAndCaching()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => _ = new DirectoryRealmDataSource(this._tempDir, manifestPath: "../manifest.json"));
            Assert.Throws<ArgumentException>(() => _ = new DirectoryRealmDataSource(this._tempDir, manifestPath: @"C:\manifest.json"));
        });

        var manifest = BuildValidManifest("arena", [1, 2, 3]);
        var overridden = new DirectoryRealmDataSource(this._tempDir, manifest: manifest);
        Assert.That(overridden.GetManifest(), Is.SameAs(manifest));

        var json = RealmDataManifestSerializer.Serialize(manifest);
        File.WriteAllBytes(Path.Combine(this._tempDir, RealmDataManifestSerializer.DefaultFileName), json);
        var fromDisk = new DirectoryRealmDataSource(this._tempDir);
        var first = fromDisk.GetManifest();
        var second = fromDisk.GetManifest();
        Assert.That(second, Is.SameAs(first));
    }

    /// <summary><see cref="RealmDataSourceVerifier"/> produces deterministic error ordering regardless of dictionary insertion order and is idempotent.</summary>
    [Test]
    public void VerifierErrorOrderingIsDeterministicAndIdempotent()
    {
        var keysForward = RealmDataValidator.RequiredTableKeys.Order(StringComparer.Ordinal).Skip(2).ToList();
        var keysReverse = keysForward.AsEnumerable().Reverse().ToList();

        var manifestA = BuildManifestWithTableCounts(keysForward);
        var manifestB = BuildManifestWithTableCounts(keysReverse);

        var sourceA = new InMemoryRealmDataSource(manifestA);
        var sourceB = new InMemoryRealmDataSource(manifestB);
        var verifier = new RealmDataSourceVerifier();

        var errorsA1 = verifier.Verify(sourceA);
        var errorsA2 = verifier.Verify(sourceA);
        var errorsB = verifier.Verify(sourceB);

        Assert.Multiple(() =>
        {
            Assert.That(errorsA1, Is.Not.Empty);
            Assert.That(errorsA2, Is.EqualTo(errorsA1));
            Assert.That(errorsB, Is.EqualTo(errorsA1));
            Assert.Throws<ArgumentNullException>(() => verifier.Verify(null!));
        });
    }

    /// <summary><see cref="RealmDataValidator"/> rejects duplicate terrain entries and disallowed terrain locales across all 4 realms.</summary>
    /// <param name="season">The realm key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void ValidatorRejectsDuplicateTerrainAndBadLocaleAcrossAllRealms(string season)
    {
        var hash = HashOf([1]);
        var manifest = new RealmDataManifest
        {
            Season = season,
            SchemaVersion = 1,
            TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
            TerrainAssets =
            [
                new("terrains/map1.att", hash, "fr"),
                new("terrains\\MAP1.att", hash),
            ],
            LocalizationBundles =
            [
                new("loc/en.json", hash, "en"),
                new("loc/vi.json", hash, "vi"),
            ],
        };

        var errors = new RealmDataValidator().Validate(manifest);
        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Some.Contains("disallowed locale 'fr'"));
            Assert.That(errors, Has.Some.Contains("duplicates relative path"));
        });
    }

    /// <summary><see cref="TableGameContent.FromRealmDataSource"/> loads valid synthetic tables across all 4 realms with isolation, terrain prefixing, and idempotency.</summary>
    /// <param name="season">The realm key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task TableGameContentFromRealmDataSourceLoadsAllFourRealmsAsync(string season)
    {
        var (configId, assets) = BuildSyntheticTableAssets(season);
        var manifest = BuildValidManifest(season, [0, 255, 255, 0]);
        var source = new InMemoryRealmDataSource(manifest, assets);

        var content = TableGameContent.FromRealmDataSource(source, _ => DummySerial, terrainPrefix: "terrains/");
        Assert.Multiple(() =>
        {
            Assert.That(content.IsFinished, Is.True);
            Assert.That(content.GetClientSerial("any"), Is.EqualTo(DummySerial));
        });

        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), configId);
        await content.AddToAsync(context, config, useClassicPvp: season == "classic").ConfigureAwait(false);
        content.ConnectSafezones(config);

        var map = config.Maps.Single();
        Assert.Multiple(() =>
        {
            Assert.That(map.Name.ValueInNeutralLanguage, Is.EqualTo($"Map-{season}"));
            Assert.That(map.Number, Is.EqualTo(0));
            Assert.That(map.TerrainData, Is.EqualTo(new byte[] { 0, 255, 255, 0 }));
        });

        // Re-running with a fresh provider verifies idempotency and no state leakage across realms.
        var provider2 = new InMemoryPersistenceContextProvider();
        using var context2 = provider2.CreateNewContext();
        var config2 = (GameConfiguration)context2.CreateNewWithId(typeof(GameConfiguration), configId);
        var content2 = TableGameContent.FromRealmDataSource(source, _ => DummySerial, terrainPrefix: "terrains/");
        await content2.AddToAsync(context2, config2, useClassicPvp: season == "classic").ConfigureAwait(false);
        content2.ConnectSafezones(config2);
        Assert.That(config2.Maps.Single().Name.ValueInNeutralLanguage, Is.EqualTo($"Map-{season}"));
    }

    /// <summary><see cref="TableGameContent.FromRealmDataSource"/> validates null arguments and rejects corrupt table payloads.</summary>
    [Test]
    public void TableGameContentFromRealmDataSourceRejectsNullsAndCorruptTables()
    {
        var manifest = BuildValidManifest("s6", [1]);
        var source = new InMemoryRealmDataSource(manifest);
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => TableGameContent.FromRealmDataSource(null!, _ => DummySerial));
            Assert.Throws<ArgumentNullException>(() => TableGameContent.FromRealmDataSource(source, null!));
        });

        var (_, corruptAssets) = BuildSyntheticTableAssets("s6");
        corruptAssets["GameConfiguration.json"] = "{corrupt"u8.ToArray();
        var corruptSource = new InMemoryRealmDataSource(manifest, corruptAssets);
        var content = TableGameContent.FromRealmDataSource(corruptSource, _ => DummySerial);

        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        Assert.ThrowsAsync<GameTableException>(async () => await content.AddToAsync(context, config, useClassicPvp: false).ConfigureAwait(false));
    }

    private static (Guid ConfigId, Dictionary<string, byte[]> Files) BuildSyntheticTableAssets(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        var map = context.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = $"Map-{season}";
        map.SafezoneMap = map;
        map.TerrainData = null;
        config.Maps.Add(map);

        var files = new Dictionary<string, byte[]>(GameTableWriter.Write(config), StringComparer.OrdinalIgnoreCase);
        files["terrains/Terrain1.att"] = [0, 255, 255, 0];
        return (config.GetId(), files);
    }

    private static RealmDataManifest BuildManifestWithTableCounts(List<string> keys)
    {
        var hash = HashOf([1]);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            counts[key] = -1;
        }

        return new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 0,
            TableCounts = counts,
            TerrainAssets = [new("terrains/starter.att", hash)],
            LocalizationBundles =
            [
                new("loc/en.json", hash, "en"),
                new("loc/vi.json", hash, "vi"),
            ],
        };
    }

    private static RealmDataManifest BuildValidManifest(string season, byte[] terrainBytes)
    {
        var hash = HashOf(terrainBytes);
        return new RealmDataManifest
        {
            Season = season,
            SchemaVersion = 1,
            TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
            TerrainAssets = [new("terrains/starter.att", hash)],
            LocalizationBundles =
            [
                new("loc/en.json", hash, "en"),
                new("loc/vi.json", hash, "vi"),
            ],
        };
    }

    private static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
