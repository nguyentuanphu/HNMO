using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class S9Ktx2RouteTests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-s9ktx2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(this._root, "World92"));
        File.WriteAllBytes(Path.Combine(this._root, "World92", "TileGrass.ozj"), new byte[32]);
        File.WriteAllBytes(Path.Combine(this._root, "World92", "Water.ozt"), new byte[16]);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Test]
    public void DetectsLooseSourceTexturesForKtx2Requests()
    {
        using var s9 = new GameFiles(this._root);

        Assert.That(s9.HasSourceTextureForKtx2("World92/TileGrass.ktx2"), Is.True);
        Assert.That(s9.HasSourceTextureForKtx2("World92/Water.ktx2"), Is.True);
        Assert.That(s9.HasSourceTextureForKtx2("World92/Missing.ktx2"), Is.False);
        Assert.That(s9.HasSourceTextureForKtx2("World92/TileGrass.ozj"), Is.False);
    }

    [Test]
    public void DetectsPackedSourceTexturesForKtx2Requests()
    {
        var packDir = Path.Combine(this._root, "packs");
        DataPackArchive.BuildPacks(this._root, packDir, allowlistPath: null);
        Directory.Delete(Path.Combine(this._root, "World92"), recursive: true);

        using var s9 = new GameFiles(this._root);

        Assert.That(s9.UsingPacks, Is.True);
        Assert.That(s9.HasSourceTextureForKtx2("World92/TileGrass.ktx2"), Is.True);
        Assert.That(s9.HasSourceTextureForKtx2("World92/Water.ktx2"), Is.True);
        Assert.That(s9.HasSourceTextureForKtx2("World92/Missing.ktx2"), Is.False);

        var listed = s9.ListRelativePaths();
        Assert.That(listed, Does.Contain("world92/tilegrass.ozj"));
        Assert.That(listed, Does.Contain("world92/water.ozt"));
    }
}
