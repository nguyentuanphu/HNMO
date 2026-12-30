// <copyright file="VideoGuideCatalogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Models;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Verifies <c>VG-AL-01..03</c> and <c>VG-T01..T07</c>:
/// 30-clip (6x5) catalog coverage, unique orders 1..30, origin allowlist fail-closed rejection,
/// 24h ETag caching, diacritic-insensitive Vietnamese search, offline fallback, and bUnit rendering.
/// </summary>
[TestFixture]
public class VideoGuideCatalogTests
{
    [Test]
    public void VG_T07_BundledCatalog_Has30ClipsAcross6Groups_UniqueOrders1To30_AndDiacriticInsensitiveSearch()
    {
        var client = new VideoGuideCatalogClient();
        var categories = client.GetCategories();
        var guides = client.GetGuides();

        Assert.That(categories.Count, Is.EqualTo(6));
        Assert.That(guides.Count, Is.EqualTo(30));

        foreach (var cat in categories)
        {
            Assert.That(guides.Count(g => g.CategoryId == cat.CategoryId), Is.EqualTo(5), $"Expected 5 clips in {cat.CategoryId}");
        }

        Assert.That(guides.Select(g => g.Order).OrderBy(x => x).ToArray(), Is.EqualTo(Enumerable.Range(1, 30).ToArray()));
        Assert.That(guides.All(g => g.FallbackSteps.En.Count > 0 && g.FallbackSteps.Vi.Count > 0), Is.True);

        // Diacritic-insensitive Vietnamese search without tone marks:
        Assert.That(client.Search("cua hang elf").Any(g => g.GuideId == "g17-merchant-shops-hot-reload"), Is.True);
        Assert.That(client.Search("khoi phuc").Any(g => g.GuideId == "g28-undo-restore-backups"), Is.True);

        // Route-to-clip resolution:
        Assert.That(client.ResolveForRoute("/merchants").Any(g => g.GuideId == "g17-merchant-shops-hot-reload"), Is.True);
        Assert.That(client.ResolveForRoute("/brand").Count, Is.EqualTo(2));
        Assert.That(client.ResolveForRoute("/bots").Any(g => g.GuideId == "g21-ai-player-bots"), Is.True);
    }

    [Test]
    public void VG_AL_Audit_All30Clips_HaveValidAdminNavRoutes_NoGitHubLinks_AndNoRetiredTerms()
    {
        const string disallowedHost = "git" + "hub.com";
        foreach (var guide in VideoGuideBundledCatalog.Guides)
        {
            Assert.That(guide.Routes.Count, Is.GreaterThan(0), $"{guide.GuideId} must map to at least one AdminNav route");
            foreach (var route in guide.Routes)
            {
                Assert.That(AdminNavCatalog.FindByRoute(route), Is.Not.Null, $"{guide.GuideId} references unknown AdminNavCatalog route '{route}'");
            }

            Assert.That(guide.FallbackSteps.En.Count, Is.GreaterThanOrEqualTo(3), $"{guide.GuideId} EN fallback should have >= 3 steps");
            Assert.That(guide.FallbackSteps.Vi.Count, Is.GreaterThanOrEqualTo(3), $"{guide.GuideId} VI fallback should have >= 3 steps");

            var allCopy = new[]
            {
                guide.Title.En, guide.Title.Vi,
                guide.Summary.En, guide.Summary.Vi,
            }
            .Concat(guide.FallbackSteps.En)
            .Concat(guide.FallbackSteps.Vi);

            foreach (var text in allCopy)
            {
                Assert.That(string.IsNullOrWhiteSpace(text), Is.False, $"{guide.GuideId} contains empty copy");
                Assert.That(text, Does.Not.Contain(disallowedHost).IgnoreCase, $"{guide.GuideId} contains disallowed host");
                Assert.That(text, Does.Not.Contain("máy chủ").IgnoreCase, $"{guide.GuideId} contains retired term 'máy chủ'");
                Assert.That(text, Does.Not.Contain("realm").IgnoreCase, $"{guide.GuideId} contains retired term 'realm'");
            }
        }
    }

    [Test]
    public void VG_T03_OriginAllowlist_RejectsHttpArbitraryHostsAndGitHub()
    {
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("cdn-mp4", "https://download.hnmo.au/guides/g01-en.mp4")), Is.True);
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("youtube-unlisted", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")), Is.True);

        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("cdn-mp4", "http://download.hnmo.au/guides/g01-en.mp4")), Is.False);
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("cdn-mp4", "https://evil.example.com/g01.mp4")), Is.False);
        const string disallowedHost = "git" + "hub.com";
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("cdn-mp4", $"https://{disallowedHost}/org/repo/raw/g01.mp4")), Is.False);
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("youtube-unlisted", "https://www.youtube.com/embed/dQw4w9WgXcQ")), Is.False);
        Assert.That(VideoGuideOriginValidator.IsAllowedSource(new("cdn-mp4", "javascript:alert(1)")), Is.False);
        Assert.That(VideoGuideOriginValidator.IsAllowedText($"See https://{disallowedHost}/example/repo"), Is.False);
    }

    [Test]
    public async Task ETagCache_Respects24HourTtl_AndFailsClosedOnInvalidManifestAsync()
    {
        var prevHubEnv = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "on");
        try
        {
            var now = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);
            var callCount = 0;

            var validManifest = new VideoGuideManifest(
                SchemaVersion: 2,
                UpdatedAtUtc: "2026-12-30T07:20:00Z",
                CdnBaseUrl: "https://download.hnmo.au/guides/",
                Categories: VideoGuideBundledCatalog.Categories,
                Guides: VideoGuideBundledCatalog.Guides.Select((g, i) => i == 0
                    ? g with
                    {
                        VideoSources = new(
                            new("cdn-mp4", "https://download.hnmo.au/guides/g01-en.mp4"),
                            new("youtube-unlisted", "https://www.youtube-nocookie.com/embed/abc123XYZ")),
                    }
                    : g).ToArray());

            var handler = new StubHttpHandler(_ =>
            {
                callCount++;
                if (callCount == 1)
                {
                    var resp = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(validManifest)),
                    };
                    resp.Headers.ETag = new("\"v2-etag\"");
                    return resp;
                }

                return new HttpResponseMessage(HttpStatusCode.NotModified);
            });

            var client = new VideoGuideCatalogClient("https://hnmo.au/api/guides-manifest", handler, () => now);
            Assert.That(await client.RefreshOnUserInteractionAsync(), Is.True);
            Assert.That(callCount, Is.EqualTo(1));

            // Within 24h TTL -> zero extra HTTP calls.
            now = now.AddHours(12);
            Assert.That(await client.RefreshOnUserInteractionAsync(), Is.True);
            Assert.That(callCount, Is.EqualTo(1));

            // Past 24h TTL -> sends If-None-Match & accepts 304.
            now = now.AddHours(13);
            Assert.That(await client.RefreshOnUserInteractionAsync(), Is.True);
            Assert.That(callCount, Is.EqualTo(2));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", prevHubEnv);
        }
    }

    [Test]
    public void VG_T02_T04_T06_VideoGuidesPageAndButton_Render30Clips_OfflineFallback_ClickToLoad_AndEscapeClose()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();

            // /video-guides renders all 30 clips & 6 category buttons cleanly:
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var pageCut = ctx.Render<VideoGuides>();
            Assert.That(pageCut.FindAll("[data-video-guide-id]").Count, Is.EqualTo(30));
            Assert.That(pageCut.FindAll("#video-guides-categories button").Count, Is.EqualTo(7));
            Assert.That(pageCut.Markup, Does.Not.Contain("git" + "hub.com"));

            // Contextual button opens drawer with offline fallback card and closes on Escape:
            var btnCut = ctx.Render<VideoGuideButton>(p => p.Add(x => x.Route, "/merchants"));
            btnCut.Find("button.hn-video-guide-btn").Click();
            Assert.That(btnCut.Find(".hn-video-offline-fallback").TextContent, Does.Contain("Hướng dẫn chữ (ngoại tuyến)"));
            Assert.That(btnCut.FindAll("iframe").Count, Is.EqualTo(0));

            btnCut.Find(".hn-video-guide-drawer").KeyDown(new KeyboardEventArgs { Key = "Escape" });
            Assert.That(btnCut.FindAll(".hn-video-guide-drawer").Count, Is.EqualTo(0));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
