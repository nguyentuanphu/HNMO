// <copyright file="AntiScrapeHeadersTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Verifies <c>ITL-AE-01</c> HTTP anti-scrape headers (<c>X-Robots-Tag: noai, noimageai</c>,
/// <c>X-HNMO-Rights</c>) and <c>/robots.txt</c> on <c>server/src/Web</c>.
/// </summary>
[TestFixture]
public sealed class AntiScrapeHeadersTests
{
    /// <summary>
    /// Verifies <c>UseHnmoAntiScrapeHeaders</c> and <c>MapHnmoRobotsTxt</c> attach
    /// <c>X-Robots-Tag: noai, noimageai</c> and <c>X-HNMO-Rights</c> to all responses and serve <c>/robots.txt</c>.
    /// </summary>
    [Test]
    public async Task AntiScrapeMiddlewareAndRobotsTxt_SetExpectedHeadersAndDirectivesAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();

        await using var app = builder.Build();
        app.UseHnmoAntiScrapeHeaders();
        app.UseRouting();
        app.MapHnmoRobotsTxt();
        app.MapGet("/api/website/status", () => Results.Ok(new { ok = true })).AllowAnonymous();

        await app.StartAsync().ConfigureAwait(false);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri(app.Urls.Single()),
        };

        using var apiResponse = await client.GetAsync("/api/website/status").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(apiResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(apiResponse.Headers.GetValues(AntiScrapeHeadersExtensions.RobotsTagHeaderName).Single(), Is.EqualTo("noai, noimageai"));
            Assert.That(apiResponse.Headers.GetValues(AntiScrapeHeadersExtensions.RightsHeaderName).Single(), Does.Contain("HNMO").And.Contain("All rights reserved"));
        });

        using var robotsResponse = await client.GetAsync("/robots.txt").ConfigureAwait(false);
        var robotsBody = await robotsResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(robotsResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(robotsResponse.Headers.GetValues(AntiScrapeHeadersExtensions.RobotsTagHeaderName).Single(), Is.EqualTo("noai, noimageai"));
            Assert.That(robotsResponse.Headers.GetValues(AntiScrapeHeadersExtensions.RightsHeaderName).Single(), Does.Contain("HNMO"));
            Assert.That(robotsBody, Does.Contain("User-agent: GPTBot"));
            Assert.That(robotsBody, Does.Contain("Disallow: /api/"));
            Assert.That(robotsBody, Does.Contain("Disallow: /admin/"));
            Assert.That(robotsBody, Does.Not.Contain(string.Concat("git", "hub.com")).IgnoreCase);
        });
    }

    /// <summary>
    /// Verifies <c>server/src/Web/AdminPanel/wwwroot/robots.txt</c> exists on disk and contains no GitHub links.
    /// </summary>
    [Test]
    public void WwwrootRobotsTxt_ExistsAndMatchesCanonicalContent()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Repository root not found.");
        var robotsPath = Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "wwwroot", "robots.txt");
        Assert.That(File.Exists(robotsPath), Is.True, $"Expected {robotsPath} to exist.");

        var diskContent = File.ReadAllText(robotsPath).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(diskContent, Is.EqualTo(AntiScrapeHeadersExtensions.RobotsTxtContent));
            Assert.That(diskContent, Does.Not.Contain(string.Concat("git", "hub.com")).IgnoreCase);
        });
    }
}
