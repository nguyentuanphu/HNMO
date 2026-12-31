// <copyright file="PakServingAndRangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

/// <summary>
/// Integration tests for <c>SFC-AE-01</c>: <c>web.pak</c> pre-compressed serving and headers (<c>SFC-T03</c>),
/// <c>data.pak</c> / <c>data_s9.pak</c> byte-offset <c>200</c>/<c>304</c>/<c>206</c>/<c>416</c> (<c>SFC-T04</c>),
/// strict path-traversal rejection (<c>SFC-T05</c>), and loose <c>Data/</c> dev fallback (<c>SFC-T06</c>).
/// </summary>
[TestFixture]
public class PakServingAndRangeTests
{
    private string _repoRoot = string.Empty;
    private string _bridgeDllPath = string.Empty;
    private string _tempRoot = string.Empty;

    /// <summary>Builds <c>HNMO.Web.csproj</c> once for the fixture so each test can launch an isolated bridge instance.</summary>
    [OneTimeSetUp]
    public async Task BuildBridgeOnceAsync()
    {
        this._repoRoot = FindRepoRoot();
        this._tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-pak-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempRoot);

        var bridgeProj = Path.Combine(this._repoRoot, "client", "web", "bridge", "HNMO.Web.csproj");
        var buildOut = Path.Combine(this._tempRoot, "bridge-bin");

        var psi = new ProcessStartInfo("dotnet", $"build \"{bridgeProj}\" -c Debug -o \"{buildOut}\" -v quiet --nologo")
        {
            WorkingDirectory = this._repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.Environment["HNMO_PORT_OFFSET"] = "3000";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet build.");
        var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(proc.ExitCode, Is.EqualTo(0), $"Bridge build failed:\n{stdout}\n{stderr}");

        this._bridgeDllPath = Path.Combine(buildOut, "HNMO.dll");
        Assert.That(File.Exists(this._bridgeDllPath), Is.True, $"Expected built bridge at {this._bridgeDllPath}");
    }

    /// <summary>Removes temporary fixture directories.</summary>
    [OneTimeTearDown]
    public void CleanupTempRoot()
    {
        try
        {
            if (!string.IsNullOrEmpty(this._tempRoot) && Directory.Exists(this._tempRoot))
            {
                Directory.Delete(this._tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>SFC-T03: web.pak serves .br/.gz with Vary, ETag/304, immutable hashed bundles, anti-AI headers, and 0 *.map exposure.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Test]
    public async Task WebPak_ServesPrecompressedBrAndGzip_WithHeadersAndZeroSourceMaps()
    {
        var caseDir = Path.Combine(this._tempRoot, "case-webpak");
        var appDir = Path.Combine(caseDir, "app");
        Directory.CreateDirectory(appDir);

        var htmlRaw = Encoding.UTF8.GetBytes("<!doctype html><html><body>HNMO</body></html>");
        var htmlBr = Encoding.UTF8.GetBytes("BROTLI_HTML_PAYLOAD");
        var htmlGz = Encoding.UTF8.GetBytes("GZIP_HTML_PAYLOAD");
        var bundleRaw = Encoding.UTF8.GetBytes("console.log('hnmo');");
        var bundleBr = Encoding.UTF8.GetBytes("BROTLI_JS_PAYLOAD");
        var mapRaw = Encoding.UTF8.GetBytes("{\"version\":3}");

        WriteHnmoPak(
            Path.Combine(appDir, "web.pak"),
            [
                (0, "index.html", htmlRaw, false),
                (0, "index.html.br", htmlBr, false),
                (0, "index.html.gz", htmlGz, false),
                (0, "assets/app-deadbeef.js", bundleRaw, false),
                (0, "assets/app-deadbeef.js.br", bundleBr, false),
                (0, "assets/app-deadbeef.js.map", mapRaw, false),
            ]);

        await using var host = await this.StartBridgeAsync(caseDir, s9Enabled: false).ConfigureAwait(false);

        // Brotli preferred when Accept-Encoding includes br, gzip
        using var brReq = new HttpRequestMessage(HttpMethod.Get, "/index.html");
        brReq.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br");
        using var brRes = await host.Client.SendAsync(brReq).ConfigureAwait(false);
        Assert.That(brRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(brRes.Content.Headers.ContentEncoding, Is.EquivalentTo(new[] { "br" }));
        Assert.That(brRes.Headers.Vary.ToString(), Does.Contain("Accept-Encoding"));
        Assert.That(brRes.Headers.ETag, Is.Not.Null);
        Assert.That(brRes.Headers.GetValues("X-Robots-Tag"), Is.EquivalentTo(new[] { "noai, noimageai" }));
        Assert.That(brRes.Headers.Contains("X-HNMO-Rights"), Is.True);
        Assert.That(await brRes.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(htmlBr));

        // Gzip fallback when only gzip is accepted
        using var gzReq = new HttpRequestMessage(HttpMethod.Get, "/index.html");
        gzReq.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip");
        using var gzRes = await host.Client.SendAsync(gzReq).ConfigureAwait(false);
        Assert.That(gzRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(gzRes.Content.Headers.ContentEncoding, Is.EquivalentTo(new[] { "gzip" }));
        Assert.That(await gzRes.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(htmlGz));

        // Hashed bundle gets Cache-Control: immutable + 304 on If-None-Match
        using var jsReq = new HttpRequestMessage(HttpMethod.Get, "/assets/app-deadbeef.js");
        jsReq.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
        using var jsRes = await host.Client.SendAsync(jsReq).ConfigureAwait(false);
        Assert.That(jsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(jsRes.Headers.CacheControl?.ToString(), Does.Contain("immutable"));
        var etag = jsRes.Headers.ETag!.ToString();

        using var notModReq = new HttpRequestMessage(HttpMethod.Get, "/assets/app-deadbeef.js");
        notModReq.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
        notModReq.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var notModRes = await host.Client.SendAsync(notModReq).ConfigureAwait(false);
        Assert.That(notModRes.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

        // Zero *.map exposure even if present in pak
        using var mapRes = await host.Client.GetAsync("/assets/app-deadbeef.js.map").ConfigureAwait(false);
        Assert.That(mapRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    /// <summary>SFC-T04: data.pak and data_s9.pak serve /data/* by byte-offset with 200, 304, 206 Range, and 416.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Test]
    public async Task DataPak_AndDataS9Pak_Serve200_304_206Ranges_And416()
    {
        var caseDir = Path.Combine(this._tempRoot, "case-datapak");
        var appDir = Path.Combine(caseDir, "app");
        Directory.CreateDirectory(appDir);

        var audioBytes = new byte[256];
        for (var i = 0; i < audioBytes.Length; i++)
        {
            audioBytes[i] = (byte)(i & 0xFF);
        }

        var jsonBytes = Encoding.UTF8.GetBytes("{\"item\":\"Sword of Archangel\",\"level\":15}");
        var s9AudioBytes = Encoding.UTF8.GetBytes("S9_OVERRIDE_AUDIO_BYTES");
        var s9MapBytes = Encoding.UTF8.GetBytes("S9_ONLY_MAP_DATA");

        WriteHnmoPak(
            Path.Combine(appDir, "data.pak"),
            [
                (0, "data/audio/bgm.ogg", audioBytes, false),
                (0, "data/config/items.json", jsonBytes, true),
            ]);

        WriteHnmoPak(
            Path.Combine(appDir, "data_s9.pak"),
            [
                (0, "data/audio/bgm.ogg", s9AudioBytes, false),
                (0, "data/maps/s9_arena.att", s9MapBytes, false),
            ]);

        await using var host = await this.StartBridgeAsync(caseDir, s9Enabled: true).ConfigureAwait(false);

        // 200 OK + immutable + Accept-Ranges + ETag
        using var fullRes = await host.Client.GetAsync("/data/audio/bgm.ogg").ConfigureAwait(false);
        Assert.That(fullRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(fullRes.Headers.AcceptRanges, Is.EquivalentTo(new[] { "bytes" }));
        Assert.That(fullRes.Headers.CacheControl?.ToString(), Does.Contain("immutable"));
        Assert.That(fullRes.Headers.ETag, Is.Not.Null);
        Assert.That(await fullRes.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(audioBytes));
        var etag = fullRes.Headers.ETag!.ToString();

        // 304 Not Modified
        using var req304 = new HttpRequestMessage(HttpMethod.Get, "/data/audio/bgm.ogg");
        req304.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var res304 = await host.Client.SendAsync(req304).ConfigureAwait(false);
        Assert.That(res304.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

        // 206 Partial Content: explicit start-end
        using var reqRange = new HttpRequestMessage(HttpMethod.Get, "/data/audio/bgm.ogg");
        reqRange.Headers.TryAddWithoutValidation("Range", "bytes=10-29");
        using var resRange = await host.Client.SendAsync(reqRange).ConfigureAwait(false);
        Assert.That(resRange.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
        Assert.That(resRange.Content.Headers.ContentRange?.ToString(), Is.EqualTo("bytes 10-29/256"));
        Assert.That(await resRange.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(audioBytes[10..30]));

        // 206 Partial Content: open-ended start-
        using var reqOpen = new HttpRequestMessage(HttpMethod.Get, "/data/audio/bgm.ogg");
        reqOpen.Headers.TryAddWithoutValidation("Range", "bytes=240-");
        using var resOpen = await host.Client.SendAsync(reqOpen).ConfigureAwait(false);
        Assert.That(resOpen.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
        Assert.That(resOpen.Content.Headers.ContentRange?.ToString(), Is.EqualTo("bytes 240-255/256"));
        Assert.That(await resOpen.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(audioBytes[240..]));

        // 206 Partial Content: suffix -n
        using var reqSuffix = new HttpRequestMessage(HttpMethod.Get, "/data/audio/bgm.ogg");
        reqSuffix.Headers.TryAddWithoutValidation("Range", "bytes=-12");
        using var resSuffix = await host.Client.SendAsync(reqSuffix).ConfigureAwait(false);
        Assert.That(resSuffix.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
        Assert.That(resSuffix.Content.Headers.ContentRange?.ToString(), Is.EqualTo("bytes 244-255/256"));
        Assert.That(await resSuffix.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(audioBytes[^12..]));

        // 416 Range Not Satisfiable on out-of-bounds
        using var req416 = new HttpRequestMessage(HttpMethod.Get, "/data/audio/bgm.ogg");
        req416.Headers.TryAddWithoutValidation("Range", "bytes=500-600");
        using var res416 = await host.Client.SendAsync(req416).ConfigureAwait(false);
        Assert.That(res416.StatusCode, Is.EqualTo(HttpStatusCode.RequestedRangeNotSatisfiable));
        Assert.That(res416.Content.Headers.ContentRange?.ToString(), Is.EqualTo("bytes */256"));

        // Compressed entry 206 Partial Content
        using var reqCompRange = new HttpRequestMessage(HttpMethod.Get, "/data/config/items.json");
        reqCompRange.Headers.TryAddWithoutValidation("Range", "bytes=2-7");
        using var resCompRange = await host.Client.SendAsync(reqCompRange).ConfigureAwait(false);
        Assert.That(resCompRange.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
        Assert.That(await resCompRange.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(jsonBytes[2..8]));

        // data_s9.pak resolution under /data/s9/*
        using var s9Res = await host.Client.GetAsync("/data/s9/audio/bgm.ogg").ConfigureAwait(false);
        Assert.That(s9Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await s9Res.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(s9AudioBytes));

        using var s9MapRes = await host.Client.GetAsync("/data/s9/maps/s9_arena.att").ConfigureAwait(false);
        Assert.That(s9MapRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await s9MapRes.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(s9MapBytes));
    }

    /// <summary>SFC-T05: Path traversal sequences (.., %2e%2e, backslashes, NUL bytes) against /data/* fail closed with 400/404.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Test]
    public async Task DataPak_RejectsPathTraversal_FailClosed()
    {
        var caseDir = Path.Combine(this._tempRoot, "case-traversal");
        var appDir = Path.Combine(caseDir, "app");
        Directory.CreateDirectory(appDir);

        WriteHnmoPak(
            Path.Combine(appDir, "data.pak"),
            [(0, "data/audio/bgm.ogg", Encoding.UTF8.GetBytes("ok"), false)]);

        await using var host = await this.StartBridgeAsync(caseDir, s9Enabled: false).ConfigureAwait(false);

        string[] maliciousTargets =
        [
            "/data/../save/secret.txt",
            "/data/%2e%2e/save/secret.txt",
            "/data/audio%5c..%5csecret.txt",
            "/data/audio/bgm.ogg%00.txt",
        ];

        foreach (var target in maliciousTargets)
        {
            var status = await SendRawHttpGetStatusAsync(host.Port, target).ConfigureAwait(false);
            Assert.That(status, Is.AnyOf(400, 404), $"Expected 400/404 for traversal target '{target}', got {status}");
        }
    }

    /// <summary>SFC-T06: Missing app/data.pak falls back cleanly to loose Data/ in dev and logs a single startup info line.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Test]
    public async Task MissingDataPak_FallsBackToLooseDataDirectory_AndLogsOnce()
    {
        var caseDir = Path.Combine(this._tempRoot, "case-fallback");
        var publicDir = Path.Combine(caseDir, "public");
        var dataDir = Path.Combine(caseDir, "Data");
        Directory.CreateDirectory(publicDir);
        Directory.CreateDirectory(Path.Combine(dataDir, "test"));

        await File.WriteAllTextAsync(Path.Combine(publicDir, "home.html"), "<html>dev-home</html>").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(dataDir, "test", "hello.txt"), "hello-loose-data").ConfigureAwait(false);

        await using var host = await this.StartBridgeAsync(caseDir, s9Enabled: false, webRoot: publicDir, dataPath: dataDir).ConfigureAwait(false);

        using var dataRes = await host.Client.GetAsync("/data/test/hello.txt").ConfigureAwait(false);
        Assert.That(dataRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await dataRes.Content.ReadAsStringAsync().ConfigureAwait(false), Is.EqualTo("hello-loose-data"));

        using var webRes = await host.Client.GetAsync("/home.html").ConfigureAwait(false);
        Assert.That(webRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(webRes.Headers.GetValues("X-Robots-Tag"), Is.EquivalentTo(new[] { "noai, noimageai" }));
        Assert.That(webRes.Headers.Contains("X-HNMO-Rights"), Is.True);

        var logs = host.GetLogs();
        Assert.That(logs, Does.Contain("app/data.pak not found; falling back to loose Data/"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION"))
                && Directory.Exists(Path.Combine(dir.FullName, "client", "web", "bridge")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from test directory.");
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<int> SendRawHttpGetStatusAsync(int port, string rawTarget)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        using var stream = tcp.GetStream();
        var req = $"GET {rawTarget} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n";
        var reqBytes = Encoding.ASCII.GetBytes(req);
        await stream.WriteAsync(reqBytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);

        using var reader = new StreamReader(stream, Encoding.ASCII);
        var statusLine = await reader.ReadLineAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(statusLine))
        {
            return 0;
        }

        var parts = statusLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[1], out var code) ? code : 0;
    }

    private static void WriteHnmoPak(string pakPath, IReadOnlyList<(byte Layer, string Path, byte[] RawBytes, bool Compress)> entries)
    {
        const int headerSize = 24;
        const int entryPrefixSize = 60;
        var indexRecords = new List<(byte Layer, byte Flags, byte[] PathBytes, long Offset, long CompSize, long RawSize, byte[] Sha256)>();

        using var fs = new FileStream(pakPath, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(new byte[headerSize]);

        foreach (var (layer, path, rawBytes, compress) in entries)
        {
            var sha = SHA256.HashData(rawBytes);
            byte[] payload;
            byte flags;
            if (compress)
            {
                using var ms = new MemoryStream();
                using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zlib.Write(rawBytes);
                }

                payload = ms.ToArray();
                flags = 1;
            }
            else
            {
                payload = rawBytes;
                flags = 0;
            }

            var offset = fs.Position;
            fs.Write(payload);
            indexRecords.Add((layer, flags, Encoding.UTF8.GetBytes(path), offset, payload.Length, rawBytes.Length, sha));
        }

        var indexOffset = fs.Position;
        Span<byte> prefix = stackalloc byte[entryPrefixSize];
        foreach (var rec in indexRecords)
        {
            prefix.Clear();
            prefix[0] = rec.Layer;
            prefix[1] = rec.Flags;
            BinaryPrimitives.WriteUInt16LittleEndian(prefix[2..4], (ushort)rec.PathBytes.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(prefix[4..12], (ulong)rec.Offset);
            BinaryPrimitives.WriteUInt64LittleEndian(prefix[12..20], (ulong)rec.CompSize);
            BinaryPrimitives.WriteUInt64LittleEndian(prefix[20..28], (ulong)rec.RawSize);
            rec.Sha256.CopyTo(prefix[28..60]);
            fs.Write(prefix);
            fs.Write(rec.PathBytes);
        }

        fs.Seek(0, SeekOrigin.Begin);
        Span<byte> header = stackalloc byte[headerSize];
        "HNMOPAK1"u8.CopyTo(header[..8]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..12], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..16], (uint)indexRecords.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(header[16..24], (ulong)indexOffset);
        fs.Write(header);
    }

    private async Task<BridgeHost> StartBridgeAsync(
        string contentRoot,
        bool s9Enabled,
        string? webRoot = null,
        string? dataPath = null)
    {
        Directory.CreateDirectory(contentRoot);
        var port = GetFreeTcpPort();
        var effectiveWebRoot = webRoot ?? Path.Combine(contentRoot, "missing-public");
        var effectiveDataPath = dataPath ?? Path.Combine(contentRoot, "missing-data");

        var args = string.Join(
            ' ',
            $"\"{this._bridgeDllPath}\"",
            $"--contentRoot \"{contentRoot}\"",
            $"--urls http://127.0.0.1:{port}",
            "--Launcher:Enabled=false",
            $"--Launcher:WebPort={port}",
            $"--HNMO:WebRoot=\"{effectiveWebRoot}\"",
            $"--HNMO:DataPath=\"{effectiveDataPath}\"",
            $"--HNMO:S9Enabled={(s9Enabled ? "true" : "false")}");

        var psi = new ProcessStartInfo("dotnet", args)
        {
            WorkingDirectory = contentRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.Environment["HNMO_PORT_OFFSET"] = "3000";
        psi.Environment["DOTNET_ENVIRONMENT"] = "Production";

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start HNMO.Web bridge.");
        var logs = new StringBuilder();
        var logLock = new object();

        _ = Task.Run(async () =>
        {
            while (await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (logLock)
                {
                    logs.AppendLine(line);
                }
            }
        });
        _ = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (logLock)
                {
                    logs.AppendLine(line);
                }
            }
        });

        var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}"),
            Timeout = TimeSpan.FromSeconds(5),
        };

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                string captured;
                lock (logLock)
                {
                    captured = logs.ToString();
                }

                client.Dispose();
                proc.Dispose();
                throw new InvalidOperationException($"Bridge exited prematurely with code {proc.ExitCode}:\n{captured}");
            }

            try
            {
                using var health = await client.GetAsync("/health").ConfigureAwait(false);
                if (health.IsSuccessStatusCode)
                {
                    return new BridgeHost(proc, client, port, logs, logLock);
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        client.Dispose();
        try
        {
            proc.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }

        proc.Dispose();
        throw new TimeoutException("Timed out waiting for HNMO.Web bridge /health.");
    }

    private sealed class BridgeHost : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _logs;
        private readonly object _logLock;

        public BridgeHost(Process process, HttpClient client, int port, StringBuilder logs, object logLock)
        {
            this._process = process;
            this.Client = client;
            this.Port = port;
            this._logs = logs;
            this._logLock = logLock;
        }

        public HttpClient Client { get; }

        public int Port { get; }

        public string GetLogs()
        {
            lock (this._logLock)
            {
                return this._logs.ToString();
            }
        }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            try
            {
                if (!this._process.HasExited)
                {
                    this._process.Kill(entireProcessTree: true);
                    await this._process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                this._process.Dispose();
            }
        }
    }
}
