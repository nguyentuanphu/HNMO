using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class S9InterfaceAssetEndpointTests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-s9gfx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(this._root, "Interface", "GFx"));
        File.WriteAllBytes(Path.Combine(this._root, "Interface", "GFx", "MainFrame.ozg"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(this._root, "Interface", "GFx", "MainFrame_I1.ozd"), [5, 6, 7, 8, 9]);
        File.WriteAllText(Path.Combine(this._root, "Interface", "GFx", "secret.txt"), "nope");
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
    public async Task ServesOzgAndOzdWhenS9PackIsPresent()
    {
        using var s9 = new GameFiles(this._root);

        foreach (var (file, expected) in new[] { ("MainFrame.ozg", new byte[] { 1, 2, 3, 4 }), ("MainFrame_I1.ozd", new byte[] { 5, 6, 7, 8, 9 }) })
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            await S9InterfaceAssetEndpoint.HandleAsync(ctx, s9, file);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK), file);
            Assert.That(body.ToArray(), Is.EqualTo(expected), file);
        }
    }

    [Test]
    public async Task Returns404WhenS9PackIsAbsent()
    {
        var ctx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await S9InterfaceAssetEndpoint.HandleAsync(ctx, null, "MainFrame.ozg");
        Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
    }

    [TestCase("../secret.ozg")]
    [TestCase("sub/MainFrame.ozg")]
    [TestCase("sub\\MainFrame.ozg")]
    [TestCase("%2e%2e/MainFrame.ozg")]
    [TestCase("secret.txt")]
    [TestCase("MainFrame.bmd")]
    [TestCase("")]
    public async Task RejectsTraversalAndNonGfxExtensions(string fileName)
    {
        using var s9 = new GameFiles(this._root);
        var ctx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await S9InterfaceAssetEndpoint.HandleAsync(ctx, s9, fileName);
        Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound), fileName);
    }

    [Test]
    public async Task RejectsOversizedAsset()
    {
        using var s9 = new GameFiles(this._root);
        var ctx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await S9InterfaceAssetEndpoint.HandleAsync(ctx, s9, "MainFrame_I1.ozd", maxBytes: 4);
        Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
    }

    [Test]
    public async Task ServesNaviMapOzpAsPngWhenS9PackIsPresent()
    {
        var naviDir = Path.Combine(this._root, "Interface", "GFx", "NaviMap");
        Directory.CreateDirectory(naviDir);
        File.WriteAllBytes(Path.Combine(naviDir, "Navimap01.OZP"), [10, 20, 30, 40]);

        using var s9 = new GameFiles(this._root);
        var body = new MemoryStream();
        var ctx = new DefaultHttpContext { Response = { Body = body } };
        await S9InterfaceAssetEndpoint.HandleNaviMapAsync(ctx, s9, "Navimap01.png");
        Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(body.ToArray(), Is.EqualTo(new byte[] { 10, 20, 30, 40 }));
    }

    [TestCase("../Navimap01.png")]
    [TestCase("sub/Navimap01.png")]
    [TestCase("secret.txt")]
    [TestCase("")]
    public async Task NaviMapRejectsTraversalAndInvalidExtensions(string fileName)
    {
        using var s9 = new GameFiles(this._root);
        var ctx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await S9InterfaceAssetEndpoint.HandleNaviMapAsync(ctx, s9, fileName);
        Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound), fileName);
    }
}
