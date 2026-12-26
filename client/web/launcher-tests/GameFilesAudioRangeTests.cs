// Loose-file audio serving tests (Safari audio requires audio/ogg, audio/mp4, Accept-Ranges: bytes, and 206 Partial Content).
using System.Text;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class GameFilesAudioRangeTests
{
    private string _root = string.Empty;
    private byte[] _payload = [];

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-audio-range-{Guid.NewGuid():N}");
        var music = Path.Combine(this._root, "Music");
        Directory.CreateDirectory(music);
        this._payload = Encoding.ASCII.GetBytes("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ");
        File.WriteAllBytes(Path.Combine(music, "track.ogg"), this._payload);
        File.WriteAllBytes(Path.Combine(music, "track.opus"), this._payload);
        File.WriteAllBytes(Path.Combine(music, "track.m4a"), this._payload);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [TestCase("Music/track.ogg", "audio/ogg")]
    [TestCase("Music/track.opus", "audio/ogg")]
    [TestCase("Music/track.m4a", "audio/mp4")]
    public async Task LooseAudioFilesReturnExpectedMimeAndAcceptRanges(string relativePath, string expectedMime)
    {
        using var files = new GameFiles(this._root);
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };

        await files.ServeAsync(context, relativePath);

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(context.Response.ContentType, Is.EqualTo(expectedMime));
        Assert.That(context.Response.Headers.AcceptRanges.ToString(), Is.EqualTo("bytes"));
        Assert.That(context.Response.ContentLength, Is.EqualTo(this._payload.Length));
        Assert.That(body.ToArray(), Is.EqualTo(this._payload));
    }

    [Test]
    public async Task LooseAudioByteRangeReturns206PartialContent()
    {
        using var files = new GameFiles(this._root);
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        context.Request.Headers.Range = "bytes=0-15";

        await files.ServeAsync(context, "Music/track.ogg");

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
        Assert.That(context.Response.Headers.AcceptRanges.ToString(), Is.EqualTo("bytes"));
        Assert.That(context.Response.Headers.ContentRange.ToString(), Is.EqualTo($"bytes 0-15/{this._payload.Length}"));
        Assert.That(context.Response.ContentLength, Is.EqualTo(16));
        Assert.That(body.ToArray(), Is.EqualTo(this._payload[..16]));
    }

    [Test]
    public async Task LooseAudioSuffixRangeReturnsTailBytes()
    {
        var filePath = Path.Combine(this._root, "Music", "track.m4a");
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        context.Request.Headers.Range = "bytes=-8";

        await GameFiles.ServeLocalFileAsync(context, filePath, "audio/mp4");

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
        Assert.That(context.Response.ContentType, Is.EqualTo("audio/mp4"));
        Assert.That(context.Response.Headers.ContentRange.ToString(), Is.EqualTo($"bytes {this._payload.Length - 8}-{this._payload.Length - 1}/{this._payload.Length}"));
        Assert.That(body.ToArray(), Is.EqualTo(this._payload[^8..]));
    }

    [Test]
    public async Task LooseAudioOutOfRangeReturns416()
    {
        var filePath = Path.Combine(this._root, "Music", "track.opus");
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        context.Request.Headers.Range = $"bytes={this._payload.Length + 10}-{this._payload.Length + 20}";

        await GameFiles.ServeLocalFileAsync(context, filePath, "audio/ogg");

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status416RangeNotSatisfiable));
        Assert.That(context.Response.Headers.ContentRange.ToString(), Is.EqualTo($"bytes */{this._payload.Length}"));
    }

    [Test]
    public async Task LooseAudioIfRangeMismatchReturnsFull200()
    {
        var filePath = Path.Combine(this._root, "Music", "track.ogg");
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        context.Request.Headers.Range = "bytes=0-7";
        context.Request.Headers.IfRange = "\"stale-etag\"";

        await GameFiles.ServeLocalFileAsync(context, filePath, "audio/ogg");

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(context.Response.ContentLength, Is.EqualTo(this._payload.Length));
        Assert.That(body.ToArray(), Is.EqualTo(this._payload));
    }

    [Test]
    public async Task LooseAudioHeadReturnsHeadersWithoutBody()
    {
        var filePath = Path.Combine(this._root, "Music", "track.ogg");
        var body = new MemoryStream();
        var context = new DefaultHttpContext { Response = { Body = body } };
        context.Request.Method = HttpMethods.Head;
        context.Request.Headers.Range = "bytes=0-7";

        await GameFiles.ServeLocalFileAsync(context, filePath, "audio/ogg");

        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
        Assert.That(context.Response.ContentLength, Is.EqualTo(8));
        Assert.That(body.Length, Is.EqualTo(0));
    }

    [Test]
    public void ProgramRegistersAudioMimeTypesAndUsesServeLocalFileAsync()
    {
        var programPath = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "bridge", "Program.cs"));
        var source = File.ReadAllText(programPath);
        Assert.That(source, Does.Contain("contentTypes.Mappings[\".opus\"] = \"audio/ogg\";"));
        Assert.That(source, Does.Contain("contentTypes.Mappings[\".ogg\"] = \"audio/ogg\";"));
        Assert.That(source, Does.Contain("contentTypes.Mappings[\".m4a\"] = \"audio/mp4\";"));
        Assert.That(source, Does.Contain("GameFiles.ServeLocalFileAsync(context, local, type)"));
    }
}
