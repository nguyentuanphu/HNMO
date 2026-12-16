// <copyright file="ServerLogoLoaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NUnit.Framework;

/// <summary>
/// Regression tests for safe server logo downloading, streaming caps, redirect validation,
/// image dimension guards, LRU bitmap lifecycle, and non-blocking MainForm behavior.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class ServerLogoLoaderTests
{
    [Test]
    public async Task D1_ValidUpTo512KiBSucceeds_AndContentLengthOver512KiBRejectedEarlyAsync()
    {
        var exact512KiB = CreateExactSizeBmp(ServerLogoLoader.DefaultMaxLogoBytes, Color.SeaGreen);
        var tooLargeBytesRead = false;

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            if (req.Path == "/exact512.bmp")
            {
                await WriteHttpResponseAsync(
                    stream,
                    "200 OK",
                    "image/bmp",
                    exact512KiB.Length,
                    exact512KiB,
                    ct).ConfigureAwait(false);
            }
            else if (req.Path == "/too-big-header.png")
            {
                var headers = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {ServerLogoLoader.DefaultMaxLogoBytes + 1}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(headers, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                try
                {
                    // Delay slightly before writing payload so client closes right after reading headers.
                    await Task.Delay(250, ct).ConfigureAwait(false);
                    var chunk = new byte[64 * 1024];
                    for (var i = 0; i < 9; i++)
                    {
                        await stream.WriteAsync(chunk, ct).ConfigureAwait(false);
                        await stream.FlushAsync(ct).ConfigureAwait(false);
                    }

                    tooLargeBytesRead = true;
                }
                catch (Exception)
                {
                    // Expected when client aborts/closes upon inspecting Content-Length.
                }
            }
        }).ConfigureAwait(false);

        using var loader = new ServerLogoLoader();
        using var okBmp = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/exact512.bmp").ConfigureAwait(false);
        Assert.That(okBmp, Is.Not.Null);
        Assert.That(okBmp!.Width, Is.GreaterThan(0));
        Assert.That(okBmp.Height, Is.GreaterThan(0));

        using var rejected = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/too-big-header.png").ConfigureAwait(false);
        Assert.That(rejected, Is.Null);
        Assert.That(tooLargeBytesRead, Is.False);
    }

    [Test]
    public async Task D2_ChunkedStreamOver512KiBWithoutContentLength_AbortedMidStreamAsync()
    {
        var bytesWrittenByServer = 0;
        var chunkPayload = new byte[32 * 1024];

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            var header = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(header, ct).ConfigureAwait(false);

            var chunkHeader = Encoding.ASCII.GetBytes($"{chunkPayload.Length:x}\r\n");
            var crlf = "\r\n"u8.ToArray();
            try
            {
                // Attempt to push 4 MiB total; client must abort shortly after 512 KiB.
                for (var i = 0; i < 128; i++)
                {
                    await stream.WriteAsync(chunkHeader, ct).ConfigureAwait(false);
                    await stream.WriteAsync(chunkPayload, ct).ConfigureAwait(false);
                    await stream.WriteAsync(crlf, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    bytesWrittenByServer += chunkPayload.Length;
                    await Task.Delay(5, ct).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // Expected socket reset once client closes early.
            }
        }).ConfigureAwait(false);

        using var loader = new ServerLogoLoader();
        using var result = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/chunked.png").ConfigureAwait(false);
        Assert.That(result, Is.Null);
        Assert.That(bytesWrittenByServer, Is.LessThan(2 * 1024 * 1024));
    }

    [Test]
    public async Task D3_SlowBody_RespectsOverallDeadlineAndDefault10SecondBudgetAsync()
    {
        Assert.That(ServerLogoLoader.DefaultTimeout, Is.EqualTo(TimeSpan.FromSeconds(10)));

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            var header = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: 1024\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(header, ct).ConfigureAwait(false);
            await stream.WriteAsync(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }).ConfigureAwait(false);

        using var loader = new ServerLogoLoader(timeout: TimeSpan.FromMilliseconds(350));
        var sw = Stopwatch.StartNew();
        using var result = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/slow.png").ConfigureAwait(false);
        sw.Stop();

        Assert.That(result, Is.Null);
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3)));
    }

    [Test]
    public async Task D4_Redirects_ValidatedPerHop_MaxHopsEnforced_AndUnsafeRejectedAsync()
    {
        var validPng = CreatePngBytes(16, 16, Color.DodgerBlue);

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            switch (req.Path)
            {
                case "/redir-ok":
                    await WriteRedirectAsync(stream, "/hop-1", ct).ConfigureAwait(false);
                    break;
                case "/hop-1":
                    await WriteRedirectAsync(stream, "/hop-2", ct).ConfigureAwait(false);
                    break;
                case "/hop-2":
                    await WriteRedirectAsync(stream, "/final.png", ct).ConfigureAwait(false);
                    break;
                case "/redir-too-many":
                    await WriteRedirectAsync(stream, "/hop-a", ct).ConfigureAwait(false);
                    break;
                case "/hop-a":
                    await WriteRedirectAsync(stream, "/hop-b", ct).ConfigureAwait(false);
                    break;
                case "/hop-b":
                    await WriteRedirectAsync(stream, "/hop-c", ct).ConfigureAwait(false);
                    break;
                case "/hop-c":
                    await WriteRedirectAsync(stream, "/final.png", ct).ConfigureAwait(false);
                    break;
                case "/redir-http-remote":
                    await WriteRedirectAsync(stream, "http://evil.example/logo.png", ct).ConfigureAwait(false);
                    break;
                case "/redir-proto-rel":
                    await WriteRedirectAsync(stream, "//evil.example/logo.png", ct).ConfigureAwait(false);
                    break;
                case "/redir-file":
                    await WriteRedirectAsync(stream, "file:///C:/secret.png", ct).ConfigureAwait(false);
                    break;
                case "/final.png":
                    await WriteHttpResponseAsync(stream, "200 OK", "image/png", validPng.Length, validPng, ct).ConfigureAwait(false);
                    break;
            }
        }).ConfigureAwait(false);

        using var loader = new ServerLogoLoader();

        // 3 valid relative hops (<= max 3) succeed.
        using var ok = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/redir-ok").ConfigureAwait(false);
        Assert.That(ok, Is.Not.Null);
        Assert.That(ok!.Width, Is.EqualTo(16));

        // 4 hops (> max 3) fails closed.
        using var tooMany = await loader.FetchAndDecodeAsync($"{server.BaseUrl}/redir-too-many").ConfigureAwait(false);
        Assert.That(tooMany, Is.Null);

        // Unsafe destinations fail closed without following.
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/redir-http-remote").ConfigureAwait(false), Is.Null);
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/redir-proto-rel").ConfigureAwait(false), Is.Null);
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/redir-file").ConfigureAwait(false), Is.Null);

        // HTTPS -> HTTP loopback downgrade redirect fails closed.
        using var downgradeHandler = new RedirectStubHandler("http://127.0.0.1:8080/logo.png", validPng);
        using var downgradeLoader = new ServerLogoLoader(downgradeHandler);
        Assert.That(await downgradeLoader.FetchAndDecodeAsync("https://play.example.com/logo.png").ConfigureAwait(false), Is.Null);
        Assert.That(downgradeHandler.Requests.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task D5_InvalidAndOversizedImagesRejected_AndLruCacheEvictsAndDisposesSafelyAsync()
    {
        var oversizedPngHeader = CreateFakePngHeaderWithDimensions(2048, 2048);
        var oversizedBmpHeader = CreateFakeBmpHeaderWithDimensions(1025, 16);
        var corruptBytes = Encoding.UTF8.GetBytes("not-actually-an-image-payload");

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            var body = req.Path switch
            {
                "/huge-png" => oversizedPngHeader,
                "/huge-bmp" => oversizedBmpHeader,
                _ => corruptBytes,
            };
            await WriteHttpResponseAsync(stream, "200 OK", "image/png", body.Length, body, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);

        using var loader = new ServerLogoLoader();
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/huge-png").ConfigureAwait(false), Is.Null);
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/huge-bmp").ConfigureAwait(false), Is.Null);
        Assert.That(await loader.FetchAndDecodeAsync($"{server.BaseUrl}/corrupt").ConfigureAwait(false), Is.Null);

        // Bounded LRU cache at 32 entries: oldest unused entry gets disposed, while actively displayed one stays alive.
        var inserted = new List<Bitmap>();
        Bitmap? activeBitmap = null;
        try
        {
            for (var i = 0; i < ServerLogoLoader.DefaultMaxCacheEntries + 4; i++)
            {
                var bmp = new Bitmap(8, 8);
                inserted.Add(bmp);
                if (i == 1)
                {
                    activeBitmap = bmp;
                }

                loader.StoreInCache(
                    $"https://cdn.example.com/logo-{i}.png",
                    bmp,
                    img => ReferenceEquals(img, activeBitmap));
            }

            Assert.That(loader.CachedCount, Is.EqualTo(ServerLogoLoader.DefaultMaxCacheEntries));

            // Entry 0 was evicted and NOT active -> disposed.
            Assert.Throws<ArgumentException>(() => _ = inserted[0].Width);

            // Entry 1 was evicted but actively displayed -> NOT prematurely disposed while displayed.
            Assert.That(activeBitmap!.Width, Is.EqualTo(8));
        }
        finally
        {
            activeBitmap?.Dispose();
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public async Task D6_MainForm_LogoDoesNotBlockRefresh_AndSlowServerADoesNotOverwriteFastServerBAsync()
    {
        var redPng = CreatePngBytes(12, 12, Color.Red);
        var bluePng = CreatePngBytes(12, 12, Color.Blue);
        var allowSlowLogo = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = await LoopbackHttpServer.StartAsync(async (req, stream, ct) =>
        {
            switch (req.Path)
            {
                case "/a/api/website/launcher-info":
                {
                    var json = Encoding.UTF8.GetBytes("{\"serverId\":\"a\",\"name\":\"Server A\",\"logoUrl\":\"/a/slow.png\",\"status\":\"online\",\"connectPort\":44406}");
                    await WriteHttpResponseAsync(stream, "200 OK", "application/json", json.Length, json, ct).ConfigureAwait(false);
                    break;
                }

                case "/b/api/website/launcher-info":
                {
                    var json = Encoding.UTF8.GetBytes("{\"serverId\":\"b\",\"name\":\"Server B\",\"logoUrl\":\"/b/fast.png\",\"status\":\"online\",\"connectPort\":44407}");
                    await WriteHttpResponseAsync(stream, "200 OK", "application/json", json, ct).ConfigureAwait(false);
                    break;
                }

                case "/a/slow.png":
                {
                    using var reg = ct.Register(() => allowSlowLogo.TrySetCanceled());
                    try
                    {
                        await allowSlowLogo.Task.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    await WriteHttpResponseAsync(stream, "200 OK", "image/png", redPng.Length, redPng, ct).ConfigureAwait(false);
                    break;
                }

                case "/b/fast.png":
                {
                    await WriteHttpResponseAsync(stream, "200 OK", "image/png", bluePng.Length, bluePng, ct).ConfigureAwait(false);
                    break;
                }
            }
        }).ConfigureAwait(false);

        using var logoLoader = new ServerLogoLoader(timeout: TimeSpan.FromSeconds(5));
        using var portalHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var serverA = new SavedServerEntry
        {
            ServerId = "a",
            Name = "Server A",
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = $"{server.BaseUrl}/a",
            LogoUrl = $"{server.BaseUrl}/a/slow.png",
        };
        var serverB = new SavedServerEntry
        {
            ServerId = "b",
            Name = "Server B",
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = $"{server.BaseUrl}/b",
            LogoUrl = $"{server.BaseUrl}/b/fast.png",
        };

        using var form = new MainForm(null, logoLoader, portalHttp);
        form.SetServersForTest(new[] { serverA, serverB }, selectedIndex: 0);

        // 1. Refreshing Server A returns promptly without blocking on /a/slow.png.
        var sw = Stopwatch.StartNew();
        await form.RefreshServerDetailsInMemoryAsync(serverA).ConfigureAwait(true);
        sw.Stop();
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));

        // 2. Switch to Server B and load its fast blue logo while Server A's slow red logo is cancelled/delayed.
        form.SetServersForTest(new[] { serverA, serverB }, selectedIndex: 1);
        await form.RefreshServerDetailsInMemoryAsync(serverB).ConfigureAwait(true);

        // Pump UI message loop briefly so fast blue logo paints.
        var waitUntil = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < waitUntil && !logoLoader.TryGetCached(serverB.LogoUrl!, out _))
        {
            Application.DoEvents();
            await Task.Delay(25).ConfigureAwait(true);
        }

        Application.DoEvents();
        allowSlowLogo.TrySetResult(true);
        await Task.Delay(150).ConfigureAwait(true);
        Application.DoEvents();

        Assert.That(form.CurrentServerLogoImage, Is.InstanceOf<Bitmap>());
        var displayed = (Bitmap)form.CurrentServerLogoImage!;
        var pixel = displayed.GetPixel(displayed.Width / 2, displayed.Height / 2);
        Assert.That(pixel.B, Is.GreaterThan(200), "Selected Server B's blue logo must not be overwritten by slow Server A.");
        Assert.That(pixel.R, Is.LessThan(50));
    }

    private static Task WriteHttpResponseAsync(
        Stream stream,
        string status,
        string contentType,
        byte[] body,
        CancellationToken ct) =>
        WriteHttpResponseAsync(stream, status, contentType, body.Length, body, ct);

    private static async Task WriteHttpResponseAsync(
        Stream stream,
        string status,
        string contentType,
        int contentLength,
        byte[] body,
        CancellationToken ct)
    {
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {contentLength}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteRedirectAsync(Stream stream, string location, CancellationToken ct)
    {
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static byte[] CreatePngBytes(int width, int height, Color fill)
    {
        using var bmp = new Bitmap(width, height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(fill);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static byte[] CreateExactSizeBmp(int exactBytes, Color fill)
    {
        // Uncompressed 32-bpp BMP: 2048-byte header offset + 512 * 255 * 4 = 524,288 bytes exact.
        const int offset = 2048;
        const int imgW = 512;
        const int imgH = 255;
        var bytes = new byte[exactBytes];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2, 4), exactBytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(10, 4), offset);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18, 4), imgW);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22, 4), imgH);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28, 2), 32);
        for (var i = offset; i + 3 < exactBytes; i += 4)
        {
            bytes[i] = fill.B;
            bytes[i + 1] = fill.G;
            bytes[i + 2] = fill.R;
            bytes[i + 3] = fill.A;
        }

        return bytes;
    }

    private static byte[] CreateFakePngHeaderWithDimensions(int width, int height)
    {
        var bytes = new byte[32];
        byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        sig.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        Encoding.ASCII.GetBytes("IHDR").CopyTo(bytes, 12);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    private static byte[] CreateFakeBmpHeaderWithDimensions(int width, int height)
    {
        var bytes = new byte[64];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22, 4), height);
        return bytes;
    }

    private sealed class RedirectStubHandler(string redirectLocation, byte[] finalPayload) : HttpMessageHandler
    {
        public List<Uri?> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request.RequestUri);
            if (this.Requests.Count == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.TryAddWithoutValidation("Location", redirectLocation);
                return Task.FromResult(redirect);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(finalPayload),
            });
        }
    }

    private sealed class LoopbackHttpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;

        private LoopbackHttpServer(TcpListener listener, Func<(string Method, string Path), Stream, CancellationToken, Task> handler)
        {
            this._listener = listener;
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            this.BaseUrl = $"http://127.0.0.1:{port}";
            this._acceptLoop = Task.Run(() => this.AcceptAsync(handler));
        }

        public string BaseUrl { get; }

        public static Task<LoopbackHttpServer> StartAsync(
            Func<(string Method, string Path), Stream, CancellationToken, Task> handler)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return Task.FromResult(new LoopbackHttpServer(listener, handler));
        }

        public async ValueTask DisposeAsync()
        {
            this._cts.Cancel();
            this._listener.Stop();
            try
            {
                await this._acceptLoop.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            this._cts.Dispose();
        }

        private async Task AcceptAsync(Func<(string Method, string Path), Stream, CancellationToken, Task> handler)
        {
            while (!this._cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._cts.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    await using (var stream = client.GetStream())
                    {
                        var buffer = new byte[4096];
                        var len = 0;
                        while (len < buffer.Length)
                        {
                            var read = await stream.ReadAsync(buffer.AsMemory(len, buffer.Length - len), this._cts.Token).ConfigureAwait(false);
                            if (read == 0)
                            {
                                break;
                            }

                            len += read;
                            if (Encoding.ASCII.GetString(buffer, 0, len).Contains("\r\n\r\n", StringComparison.Ordinal))
                            {
                                break;
                            }
                        }

                        var requestText = Encoding.ASCII.GetString(buffer, 0, len);
                        var firstLine = requestText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "GET / HTTP/1.1";
                        var parts = firstLine.Split(' ');
                        var method = parts.Length > 0 ? parts[0] : "GET";
                        var rawPath = parts.Length > 1 ? parts[1] : "/";
                        await handler((method, rawPath), stream, this._cts.Token).ConfigureAwait(false);
                    }
                });
            }
        }
    }
}
