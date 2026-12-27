using System.Net;
using System.Text;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Yarp.ReverseProxy.Forwarder;

/// <summary>
/// Unit tests for AN-5: dedicated standalone split Season 6.3 AdminPort (+4) and /s6/ routing in <see cref="AdminGateway"/>.
/// </summary>
[TestFixture]
public class AdminGatewaySplitSeasonSixTests
{
    [Test]
    public void ResolveSeasonSixAdminUrlUsesOffsetFourOnlyInStandaloneSharedHostMode()
    {
        var splitOn = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };
        var splitDisabled = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = false,
        };
        var legacy = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(splitOn, "http://127.0.0.1:8095"), Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(splitDisabled, "http://127.0.0.1:8095"), Is.Null);
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(legacy, "http://127.0.0.1:8095"), Is.Null);
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(null, "http://127.0.0.1:8095", fallbackEnabled: true, fallbackStandaloneSharedHost: true), Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(null, "http://127.0.0.1:8095", fallbackEnabled: true, fallbackStandaloneSharedHost: false), Is.Null);
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(null, "http://127.0.0.1:8095", fallbackEnabled: false, fallbackStandaloneSharedHost: true), Is.Null);
        });
    }

    [Test]
    public async Task UseForwardsSplitSeasonSixRouteAndSetsWebsitePrefixAsync()
    {
        var forwarder = new RecordingForwarder();
        var splitSettings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };
        var pipeline = BuildPipeline(
            forwarder,
            seasonSixUrl: () => AdminGateway.ResolveSeasonSixAdminUrl(splitSettings, "http://127.0.0.1:8095"),
            mainUrl: () => "http://127.0.0.1:8095");

        var redirectContext = CreateContext("/adminpanel/s6", "?tab=1");
        await pipeline(redirectContext).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(redirectContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status302Found));
            Assert.That(redirectContext.Response.Headers.Location.ToString(), Is.EqualTo("/adminpanel/s6/?tab=1"));
        });

        var blockedContext = CreateContext("/adminpanel/s6/api/website/settings/host");
        await pipeline(blockedContext).ConfigureAwait(false);
        Assert.That(blockedContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));

        var blockedInternalRoot = CreateContext("/adminpanel/internal/connect-server/register");
        await pipeline(blockedInternalRoot).ConfigureAwait(false);
        var blockedInternalS6 = CreateContext("/adminpanel/s6/internal/connect-server/register");
        await pipeline(blockedInternalS6).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blockedInternalRoot.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(blockedInternalS6.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        });

        var forwardedContext = CreateContext("/adminpanel/s6/market");
        forwardedContext.Request.Headers[AdminGateway.PrefixHeader] = "/forged";
        await pipeline(forwardedContext).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(forwarder.Calls, Has.Count.EqualTo(1));
            Assert.That(forwarder.Calls[0].DestinationPrefix, Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(forwarder.Calls[0].ForwardedPath, Is.EqualTo("/market"));
            Assert.That(forwarder.Calls[0].PrefixHeader, Is.EqualTo("/adminpanel/s6"));
        });
    }

    [Test]
    public async Task UseFailsClosedWith503WhenSeasonSixUrlIsUnsetOrStartingAsync()
    {
        var forwarder = new RecordingForwarder();
        var unsetPipeline = BuildPipeline(forwarder, seasonSixUrl: null, mainUrl: () => "http://127.0.0.1:8095");

        var unsetContext = CreateContext("/adminpanel/s6/");
        await unsetPipeline(unsetContext).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(unsetContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(forwarder.Calls, Is.Empty, "Must not fall back to shared host port 8095.");
        });

        var failingForwarder = new RecordingForwarder(ForwarderError.Request);
        var startingPipeline = BuildPipeline(failingForwarder, seasonSixUrl: () => "http://127.0.0.1:8099", mainUrl: () => "http://127.0.0.1:8095");

        var startingContext = CreateContext("/adminpanel/s6/");
        await startingPipeline(startingContext).ConfigureAwait(false);
        var body = ReadBody(startingContext);
        Assert.Multiple(() =>
        {
            Assert.That(startingContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(body, Does.Contain("Season 6.3 is starting"));
            Assert.That(body, Does.Not.Contain("Season 9"));
        });
    }

    /// <summary>While the data is moved, a season's admin page says why it isn't there yet.</summary>
    /// <param name="allClosed">Whether all games are closed for it, or only Season 6.3.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ASeasonsPageSaysThatTheDataIsMovedAsync(bool allClosed)
    {
        var (en, vi) = WorldDataMoveTexts.Moving(allClosed);
        var pipeline = BuildPipeline(
            new RecordingForwarder(ForwarderError.Request),
            seasonSixUrl: () => "http://127.0.0.1:8099",
            mainUrl: () => "http://127.0.0.1:8095",
            () => new WorldDataMoveView("moving", 42, allClosed, false, en, vi));
        var context = CreateContext("/adminpanel/s6/");
        await pipeline(context).ConfigureAwait(false);
        var body = ReadBody(context);
        Assert.Multiple(() =>
        {
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(WebUtility.HtmlDecode(body), Does.Contain($"{en} (42%)").And.Contain($"{vi} (42%)"));
        });
    }

    [Test]
    public async Task AdminGateway_DisabledSeason_ReturnsBilingual503()
    {
        var forwarder = new RecordingForwarder();
        var pipeline = BuildPipeline(forwarder, seasonSixUrl: () => null, mainUrl: () => "http://127.0.0.1:8095");
        var context = CreateContext("/adminpanel/s6/");

        await pipeline(context).ConfigureAwait(false);
        var body = ReadBody(context);
        Assert.Multiple(() =>
        {
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(body, Is.EqualTo(AdminGateway.SeasonDisabledText));
            Assert.That(body, Does.Contain("This season is disabled on this host."));
            Assert.That(body, Does.Contain("Season này đang tắt trên máy chủ này."));
            Assert.That(forwarder.Calls, Is.Empty);
        });
    }

    private static RequestDelegate BuildPipeline(RecordingForwarder forwarder, Func<string?>? seasonSixUrl, Func<string> mainUrl, Func<WorldDataMoveView?>? worldDataMove = null)
    {
        var app = WebApplication.CreateBuilder().Build();
        var gateway = new AdminGateway(
            new PortalOptions { ApiBaseUrl = "http://127.0.0.1:8095" },
            forwarder,
            new StubHttpClientFactory(),
            NullLogger<AdminGateway>.Instance,
            seasonNineUrl: null,
            arenaUrl: null,
            classicUrl: null,
            mainUrl: mainUrl,
            seasonSixUrl: seasonSixUrl,
            worldDataMove: worldDataMove);
        AdminGateway.Use(app, gateway);
        return ((IApplicationBuilder)app).Build();
    }

    private static DefaultHttpContext CreateContext(string path, string query = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static string ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private sealed record ForwardCall(string DestinationPrefix, string ForwardedPath, string PrefixHeader);

    private sealed class RecordingForwarder(ForwarderError result = ForwarderError.None) : IHttpForwarder
    {
        public List<ForwardCall> Calls { get; } = [];

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient)
            => this.SendAsync(context, destinationPrefix, httpClient, ForwarderRequestConfig.Empty, HttpTransformer.Default);

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig)
            => this.SendAsync(context, destinationPrefix, httpClient, requestConfig, HttpTransformer.Default);

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig, HttpTransformer transformer)
        {
            this.Calls.Add(new ForwardCall(
                destinationPrefix,
                context.Request.Path.Value ?? string.Empty,
                context.Request.Headers[AdminGateway.PrefixHeader].ToString()));
            return ValueTask.FromResult(result);
        }

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig, HttpTransformer transformer, CancellationToken cancellationToken)
            => this.SendAsync(context, destinationPrefix, httpClient, requestConfig, transformer);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new AdminPathHandler());
    }

    private sealed class AdminPathHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"adminPath":"adminpanel"}""", Encoding.UTF8, "application/json"),
            });
    }
}
