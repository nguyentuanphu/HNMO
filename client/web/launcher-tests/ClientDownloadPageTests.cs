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
        Assert.That(html, Does.Contain("Open HNMO.exe and add this server"));
        Assert.That(html, Does.Contain("Mở HNMO.exe và thêm server này"));
        Assert.That(html, Does.Contain("Pick your season in the launcher and press Play."));
        Assert.That(html, Does.Contain("Chọn season trong launcher và bấm Play."));
        Assert.That(html, Does.Contain("id=\"hnmo-dev-credit\""));
        Assert.That(html, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(html, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(html, Does.Contain("!important"));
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
        Assert.That(pausedHtml, Does.Not.Contain("id=\"clientDownloadLink\""));
        Assert.That(pausedHtml, Does.Not.Contain(">Download HNMO-client.zip</a>"));
        Assert.That(pausedHtml, Does.Contain("macOS version coming soon"));
        Assert.That(pausedHtml, Does.Contain("Phiên bản macOS sắp ra mắt"));

        var activeWithMacSoon = paused with { Client = true, ClientUrl = dlHostUrl };
        var activeHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, dlHostUrl, activeWithMacSoon);
        Assert.That(activeHtml, Does.Contain("Download HNMO-client.zip"));
        Assert.That(activeHtml, Does.Contain(dlHostUrl));
        Assert.That(activeHtml, Does.Contain("macOS version coming soon"));
        Assert.That(activeHtml, Does.Contain("Phiên bản macOS sắp ra mắt"));
    }

    [Test]
    public async Task ResolveDownloadStatusAsync_ResolvesReadyMacosClientWithAllowlistAndFallbackAsync()
    {
        var hubOrigin = string.Concat(Uri.UriSchemeHttps, "://hnmo.au");
        var macClientDlUrl = string.Concat(Uri.UriSchemeHttps, "://download.hnmo.au/releases/1.0.8/HNMO-client-macos.zip");
        var evilUrl = string.Concat(Uri.UriSchemeHttps, "://evil.example/HNMO-client-macos.zip");

        // 1) /api/download-status reports clientMacos=true + /api/latest returns allowed client_macos_url.
        using (var readyClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? JsonReply(HttpStatusCode.OK, """{"client":true,"clientMacos":true,"clientMacosComingSoon":false,"clientMacosTag":"1.0.8","server":true,"windows":true,"macos":true,"macosComingSoon":false,"macosTag":"1.0.8","linux":true,"autoUpdates":true}""")
                : JsonReply(HttpStatusCode.OK, $$"""{"tag_name":"1.0.8","client_url":"{{hubOrigin}}/download?os=client","client_macos_url":"{{macClientDlUrl}}","client_macos_available":true,"client_macos_coming_soon":false,"client_macos_tag_name":"1.0.8"}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                readyClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);

            Assert.That(ok, Is.True);
            Assert.That(status.Client, Is.True);
            Assert.That(status.ClientMacos, Is.True);
            Assert.That(status.ClientMacosComingSoon, Is.False);
            Assert.That(status.ClientMacosTag, Is.EqualTo("1.0.8"));
            Assert.That(status.ClientMacosUrl, Is.EqualTo(macClientDlUrl));
        }

        // 2) Untrusted client_macos_url falls back strictly to allowlisted hub endpoint.
        using (var untrustedClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? JsonReply(HttpStatusCode.OK, """{"client":true,"clientMacos":true,"clientMacosComingSoon":false,"clientMacosTag":"1.0.8","server":true,"windows":true,"macos":true,"macosComingSoon":false,"linux":true,"autoUpdates":true}""")
                : JsonReply(HttpStatusCode.OK, $$"""{"client_macos_url":"{{evilUrl}}","client_macos_available":true}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                untrustedClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);

            Assert.That(ok, Is.True);
            Assert.That(status.ClientMacos, Is.True);
            Assert.That(status.ClientMacosUrl, Is.EqualTo(hubOrigin + "/download?os=client-macos"));
        }

        // 3) Fallback to /api/latest alone when /api/download-status fails preserves client_macos_coming_soon.
        using (var latestOnlyClient = new HttpClient(new RoutingHandler(req =>
            req.RequestUri!.AbsolutePath == "/api/download-status"
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : JsonReply(HttpStatusCode.OK, """{"tag_name":"1.0.8","client_url":"https://hnmo.au/download?os=client","client_macos_url":"","client_macos_available":false,"client_macos_coming_soon":true,"macos_available":true,"macos_coming_soon":false}"""))))
        {
            var (status, ok) = await ClientDownloadPage.ResolveDownloadStatusAsync(
                latestOnlyClient,
                hubOrigin,
                hubOrigin + "/api/download-status",
                hubOrigin + "/api/latest",
                CancellationToken.None);

            Assert.That(ok, Is.True);
            Assert.That(status.Client, Is.True);
            Assert.That(status.ClientMacos, Is.False);
            Assert.That(status.ClientMacosComingSoon, Is.True);
            Assert.That(status.ClientMacosUrl, Is.Null);
            Assert.That(status.MacosComingSoon, Is.False);
        }
    }

    [Test]
    public void RenderHtml_RendersReadyMacosClientLinkAndHidesWhenComingSoonOrClientPaused()
    {
        var winUrl = string.Concat(Uri.UriSchemeHttps, "://download.hnmo.au/releases/1.0.8/HNMO-client.zip");
        var macUrl = string.Concat(Uri.UriSchemeHttps, "://download.hnmo.au/releases/1.0.8/HNMO-client-macos.zip");

        var ready = new HubDownloadStatus(
            Client: true,
            Server: true,
            Windows: true,
            Macos: true,
            MacosComingSoon: false,
            MacosMessage: null,
            MacosTag: "1.0.8",
            Linux: true,
            AutoUpdates: true,
            ClientUrl: winUrl,
            ClientMacos: true,
            ClientMacosComingSoon: false,
            ClientMacosMessage: null,
            ClientMacosTag: "1.0.8",
            ClientMacosUrl: macUrl);
        var readyHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, winUrl, ready);
        Assert.That(readyHtml, Does.Contain("id=\"clientMacosDownloadLink\""));
        Assert.That(readyHtml, Does.Contain($"href=\"{macUrl}\""));
        Assert.That(readyHtml, Does.Contain("HNMO-client-macos.zip"));
        Assert.That(readyHtml, Does.Not.Contain("data-macos-coming-soon=\"true\""));
        // The Mac app is not registered with Apple: the page says how to open it the first time, in both languages, for Intel and Apple silicon.
        Assert.That(readyHtml, Does.Contain("id=\"macosGuide\""));
        Assert.That(readyHtml, Does.Contain("click Open Anyway next to HNMO"));
        Assert.That(readyHtml, Does.Contain("bấm Vẫn mở bên cạnh HNMO"));
        Assert.That(readyHtml, Does.Contain("HNMO-client-macos-x64.zip"));
        Assert.That(readyHtml, Does.Contain("HNMO-client-macos-arm64.zip"));
        Assert.That(readyHtml, Does.Contain("Intel or Apple silicon Mac running macOS 15 or later"));
        Assert.That(readyHtml, Does.Contain("chip Intel hoặc Apple (M1 trở lên) chạy macOS 15 trở lên"));

        var macClientComingSoon = ready with
        {
            ClientMacos = false,
            ClientMacosComingSoon = true,
            ClientMacosMessage = "macOS version coming soon",
            ClientMacosUrl = null,
        };
        var comingSoonHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, winUrl, macClientComingSoon);
        Assert.That(comingSoonHtml, Does.Contain("data-macos-coming-soon=\"true\""));
        Assert.That(comingSoonHtml, Does.Not.Contain("id=\"clientMacosDownloadLink\""));
        Assert.That(comingSoonHtml, Does.Not.Contain("id=\"macosGuide\""));

        var clientPaused = ready with { Client = false, ClientUrl = null, ClientMacos = false, ClientMacosUrl = null };
        var pausedHtml = ClientDownloadPage.RenderHtml("HNMO", "play.example.com", 44406, winUrl, clientPaused);
        Assert.That(pausedHtml, Does.Contain("data-client-paused=\"true\""));
        Assert.That(pausedHtml, Does.Not.Contain("id=\"clientDownloadLink\""));
        Assert.That(pausedHtml, Does.Not.Contain("id=\"clientMacosDownloadLink\""));
    }

    [Test]
    public void T34_BuildServerProfileJson_SelectsSeasonPortAndProfileForS6S9AndClassic()
    {
        ClientDownloadSeason[] seasons =
        [
            new("s6", "Season 6.3", 44406),
            new("s9", "Season 9", 44506),
        ];

        using (var s6Doc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "s6", seasons)))
        {
            Assert.That(s6Doc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44406));
            Assert.That(s6Doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
            Assert.That(s6Doc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Season 6.3"));
        }

        using (var s9Doc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "S9", seasons)))
        {
            Assert.That(s9Doc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44506));
            Assert.That(s9Doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s9"));
            Assert.That(s9Doc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Season 9"));
        }

        using (var s9NoListDoc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson(new string('A', 64), "play.example.com", 44406, "s9")))
        {
            Assert.That(s9NoListDoc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44506));
            Assert.That(s9NoListDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s9"));
            Assert.That(s9NoListDoc.RootElement.GetProperty("displayName").GetString()!.Length, Is.LessThanOrEqualTo(ClientDownloadPage.MaxDisplayNameLength));
        }

        using (var arenaDoc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "arena", seasons)))
        {
            Assert.That(arenaDoc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44606));
            Assert.That(arenaDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("arena"));
            Assert.That(arenaDoc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Arena"));
        }

        using (var classicDoc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "classic", seasons)))
        {
            Assert.That(classicDoc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(classicDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("classic"));
            Assert.That(classicDoc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Classic 0.97d"));
        }

        ClientDownloadSeason[] allSeasons =
        [
            new("s6", "Season 6.3", 44406),
            new("s9", "Season 9", 44506),
            new("arena", "Arena", 44606),
            new("classic", "Classic 0.97d", 44706),
        ];

        using (var arenaListDoc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "ARENA", allSeasons)))
        {
            Assert.That(arenaListDoc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44606));
            Assert.That(arenaListDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("arena"));
            Assert.That(arenaListDoc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Arena"));
        }

        using (var classicListDoc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, "CLASSIC", allSeasons)))
        {
            Assert.That(classicListDoc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(classicListDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("classic"));
            Assert.That(classicListDoc.RootElement.GetProperty("displayName").GetString(), Does.Contain("Classic 0.97d"));
        }
    }

    [Test]
    public void T34_BuildServerProfileJson_InvalidSeasonFailsClosed()
    {
        foreach (var bad in new[] { "", "unknown", "../s9", "s9;alert(1)", "<script>" })
        {
            using var doc = JsonDocument.Parse(ClientDownloadPage.BuildServerProfileJson("My MU", "play.example.com", 44406, bad));
            Assert.That(doc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44406), $"season: {bad}");
            Assert.That(doc.RootElement.GetProperty("displayName").GetString(), Is.EqualTo("My MU"));
            Assert.That(doc.RootElement.TryGetProperty("season", out _), Is.False);
        }
    }

    [Test]
    public void T34_RenderHtml_UsesActiveThemeI18nLauncherInfoAndSafeSeasonSelection()
    {
        ClientDownloadSeason[] seasons =
        [
            new("s6", "Season 6.3", 44406),
            new("s9", "Season 9", 44506),
        ];

        var s9Html = ClientDownloadPage.RenderHtml(
            "HNMO <Test>",
            "play.example.com",
            44406,
            "https://download.hnmo.au/releases/1.0.6/HNMO-client.zip",
            "s9",
            seasons,
            "/images/logo.png",
            "azure");

        Assert.That(s9Html, Does.Contain("/website-themes.css"));
        Assert.That(s9Html, Does.Contain("/js/websiteThemeEntry.js"));
        Assert.That(s9Html, Does.Contain("data-website-theme=\"azure\""));
        Assert.That(s9Html, Does.Contain("/api/website/launcher-info"));
        Assert.That(s9Html, Does.Contain("hnmo.language"));
        Assert.That(s9Html, Does.Contain("id=\"langEn\""));
        Assert.That(s9Html, Does.Contain("id=\"langVi\""));
        Assert.That(s9Html, Does.Not.Contain("--bg: #0b0e16"));
        Assert.That(s9Html, Does.Contain("href=\"/home.html?season=s9\""));
        Assert.That(s9Html, Does.Contain("href=\"/download/hnmo-server.json?season=s9\""));
        Assert.That(s9Html, Does.Contain("play.example.com:44506"));
        Assert.That(s9Html, Does.Contain("src=\"/images/logo.png\""));
        Assert.That(s9Html, Does.Not.Contain("HNMO <Test>"));

        var arenaHtml = ClientDownloadPage.RenderHtml(
            "HNMO",
            "play.example.com",
            44406,
            "https://download.hnmo.au/releases/1.0.6/HNMO-client.zip",
            "arena",
            seasons);
        Assert.That(arenaHtml, Does.Contain("href=\"/home.html?season=arena\""));
        Assert.That(arenaHtml, Does.Contain("href=\"/download/hnmo-server.json?season=arena\""));
        Assert.That(arenaHtml, Does.Contain("play.example.com:44606"));
        Assert.That(arenaHtml, Does.Contain("Arena"));

        var classicHtml = ClientDownloadPage.RenderHtml(
            "HNMO",
            "play.example.com",
            44406,
            "https://download.hnmo.au/releases/1.0.6/HNMO-client.zip",
            "classic",
            seasons);
        Assert.That(classicHtml, Does.Contain("href=\"/home.html?season=classic\""));
        Assert.That(classicHtml, Does.Contain("href=\"/download/hnmo-server.json?season=classic\""));
        Assert.That(classicHtml, Does.Contain("play.example.com:44706"));
        Assert.That(classicHtml, Does.Contain("Classic 0.97d"));

        var invalidHtml = ClientDownloadPage.RenderHtml(
            "HNMO",
            "play.example.com",
            44406,
            "javascript:alert(1)",
            "<script>alert(1)</script>",
            seasons,
            "javascript:alert(1)",
            "evil-theme");
        Assert.That(invalidHtml, Does.Contain("href=\"/home.html\""));
        Assert.That(invalidHtml, Does.Contain("href=\"/download/hnmo-server.json\""));
        Assert.That(invalidHtml, Does.Contain("play.example.com:44406"));
        Assert.That(invalidHtml, Does.Not.Contain("javascript:alert(1)"));
        Assert.That(invalidHtml, Does.Not.Contain("<script>alert(1)</script>"));
        Assert.That(invalidHtml, Does.Not.Contain("data-website-theme=\"evil-theme\""));
    }

    [Test]
    public void T34_ParseMetadata_ExtractsAndSanitizesLauncherInfoAndTheme()
    {
        const string infoJson = """
        {
          "name": "  Real MU\nHost  ",
          "logoUrl": "https://cdn.example.com/logo.png",
          "connectPort": 45406,
          "seasons": [
            { "id": "s6", "name": "Season 6.3", "port": 45406, "online": true },
            { "id": "s9", "name": "Season 9", "port": 45506, "online": true },
            { "id": "../bad", "name": "Bad", "port": 9999 }
          ]
        }
        """;
        const string settingsJson = """{ "theme": "Parchment" }""";

        var meta = ClientDownloadPage.ParseMetadata(infoJson, settingsJson);
        Assert.That(meta.GameName, Is.EqualTo("Real MUHost"));
        Assert.That(meta.LogoUrl, Is.EqualTo("https://cdn.example.com/logo.png"));
        Assert.That(meta.ConnectPort, Is.EqualTo(45406));
        Assert.That(meta.Theme, Is.EqualTo("parchment"));
        Assert.That(meta.Seasons.Select(s => s.Id), Is.EqualTo(new[] { "s6", "s9" }));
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
