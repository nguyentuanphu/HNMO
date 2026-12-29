// <copyright file="RealmDataScaffoldingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Security.Cryptography;
using HNMO.Persistence.Initialization.RealmData;

/// <summary>Unit and structural tests for clean-room realm data manifest, source, and validator scaffolding.</summary>
[TestFixture]
internal sealed class RealmDataScaffoldingTests
{
    private static readonly string ValidHashA = new('a', 64);
    private static readonly string ValidHashB = new string('0', 63) + "F";
    private static readonly string ValidHashC = new('1', 64);

    private readonly RealmDataValidator _validator = new();

    /// <summary>Valid synthetic manifests pass validation for all four realms without <c>HNMO_GAME_DATA</c>.</summary>
    /// <param name="season">The realm season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void ValidSyntheticManifestPassesForAllFourRealms(string season)
    {
        var manifest = CreateValidManifest(season);
        var errors = this._validator.Validate(manifest);
        Assert.That(errors, Is.Empty);
    }

    /// <summary>Unsupported or improperly cased season keys are rejected.</summary>
    /// <param name="season">The invalid season value.</param>
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("S6")]
    [TestCase("s10")]
    [TestCase("unknown")]
    public void InvalidSeasonIsRejected(string season)
    {
        var manifest = CreateValidManifest(season);
        var errors = this._validator.Validate(manifest);
        Assert.That(errors, Has.Some.Contains("Unsupported season"));
    }

    /// <summary>Non-positive schema versions are rejected.</summary>
    /// <param name="schemaVersion">The invalid schema version.</param>
    [TestCase(0)]
    [TestCase(-3)]
    public void NonPositiveSchemaVersionIsRejected(int schemaVersion)
    {
        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = schemaVersion,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new("terrains/starter.att", ValidHashA)],
            LocalizationBundles = CreateValidLocales(),
        };

        Assert.That(this._validator.Validate(manifest), Has.Some.Contains("SchemaVersion"));
    }

    /// <summary>Missing required table keys and negative row counts are reported.</summary>
    [Test]
    public void MissingTableKeysAndNegativeCountsAreRejected()
    {
        var counts = CreateRequiredTableCounts();
        var removedKey = counts.Keys.First();
        counts.Remove(removedKey);
        var negativeKey = counts.Keys.First();
        counts[negativeKey] = -1;

        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = counts,
            TerrainAssets = [new("terrains/starter.att", ValidHashA)],
            LocalizationBundles = CreateValidLocales(),
        };

        var errors = this._validator.Validate(manifest);
        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Some.Contains($"Missing required table key '{removedKey}'"));
            Assert.That(errors, Has.Some.Contains($"Table '{negativeKey}' has negative row count -1"));
        });
    }

    /// <summary>Path traversal, rooted paths, drive prefixes, and null bytes are rejected in asset paths.</summary>
    /// <param name="badPath">The unsafe relative path.</param>
    [TestCase("")]
    [TestCase("../escape.att")]
    [TestCase("terrains/../../secret.att")]
    [TestCase("terrains\\..\\secret.att")]
    [TestCase("/etc/passwd.att")]
    [TestCase("\\server\\share\\map.att")]
    [TestCase("C:\\maps\\map.att")]
    [TestCase("C:relative.att")]
    [TestCase("terrains/bad\0name.att")]
    public void UnsafePathsAreRejected(string badPath)
    {
        Assert.That(RealmDataValidator.IsSafeRelativePath(badPath), Is.False);

        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new(badPath, ValidHashA)],
            LocalizationBundles = CreateValidLocales(),
        };

        Assert.That(this._validator.Validate(manifest), Has.Some.Contains("invalid or unsafe relative path"));
    }

    /// <summary>Terrain entries must be non-empty, unique, and end with <c>.att</c>.</summary>
    [Test]
    public void TerrainAssetConstraintsAreEnforced()
    {
        var empty = new RealmDataManifest
        {
            Season = "arena",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [],
            LocalizationBundles = CreateValidLocales(),
        };
        Assert.That(this._validator.Validate(empty), Has.Some.Contains("TerrainAssets must contain at least one"));

        var badExtAndDup = new RealmDataManifest
        {
            Season = "arena",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets =
            [
                new("terrains/a.att", ValidHashA),
                new("terrains\\A.att", ValidHashB),
                new("terrains/not_terrain.bin", ValidHashC),
            ],
            LocalizationBundles = CreateValidLocales(),
        };

        var errors = this._validator.Validate(badExtAndDup);
        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Some.Contains("duplicates relative path"));
            Assert.That(errors, Has.Some.Contains("must end with '.att'"));
        });
    }

    /// <summary>Non-R0 locales such as <c>de</c> and <c>zh-CN</c> are rejected and both EN and VI are required.</summary>
    /// <param name="badLocale">The disallowed locale code.</param>
    [TestCase("de")]
    [TestCase("zh-CN")]
    [TestCase("zh-cn")]
    [TestCase("fr")]
    public void NonR0LocalesAreRejected(string badLocale)
    {
        var manifest = new RealmDataManifest
        {
            Season = "s9",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new("terrains/starter.att", ValidHashA)],
            LocalizationBundles =
            [
                new("locales/en.json", ValidHashB, "en"),
                new("locales/vi.json", ValidHashC, "vi"),
                new($"locales/{badLocale}.json", ValidHashA, badLocale),
            ],
        };

        Assert.That(this._validator.Validate(manifest), Has.Some.Contains($"disallowed non-R0 locale '{badLocale}'"));
    }

    /// <summary>Missing required EN or VI localization bundle is rejected.</summary>
    [Test]
    public void MissingRequiredR0LocaleIsRejected()
    {
        var manifest = new RealmDataManifest
        {
            Season = "classic",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new("terrains/starter.att", ValidHashA)],
            LocalizationBundles = [new("locales/en.json", ValidHashB, "en")],
        };

        Assert.That(this._validator.Validate(manifest), Has.Some.Contains("missing required R0 locale 'vi'"));
    }

    /// <summary>Invalid SHA-256 checksum formats are rejected.</summary>
    /// <param name="badHash">The malformed digest string.</param>
    [TestCase("")]
    [TestCase("abc123")]
    [TestCase("g111111111111111111111111111111111111111111111111111111111111111")]
    [TestCase("00000000000000000000000000000000000000000000000000000000000000000")]
    public void BadChecksumFormatIsRejected(string badHash)
    {
        Assert.That(RealmDataValidator.IsValidSha256Hex(badHash), Is.False);

        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new("terrains/starter.att", badHash)],
            LocalizationBundles = CreateValidLocales(),
        };

        Assert.That(this._validator.Validate(manifest), Has.Some.Contains("invalid SHA-256 checksum"));
    }

    /// <summary><see cref="InMemoryRealmDataSource"/> serves synthetic bytes defensively without touching disk or <c>HNMO_GAME_DATA</c>.</summary>
    [Test]
    public void InMemoryRealmDataSourceServesSyntheticAssetsSafely()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var sha = Convert.ToHexStringLower(SHA256.HashData(payload));
        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = CreateRequiredTableCounts(),
            TerrainAssets = [new("terrains/starter.att", sha)],
            LocalizationBundles = CreateValidLocales(),
        };

        Assert.That(this._validator.Validate(manifest), Is.Empty);
        var source = new InMemoryRealmDataSource(manifest, new Dictionary<string, byte[]> { ["terrains/starter.att"] = payload });

        Assert.Multiple(() =>
        {
            Assert.That(source.GetManifest(), Is.SameAs(manifest));
            Assert.That(source.Exists("terrains/starter.att"), Is.True);
            Assert.That(source.Exists("terrains\\starter.att"), Is.True);
            Assert.That(source.Exists("../terrains/starter.att"), Is.False);
            Assert.That(source.ReadAsset("../terrains/starter.att"), Is.Null);
            Assert.That(source.ReadAsset("missing.att"), Is.Null);
        });

        var read = source.ReadAsset("terrains/starter.att")!;
        Assert.That(read, Is.EqualTo(payload));
        read[0] = 99;
        Assert.That(source.ReadAsset("terrains/starter.att")![0], Is.EqualTo(1));

        Assert.Throws<ArgumentException>(() => _ = new InMemoryRealmDataSource(manifest, new Dictionary<string, byte[]> { ["../bad.att"] = payload }));
    }

    private static RealmDataManifest CreateValidManifest(string season) => new()
    {
        Season = season,
        SchemaVersion = 1,
        TableCounts = CreateRequiredTableCounts(),
        TerrainAssets = [new("terrains/starter.att", ValidHashA)],
        LocalizationBundles = CreateValidLocales(),
    };

    private static Dictionary<string, int> CreateRequiredTableCounts()
        => RealmDataValidator.RequiredTableKeys.ToDictionary(static key => key, static _ => 0, StringComparer.Ordinal);

    private static RealmDataAssetEntry[] CreateValidLocales() =>
    [
        new("locales/en.json", ValidHashB, "en"),
        new("locales/vi.json", ValidHashC, "vi"),
    ];
}
