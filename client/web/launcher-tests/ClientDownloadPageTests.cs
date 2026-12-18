using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class ClientDownloadPageTests
{
    [Test]
    public void BuildServerProfileJsonProducesValidHostProfileSchema()
    {
        var json = ClientDownloadPage.BuildServerProfileJson("  My\nHNMO Server  ", "[play.example.com]", 44406);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.That(root.GetProperty("schemaVersion").GetInt32(), Is.EqualTo(1));
        Assert.That(root.GetProperty("displayName").GetString(), Is.EqualTo("MyHNMO Server"));
        Assert.That(root.GetProperty("host").GetString(), Is.EqualTo("play.example.com"));
        Assert.That(root.GetProperty("port").GetInt32(), Is.EqualTo(44406));
    }

    [Test]
    public void RenderHtmlEncodesServerFieldsAndLinksBothDownloads()
    {
        var html = ClientDownloadPage.RenderHtml("HNMO <Test>", "play.example.com", 47406, "https://download.hnmo.au/releases/1.0.6/HNMO-client.zip");

        Assert.That(html, Does.Contain("HNMO &lt;Test&gt;"));
        Assert.That(html, Does.Contain("play.example.com:47406"));
        Assert.That(html, Does.Contain("https://download.hnmo.au/releases/1.0.6/HNMO-client.zip"));
        Assert.That(html, Does.Contain("/download/hnmo-server.json"));
    }

    [Test]
    public async Task T27_ResolveClientUrlAsync_AcceptsOfficialDownloadHostsAsync()
    {
        using var http1 = CreateLatestClient("""{"client_url":"https://download.hnmo.au/releases/1.0.6/HNMO-client.zip"}""");
        var url1 = await ClientDownloadPage.ResolveClientUrlAsync(http1, "https://hnmo.au", "https://hnmo.au/api/latest", CancellationToken.None);
        Assert.That(url1, Is.EqualTo("https://download.hnmo.au/releases/1.0.6/HNMO-client.zip"));

        using var http2 = CreateLatestClient("""{"client_url":"https://hnmo.au/download?os=client"}""");
        var url2 = await ClientDownloadPage.ResolveClientUrlAsync(http2, "https://hnmo.au", "https://hnmo.au/api/latest", CancellationToken.None);
        Assert.That(url2, Is.EqualTo("https://hnmo.au/download?os=client"));
    }

    [Test]
    public async Task T28_ResolveClientUrlAsync_RejectsUntrustedHttpsHttpAndUserInfoUrlsAsync()
    {
        foreach (var bad in new[]
        {
            "https://evil.example/HNMO-client.zip",
            "https://download.hnmo.au.evil.example/HNMO-client.zip",
            "http://download.hnmo.au/releases/1.0.6/HNMO-client.zip",
            "https://user@download.hnmo.au/releases/1.0.6/HNMO-client.zip",
        })
        {
            using var http = CreateLatestClient($$"""{"client_url":"{{bad}}"}""");
            var resolved = await ClientDownloadPage.ResolveClientUrlAsync(http, "https://hnmo.au", "https://hnmo.au/api/latest", CancellationToken.None);
            Assert.That(resolved, Is.EqualTo("https://hnmo.au/download?os=client"), $"rejected: {bad}");
        }
    }

    [Test]
    public void T33_SanitizeHost_RejectsHostAndForwardedHostInjection()
    {
        foreach (var injected in new[]
        {
            "evil.com/path",
            "evil.com\\path",
            "user@evil.com",
            "evil.com:8080",
            "evil.com?x=1",
            "evil.com#frag",
            "bad host",
            "evil.com\r\nX-Test: 1",
            "",
        })
        {
            Assert.That(ClientDownloadPage.SanitizeHost(injected, "attacker.example"), Is.EqualTo("127.0.0.1"), $"injected: {injected}");
        }
    }

    [Test]
    public void T34_SanitizeHost_PreservesValidDnsIpv4AndIpv6()
    {
        Assert.That(ClientDownloadPage.SanitizeHost("play.example.com", "evil.example"), Is.EqualTo("play.example.com"));
        Assert.That(ClientDownloadPage.SanitizeHost("203.0.113.10"), Is.EqualTo("203.0.113.10"));
        Assert.That(ClientDownloadPage.SanitizeHost("[2001:db8::1]"), Is.EqualTo("2001:db8::1"));
    }

    [Test]
    public async Task ResolveDownloadStatusAsync_ReadsDownloadStatusPausedClientAndMacosComingSoonAsync()
    {
        var hubOrigin = string.Concat(Uri.UriSchemeHttps, "://hnmo.au");
        var paths = new List<string>();
        using var client = new HttpClient(new RoutingHandler(req =>
        {
            paths.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri.AbsolutePath == "/api/download-status")
            {
                return JsonReply(HttpStatusCode.OK, """{"client":false,"server":true,"windows":true,"macos":false,"macosComingSoon":true,"macosMessage":"macOS version coming soon","macosTag":null,"linux":true,"autoUpdates":true}""");
            }

            return JsonReply(HttpStatusCode.NotFound, """{"error":"none"}""");
        }));

        var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
            client,
            hubOrigin,
            hubOrigin + "/api/download-status",
            hubOrigin + "/api/latest",
            CancellationToken.None);

        Assert.That(ok, Is.True);
        Assert.That(status.Client, Is.False);
        Assert.That(status.ClientUrl, Is.Null);
        Assert.That(status.Macos, Is.False);
        Assert.That(status.MacosComingSoon, Is.True);
        Assert.That(status.MacosMessage, Is.EqualTo("macOS version coming soon"));
        Assert.That(paths, Is.EqualTo(new[] { "/api/download-status" }), "paused client does not need an extra /api/latest call");
    }

    [Test]
    public async Task ResolveDownloadStatusAsync_FallsBackToLatestAndPreservesAllowlistAndFailOpenAsync()
    {
        var hubOrigin = string.Concat(Uri.UriSchemeHttps, "://hnmo.au");
        var dlHostUrl = string.Concat(Uri.UriSchemeHttps, "://download.hnmo.au/releases/1.0.7/HNMO-client.zip");
        var evilUrl = string.Concat(Uri.UriSchemeHttps, "://evil.example/HNMO-client.zip");

        // 1) /api/download-status returns 500, /api/latest supplies client_url: "" and macos_coming_soon: true.
        using (var latestFallbackClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : JsonReply(HttpStatusCode.OK, """{"tag_name":"1.0.7","client_url":"","macos_coming_soon":true,"macos_available":false,"macos_message":"macOS version coming soon"}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                latestFallbackClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);
            Assert.That(ok, Is.True);
            Assert.That(status.Client, Is.False);
            Assert.That(status.ClientUrl, Is.Null);
            Assert.That(status.MacosComingSoon, Is.True);
            Assert.That(status.Macos, Is.False);
        }

        // 2) Untrusted client_url in /api/latest never weakens official download host allowlist.
        using (var untrustedClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? JsonReply(HttpStatusCode.OK, """{"client":true,"server":true,"windows":true,"macos":true,"macosComingSoon":false,"linux":true,"autoUpdates":true}""")
                : JsonReply(HttpStatusCode.OK, $$"""{"client_url":"{{evilUrl}}","macos_coming_soon":true}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                untrustedClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);
            Assert.That(ok, Is.True);
            Assert.That(status.Client, Is.True);
            Assert.That(status.ClientUrl, Is.EqualTo(hubOrigin + "/download?os=client"));
            Assert.That(status.MacosComingSoon, Is.True);
        }

        // 3) Valid allowed host URL is preserved when client is enabled.
        using (var allowedClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? JsonReply(HttpStatusCode.OK, """{"client":true,"server":true,"windows":true,"macos":true,"macosComingSoon":false,"linux":true,"autoUpdates":true}""")
                : JsonReply(HttpStatusCode.OK, $$"""{"client_url":"{{dlHostUrl}}"}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                allowedClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);
            Assert.That(ok, Is.True);
            Assert.That(status.Client, Is.True);
            Assert.That(status.ClientUrl, Is.EqualTo(dlHostUrl));
        }

        // 4) Outage on both endpoints fails open.
        using (var failingClient = new HttpClient(new RoutingHandler(_ => throw new HttpRequestException("offline"))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                failingClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);
            Assert.That(ok, Is.False);
            Assert.That(status.Client, Is.True);
            Assert.That(status.MacosComingSoon, Is.False);
            Assert.That(status.ClientUrl, Is.EqualTo(hubOrigin + "/download?os=client"));
        }
    }

    [Test]
    public void RenderHtml_PausedClientAndMacosComingSoonRenderBilingualNoticesWithoutBrokenDownloadButton()
    {
        var dlHostUrl = string.Concat(Uri.UriSchemeHttps, "://download.hnmo.au/releases/1.0.7/HNMO-client.zip");
        var paused = new HubDownloadStatus(false, true, true, false, true, "macOS version coming soon", null, true, true, null);
        var pausedHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, dlHostUrl, paused);

        Assert.That(pausedHtml, Does.Contain("data-client-paused=\"true\""));
        Assert.That(pausedHtml, Does.Contain("temporarily paused"));
        Assert.That(pausedHtml, Does.Contain("tạm thời đang tạm dừng"));
        Assert.That(pausedHtml, Does.Contain("/account.html?play=1"));
        Assert.That(pausedHtml, Does.Contain("/download/hnmo-server.json"));
        Assert.That(pausedHtml, Does.Not.Contain("href=\"" + dlHostUrl));
        Assert.That(pausedHtml, Does.Not.Contain("Download HNMO-client.zip"));
        Assert.That(pausedHtml, Does.Contain("macOS version coming soon"));
        Assert.That(pausedHtml, Does.Contain("Phiên bản macOS sắp ra mắt"));

        var activeWithMacSoon = paused with { Client = true, ClientUrl = dlHostUrl };
        var activeHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, dlHostUrl, activeWithMacSoon);
        Assert.That(activeHtml, Does.Contain("Download HNMO-client.zip"));
        Assert.That(activeHtml, Does.Contain(dlHostUrl));
        Assert.That(activeHtml, Does.Contain("macOS version coming soon"));
        Assert.That(activeHtml, Does.Contain("Phiên bản macOS sắp ra mắt"));
    }

    private static HttpResponseMessage JsonReply(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    private static HttpClient CreateLatestClient(string json)
        => new(new StubHandler(json));

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
    }

    [Test]
    public void DownloadClientFallbackIncludesClassicWhenEnabledInSettingsAsync()
    {
        var metadata = ClientDownloadPage.ParseMetadata(null);
        var seasons = ClientDownloadPage.BuildDownloadSeasons(
            metadata,
            44406,
            s6Enabled: false,
            s6Online: false,
            s9Enabled: false,
            s9Port: 44506,
            s9Online: false,
            arenaEnabled: false,
            arenaPort: 44606,
            arenaOnline: false,
            classicEnabled: true,
            classicPort: 44706,
            classicOnline: true);

        Assert.That(seasons.Select(s => s.Id), Is.EqualTo(new[] { "classic" }));
        Assert.That(seasons[0].Port, Is.EqualTo(44706));

        var json = ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44706, "classic", seasons);
        Assert.That(json, Does.Contain("44706"));
        Assert.That(json, Does.Contain("\"season\": \"classic\""));

        var classicHtml = ClientDownloadPage.RenderHtml("My MU", "play.example.com", 44706, "https://download.hnmo.au/HNMO-client.zip", "classic", seasons);
        Assert.That(classicHtml, Does.Contain("/download/hnmo-server.json?season=classic"), "season-aware profile download link must be rendered cleanly");
    }

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handle(request));
    }
}
