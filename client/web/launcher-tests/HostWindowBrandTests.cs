// <copyright file="HostWindowBrandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using HNMO.ClientLauncher.Core;
using HNMO.Integrity;
using HNMO.Tray;
using NUnit.Framework;

[TestFixture]
public class HostWindowBrandTests
{
    [Test]
    public void ThemeResolve_WithoutBrandColors_UsesHnmoGreen()
    {
        var theme = HostWindowTheme.Resolve(null, null, null, null);

        Assert.That(theme.IsBranded, Is.False);
        Assert.That(theme.Accent, Is.EqualTo(new BrandRgb(0x9E, 0xD6, 0xAE)));
        Assert.That(theme.BgWindow, Is.EqualTo(new BrandRgb(0x11, 0x16, 0x13)));
    }

    [Test]
    public void ThemeResolve_WithLightOrDarkBrandColors_Enforces45ContrastAndKeepsRedAmberFixed()
    {
        var light = HostWindowTheme.Resolve("#1E40AF", "#F5F7FA", "#FFFFFF", "#B0B7C3");
        var dark = HostWindowTheme.Resolve("#F1C67E", "#10141C", "#1B2230", "#4A5260");

        foreach (var theme in new[] { light, dark })
        {
            Assert.That(theme.IsBranded, Is.True);
            Assert.That(LauncherBrandPalette.ContrastRatio(theme.TextOnWindow, theme.BgWindow), Is.GreaterThanOrEqualTo(4.5));
            Assert.That(LauncherBrandPalette.ContrastRatio(theme.TextPrimary, theme.BgCard), Is.GreaterThanOrEqualTo(4.5));
            Assert.That(LauncherBrandPalette.ContrastRatio(theme.TextPrimary, theme.BgInner), Is.GreaterThanOrEqualTo(4.5));
            Assert.That(LauncherBrandPalette.ContrastRatio(theme.TextMuted, theme.BgCard), Is.GreaterThanOrEqualTo(4.5));
            Assert.That(LauncherBrandPalette.ContrastRatio(theme.AccentInk, theme.Accent), Is.GreaterThanOrEqualTo(4.5));
        }

        Assert.That(HostWindowTheme.Red, Is.EqualTo(new BrandRgb(0xF5, 0xA6, 0x8F)));
        Assert.That(HostWindowTheme.Amber, Is.EqualTo(new BrandRgb(0xF1, 0xC6, 0x7E)));
    }

    [Test]
    public void OfflineServerPolicy_DisablesOwnBrandRule()
    {
        try
        {
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = id => id != "whitelabel-classic:whitelabel-client";
            Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client"), Is.False);
            Assert.That(HostWindowTheme.Resolve(null, null, null, null).IsBranded, Is.False);
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = null;
        }
    }

    [Test]
    public void LogoCache_UrlValidation_AllowsOnlyHttpAndHttps()
    {
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl("https://example.com/logo.png"), Is.True);
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl("http://localhost:8080/logo.png"), Is.True);
        Assert.That(HostBrandLogoCache.ResolveLogoUrl("/uploads/logo.png", 9090), Is.EqualTo("http://127.0.0.1:9090/uploads/logo.png"));
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl("//evil.com/logo.png"), Is.False);
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl("javascript:alert(1)"), Is.False);
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl("ftp://example.com/logo.png"), Is.False);
        Assert.That(HostBrandLogoCache.IsAllowedLogoUrl(string.Empty), Is.False);
    }

    [Test]
    public async Task LogoCache_SameUrlWithNewPictureRefreshesCache()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-brand-refresh-{Guid.NewGuid():N}");
        try
        {
            var version = 1;
            using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes($"PNG_V{version}")),
            });
            using var client = new HttpClient(handler);

            var first = await HostBrandLogoCache.FetchAndCacheAsync(root, "/uploads/logo.png", CancellationToken.None, client, webPort: 8080);
            Assert.That(first, Is.EqualTo(Encoding.UTF8.GetBytes("PNG_V1")));

            version = 2;
            var second = await HostBrandLogoCache.FetchAndCacheAsync(root, "/uploads/logo.png", CancellationToken.None, client, webPort: 8080);
            Assert.That(second, Is.EqualTo(Encoding.UTF8.GetBytes("PNG_V2")));
            Assert.That(HostBrandLogoCache.TryGetCachedBytes(root, "/uploads/logo.png", webPort: 8080), Is.EqualTo(Encoding.UTF8.GetBytes("PNG_V2")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public async Task LogoCache_CachesLocallyAndFallsBackOnFailure()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-brand-logo-{Guid.NewGuid():N}");
        try
        {
            var pngStub = Encoding.UTF8.GetBytes("PNG_BYTES");
            using var okHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pngStub) });
            using var okClient = new HttpClient(okHandler);

            var fetched = await HostBrandLogoCache.FetchAndCacheAsync(root, "https://example.com/logo.png", CancellationToken.None, okClient);
            Assert.That(fetched, Is.EqualTo(pngStub));
            Assert.That(HostBrandLogoCache.TryGetCachedBytes(root, "https://example.com/logo.png"), Is.EqualTo(pngStub));
            Assert.That(HostBrandLogoCache.TryGetCachedBytes(root, "https://example.com/other.png"), Is.Null);

            using var failHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
            using var failClient = new HttpClient(failHandler);
            var missing = await HostBrandLogoCache.FetchAndCacheAsync(root, "https://example.com/missing.png", CancellationToken.None, failClient);
            Assert.That(missing, Is.Null);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
