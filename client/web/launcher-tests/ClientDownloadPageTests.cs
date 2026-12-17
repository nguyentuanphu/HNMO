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
}
