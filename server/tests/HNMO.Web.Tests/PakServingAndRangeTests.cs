// <copyright file="PakServingAndRangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

/// <summary>
/// Tests of the running web program with <c>web.pak</c>: pages, HNMO's own data files, the game's data beside it and the loose folder.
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

        var psi = new ProcessStartInfo("dotnet", $"build \"{bridgeProj}\" -c Debug -o \"{buildOut}\" -v quiet --nologo --disable-build-servers -p:UseSharedCompilation=false -p:ci=true")
        {
            WorkingDirectory = this._repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.Environment["HNMO_PORT_OFFSET"] = "3000";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet build.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync().ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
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

    /// <summary>With <c>web.pak</c> and no loose web folder the game's page, scripts and data files answer as before, also after an update.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [Test]
    public async Task WebPak_ServesPagesScriptsAndOwnData_WithoutLooseFolderAsync()
    {
        var root = Path.Combine(this._tempRoot, "webpak");
        var web = this.CreateWebFolder(Path.Combine(root, "source"));
        var contentRoot = Path.Combine(root, "web");
        await this.PackWebAsync(web, Path.Combine(contentRoot, "web.pak")).ConfigureAwait(false);
        var script = await File.ReadAllBytesAsync(Path.Combine(web, "js", "Main.js")).ConfigureAwait(false);

        string firstTag;
        await using (var bridge = await this.StartBridgeAsync(contentRoot, s9Enabled: false).ConfigureAwait(false))
        {
            foreach (var path in new[] { "/index.html", "/INDEX.html" })
            {
                using var page = await bridge.Client.GetAsync(path).ConfigureAwait(false);
                Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
                Assert.That(page.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"), path);
                Assert.That(page.Headers.CacheControl?.NoCache, Is.True, path);
                Assert.That(page.Headers.GetValues("X-Robots-Tag"), Is.EqualTo(new[] { "noai, noimageai" }), path);
                Assert.That(await page.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("HNMO page"), path);
            }

            using var plain = await bridge.Client.GetAsync("/js/Main.js").ConfigureAwait(false);
            Assert.That(await plain.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(script));
            Assert.That(plain.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
            Assert.That(plain.Headers.CacheControl?.NoCache, Is.True);
            firstTag = plain.Headers.ETag!.Tag;

            using var zstd = await SendAsync(bridge, HttpMethod.Get, "/js/Main.js", ("Accept-Encoding", "gzip, br, zstd")).ConfigureAwait(false);
            Assert.That(zstd.Content.Headers.ContentEncoding, Is.EqualTo(new[] { "zstd" }));
            Assert.That(zstd.Content.Headers.ContentLength, Is.LessThan(script.Length));
            using var again = await SendAsync(bridge, HttpMethod.Get, "/js/Main.js", ("If-None-Match", firstTag)).ConfigureAwait(false);
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            using var head = await SendAsync(bridge, HttpMethod.Head, "/js/Main.js").ConfigureAwait(false);
            Assert.That(head.Content.Headers.ContentLength, Is.EqualTo(script.Length));

            using var part = await SendAsync(bridge, HttpMethod.Get, "/data/Sound/hnmo/717.mp3", ("Range", "bytes=1-3")).ConfigureAwait(false);
            Assert.That(part.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
            Assert.That(await part.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo("D3x"u8.ToArray()));
            using var language = await bridge.Client.GetAsync("/data/lang/vi.json").ConfigureAwait(false);
            Assert.That(language.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(language.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            Assert.That(language.Headers.CacheControl?.NoCache, Is.True);

            Assert.That(await bridge.Client.GetStringAsync("/data/Interface/RmlUi/a.rml").ConfigureAwait(false), Is.EqualTo("<rml/>"), "the game's own window documents");

            foreach (var hidden in new[] { "/.hnmo-build", "/js/Main.js.map", "/control.html", "/fonts/A-LICENSE", "/nothing.js" })
            {
                using var response = await bridge.Client.GetAsync(hidden).ConfigureAwait(false);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), hidden);
            }
        }

        // An update: the same address with other content gets another tag, so the browser takes the new file.
        await File.WriteAllTextAsync(Path.Combine(web, "js", "Main.js"), new string('b', script.Length)).ConfigureAwait(false);
        await this.PackWebAsync(web, Path.Combine(contentRoot, "web.pak")).ConfigureAwait(false);
        await using (var bridge = await this.StartBridgeAsync(contentRoot, s9Enabled: false).ConfigureAwait(false))
        {
            using var updated = await SendAsync(bridge, HttpMethod.Get, "/js/Main.js", ("If-None-Match", firstTag)).ConfigureAwait(false);
            Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
    }

    /// <summary>
    /// The game's data keeps its rules with <c>web.pak</c>, loose and in <c>Data/packs</c>: a picture is found under the name the
    /// models use, HNMO's own file comes first, and the browser asks again after an update.
    /// </summary>
    /// <param name="packed">Whether the data is in packs.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GameData_KeepsItsNamesAndOrder_WithWebPakAsync(bool packed)
    {
        var root = Path.Combine(this._tempRoot, packed ? "data-packs" : "data-loose");
        var web = this.CreateWebFolder(Path.Combine(root, "source"));
        var contentRoot = Path.Combine(root, "web");
        await this.PackWebAsync(web, Path.Combine(contentRoot, "web.pak")).ConfigureAwait(false);

        var data = Path.Combine(root, "Data");
        Directory.CreateDirectory(Path.Combine(data, "Effect"));
        Directory.CreateDirectory(Path.Combine(data, "lang"));
        Directory.CreateDirectory(Path.Combine(data, "World1"));
        await File.WriteAllBytesAsync(Path.Combine(data, "World1", "EncTerrain1.map"), [1, 2, 3]).ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(data, "Effect", "1.OZJ"), [.. new byte[24], 0xFF, 0xD8, 0xFF, 0xE0, 1, 2]).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(data, "lang", "vi.json"), "{\"from\":\"game\"}").ConfigureAwait(false);
        if (packed)
        {
            await this.RunBridgeToolAsync("--pack", data, Path.Combine(data, "packs")).ConfigureAwait(false);
            Directory.Delete(Path.Combine(data, "Effect"), true);
            Directory.Delete(Path.Combine(data, "lang"), true);
            Directory.Delete(Path.Combine(data, "World1"), true);
        }

        await using var bridge = await this.StartBridgeAsync(contentRoot, s9Enabled: false, dataPath: data).ConfigureAwait(false);
        using var picture = await bridge.Client.GetAsync("/data/Effect/1.jpg").ConfigureAwait(false);
        Assert.That(picture.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(picture.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/jpeg"));
        Assert.That(await picture.Content.ReadAsByteArrayAsync().ConfigureAwait(false), Is.EqualTo(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 }));
        Assert.That(picture.Headers.CacheControl?.NoCache, Is.True, "a player must not keep old data after an update");
        Assert.That(picture.Headers.CacheControl?.ToString(), Does.Not.Contain("immutable"));

        using var world = await bridge.Client.GetAsync("/data/World1/EncTerrain1.map").ConfigureAwait(false);
        Assert.That(world.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the ground of a world is no source map");

        Assert.That(await bridge.Client.GetStringAsync("/data/lang/vi.json").ConfigureAwait(false), Does.Contain("HNMO"));
    }

    /// <summary>No spelling of a path leaves the pack or the data folder.</summary>
    /// <param name="target">The raw request target.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [TestCase("/../secret.txt")]
    [TestCase("/js/%2e%2e/%2e%2e/secret.txt")]
    [TestCase("/data/%2e%2e/%2e%2e/secret.txt")]
    [TestCase("/data/..%2f..%2fsecret.txt")]
    [TestCase("/data/..%5c..%5csecret.txt")]
    public async Task Paths_NeverLeaveTheirFolderAsync(string target)
    {
        var root = Path.Combine(this._tempRoot, "paths-" + Guid.NewGuid().ToString("N"));
        var contentRoot = Path.Combine(root, "web");
        await this.PackWebAsync(this.CreateWebFolder(Path.Combine(root, "source")), Path.Combine(contentRoot, "web.pak")).ConfigureAwait(false);
        var data = Path.Combine(root, "outer", "Data");
        Directory.CreateDirectory(data);
        foreach (var folder in new[] { root, contentRoot, Path.Combine(root, "outer") })
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "secret.txt"), "secret").ConfigureAwait(false);
        }

        await using var bridge = await this.StartBridgeAsync(contentRoot, s9Enabled: false, dataPath: data).ConfigureAwait(false);
        Assert.That(await SendRawHttpGetStatusAsync(bridge.Port, target).ConfigureAwait(false), Is.AnyOf(400, 404));
    }

    /// <summary>A source checkout has no pack: the loose folder is used. An unreadable pack is said in the log and doesn't hide the loose folder.</summary>
    /// <param name="brokenPack">Whether a broken pack lies there.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous test.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WithoutReadablePack_TheLooseFolderIsUsedAsync(bool brokenPack)
    {
        var root = Path.Combine(this._tempRoot, brokenPack ? "broken" : "loose");
        var web = this.CreateWebFolder(Path.Combine(root, "public"));
        var contentRoot = Path.Combine(root, "web");
        Directory.CreateDirectory(contentRoot);
        if (brokenPack)
        {
            await File.WriteAllTextAsync(Path.Combine(contentRoot, "web.pak"), new string('x', 200)).ConfigureAwait(false);
        }

        await using var bridge = await this.StartBridgeAsync(contentRoot, s9Enabled: false, webRoot: web).ConfigureAwait(false);
        Assert.That(await bridge.Client.GetStringAsync("/index.html").ConfigureAwait(false), Does.Contain("HNMO page"));
        using var map = await bridge.Client.GetAsync("/js/Main.js.map").ConfigureAwait(false);
        Assert.That(map.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await bridge.Client.GetStringAsync("/data/lang/vi.json").ConfigureAwait(false), Does.Contain("HNMO"));
        Assert.That(bridge.GetLogs().Contains("can't be read", StringComparison.Ordinal), Is.EqualTo(brokenPack));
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

    private static async Task<HttpResponseMessage> SendAsync(BridgeHost bridge, HttpMethod method, string path, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, path);
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await bridge.Client.SendAsync(request).ConfigureAwait(false);
    }

    private string CreateWebFolder(string folder)
    {
        void Write(string path, string text)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        Write("index.html", "<html>HNMO page</html>");
        Write("control.html", "<html>control</html>");
        Write("js/Main.js", "export const a = 1;" + new string('a', 5000));
        Write("js/Main.js.map", "{}");
        Write("fonts/A-LICENSE", "licence");
        Write(".hnmo-build", "stamp");
        Write("data/Interface/RmlUi/a.rml", "<rml/>");
        Write("data/lang/vi.json", "{\"from\":\"HNMO\"}");
        Write("data/Sound/hnmo/717.mp3", "ID3xyz");
        return folder;
    }

    private Task PackWebAsync(string webFolder, string output) => this.RunBridgeToolAsync("--pack-web", webFolder, output);

    private async Task RunBridgeToolAsync(params string[] arguments)
    {
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = this._tempRoot };
        psi.ArgumentList.Add(this._bridgeDllPath);
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("The pack command didn't start.");
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(process.ExitCode, Is.Zero, output + await error.ConfigureAwait(false));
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
