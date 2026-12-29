// <copyright file="GameContentFolderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.Persistence.Initialization.RealmData;

/// <summary>Offline synthetic tests for <see cref="GameContentFolder"/> manifest verification and legacy fallback.</summary>
[TestFixture]
internal sealed class GameContentFolderTests
{
    private string _tempRoot = null!;

    /// <summary>Creates a clean temporary root folder.</summary>
    [SetUp]
    public void CreateTempRoot()
    {
        this._tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-gcf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempRoot);
    }

    /// <summary>Deletes the temporary root folder.</summary>
    [TearDown]
    public void DeleteTempRoot()
    {
        if (Directory.Exists(this._tempRoot))
        {
            Directory.Delete(this._tempRoot, recursive: true);
        }
    }

    /// <summary>A manifested bundle passes verification and validates client serial SHA-256 hashes.</summary>
    [Test]
    public void ManifestedBundleVerifiesAndLoadsClientSerial()
    {
        var serial = new byte[] { 1, 2, 3, 4, 5, 6 };
        var serialHash = HashOf(serial);
        WriteFile($"clients/{serialHash}.bin", serial);

        var terrain = new byte[] { 0, 255, 255, 0 };
        var en = "en"u8.ToArray();
        var vi = "vi"u8.ToArray();
        WriteFile("s6/Terrain1.att", terrain);
        WriteFile("s6/loc/en.json", en);
        WriteFile("s6/loc/vi.json", vi);

        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
            TerrainAssets = [new("Terrain1.att", HashOf(terrain))],
            LocalizationBundles =
            [
                new("loc/en.json", HashOf(en), "en"),
                new("loc/vi.json", HashOf(vi), "vi"),
            ],
        };
        WriteFile("s6/manifest.json", RealmDataManifestSerializer.Serialize(manifest));

        var content = new GameContentFolder(this._tempRoot).GetContent("s6");
        Assert.Multiple(() =>
        {
            Assert.That(content.IsFinished, Is.True);
            Assert.That(content.GetClientSerial(serialHash), Is.EqualTo(serial));
        });
    }

    /// <summary>A tampered manifested bundle throws <see cref="StartupCancelledException"/>.</summary>
    [Test]
    public void TamperedManifestedBundleIsRejected()
    {
        var en = "en"u8.ToArray();
        var vi = "vi"u8.ToArray();
        WriteFile("s6/Terrain1.att", [9, 9, 9]);
        WriteFile("s6/loc/en.json", en);
        WriteFile("s6/loc/vi.json", vi);

        var manifest = new RealmDataManifest
        {
            Season = "s6",
            SchemaVersion = 1,
            TableCounts = RealmDataValidator.RequiredTableKeys.ToDictionary(static k => k, static _ => 0, StringComparer.Ordinal),
            TerrainAssets = [new("Terrain1.att", HashOf([1, 2, 3]))],
            LocalizationBundles =
            [
                new("loc/en.json", HashOf(en), "en"),
                new("loc/vi.json", HashOf(vi), "vi"),
            ],
        };
        WriteFile("s6/manifest.json", RealmDataManifestSerializer.Serialize(manifest));

        Assert.Throws<StartupCancelledException>(() => new GameContentFolder(this._tempRoot).GetContent("s6"));
    }

    /// <summary>Legacy unmanifested folders remain supported and reject mismatched client serial hashes.</summary>
    [Test]
    public void LegacyUnmanifestedFolderRemainsSupported()
    {
        var serial = new byte[] { 10, 20, 30 };
        var serialHash = HashOf(serial);
        Directory.CreateDirectory(Path.Combine(this._tempRoot, "classic"));
        WriteFile($"clients/{serialHash}.bin", serial);

        var content = new GameContentFolder(this._tempRoot).GetContent("classic");
        Assert.That(content.GetClientSerial(serialHash), Is.EqualTo(serial));

        WriteFile($"clients/{serialHash}.bin", [99, 99, 99]);
        Assert.Throws<StartupCancelledException>(() => content.GetClientSerial(serialHash));
    }

    private static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private void WriteFile(string relativePath, byte[] data)
    {
        var full = Path.Combine(this._tempRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, data);
    }
}
