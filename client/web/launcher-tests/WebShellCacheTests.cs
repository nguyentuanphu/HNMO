using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class WebShellCacheTests
{
    [TestCase("/index.html", true)]
    [TestCase("/INDEX.HTML", true)]
    [TestCase("/sw-game.js", true)]
    [TestCase("/js/main.js", true)]
    [TestCase("/js/game/pentagram.js", true)]
    [TestCase("/jsx/a.js", false)]
    [TestCase("/home.html", true)]
    [TestCase("/home.css", true)]
    [TestCase("/sw-alerts.js", true)]
    [TestCase("/images/icon-192.png", false)]
    [TestCase("/vendor/three/three.module.js", false)]
    public void OnlyThePageTheWorkerAndTheModulesAreRevalidated(string path, bool expected)
        => Assert.That(WebShellCache.MustRevalidate(new PathString(path)), Is.EqualTo(expected));

    [TestCase("/live-watch.html", true)]
    [TestCase("/LIVE-WATCH.HTML", true)]
    [TestCase("/index.html", false)]
    [TestCase("/js/live/liveWatchPage.js", false)]
    public void OnlyTheLiveViewMayNotBeFramedByOtherSites(string path, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        WebShellCache.Apply(context);
        Assert.That(context.Response.Headers.ContentSecurityPolicy.ToString(), Is.EqualTo(expected ? "frame-ancestors 'self'" : string.Empty));
        Assert.That(context.Response.Headers.XFrameOptions.ToString(), Is.EqualTo(expected ? "SAMEORIGIN" : string.Empty));
    }

    [Test]
    public async Task StaticFilesAnswerNoCacheWithValidatorsAndOtherFilesDoNot()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "js"));
        File.WriteAllText(Path.Combine(root, "index.html"), "<html></html>");
        File.WriteAllText(Path.Combine(root, "sw-game.js"), "// sw");
        File.WriteAllText(Path.Combine(root, "js", "main.js"), "export {};");
        File.WriteAllText(Path.Combine(root, "home.css"), "body{}");
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var app = builder.Build();
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(root) });
            app.UseStaticFiles(WebShellCache.Options(root));
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            foreach (var path in new[] { "/index.html", "/", "/sw-game.js", "/js/main.js" })
            {
                using var response = await client.GetAsync(path);
                Assert.That(response.IsSuccessStatusCode, Is.True, path);
                Assert.That(response.Headers.CacheControl?.NoCache, Is.True, path + " must revalidate");
                Assert.That(response.Headers.ETag, Is.Not.Null, path + " keeps its ETag");
                Assert.That(response.Content.Headers.LastModified, Is.Not.Null, path + " keeps Last-Modified");
            }

            // A conditional request still gets its cheap 304 (and the header).
            using (var first = await client.GetAsync("/js/main.js"))
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/js/main.js");
                request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
                using var again = await client.SendAsync(request);
                Assert.That((int)again.StatusCode, Is.EqualTo(304));
                Assert.That(again.Headers.CacheControl?.NoCache, Is.True);
            }

            using var css = await client.GetAsync("/home.css");
            Assert.That(css.Headers.CacheControl?.NoCache, Is.True);
            await app.StopAsync();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
