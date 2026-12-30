// <copyright file="AdminCommunityLinksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Bunit;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Unit and component tests for <see cref="HubCommunityLinksService"/> and <see cref="AdminCommunityLinks"/>
/// (<c>UX-GUIDE-38</c>, <c>community-links.schema.json</c>).
/// </summary>
[TestFixture]
public sealed class AdminCommunityLinksTests
{
    private string _tempDir = null!;
    private string _cachePath = null!;

    /// <summary>Creates an isolated temporary cache directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-community-links-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._cachePath = Path.Combine(this._tempDir, "hub-community-links.json");
    }

    /// <summary>Cleans up the temporary cache directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Validates strict HTTPS-only URLs and explicit denial of GitHub/GitLab, HTTP, IPv4, localhost, and script schemes.</summary>
    [Test]
    public void UrlValidationRejectsUnsafeAndGitHubHosts()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://discord.gg/hnmo-community", "discord"), Is.True);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://discord.com/invite/hnmo123", "discord"), Is.True);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://zalo.me/g/hnmo99", "zalo"), Is.True);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://oa.zaloapp.com/hnmo", "zalo"), Is.True);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://hnmo.au/support", "support"), Is.True);

            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("http://discord.gg/hnmo", "discord"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://" + "github." + "com/example/server", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://gist." + "github." + "com/abc", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://gitlab.com/org/repo", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://127.0.0.1/discord", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://localhost/discord", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://panel.local/discord", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("javascript:alert(1)", "official-site"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://user:pass@discord.gg/hnmo", "discord"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://evil.example.com/invite", "discord"), Is.False);
            Assert.That(HubCommunityLinksService.IsSafeCommunityUrl("https://evil.example.com/zalo", "zalo"), Is.False);
        });
    }

    /// <summary>Verifies masterEnabled=false hides all links while preserving the cached revision, and per-link/surface filtering works.</summary>
    [Test]
    public void MasterKillSwitchAndSurfaceFilteringWorkCorrectly()
    {
        var now = new DateTimeOffset(2026, 12, 30, 3, 0, 0, TimeSpan.Zero);
        var service = new HubCommunityLinksService(this._cachePath, utcNow: () => now);

        var enabledPayload = BuildPayloadJson(
            masterEnabled: true,
            revision: 3,
            links:
            [
                BuildLink("zalo-group", "zalo", true, "https://zalo.me/g/hnmo", "Zalo Group", "Nhóm Zalo", ["admin-panel"], order: 20, revision: 2),
                BuildLink("discord-main", "discord", true, "https://discord.gg/hnmo", "Discord", "Discord", ["launcher", "admin-panel"], order: 10, revision: 3),
                BuildLink("launcher-only", "official-site", true, "https://hnmo.au", "Website", "Trang chủ", ["launcher"], order: 5, revision: 1),
                BuildLink("disabled-support", "support", false, "https://hnmo.au/help", "Support", "Hỗ trợ", ["admin-panel"], order: 15, revision: 1),
            ]);

        Assert.That(service.TryApplyPayload(enabledPayload), Is.True);
        var visible = service.GetAdminPanelLinks();
        Assert.That(visible.Select(l => l.Id), Is.EqualTo(new[] { "discord-main", "zalo-group" }));

        var disabledPayload = BuildPayloadJson(
            masterEnabled: false,
            revision: 4,
            links:
            [
                BuildLink("discord-main", "discord", true, "https://discord.gg/hnmo", "Discord", "Discord", ["admin-panel"], order: 10, revision: 3),
            ]);

        Assert.That(service.TryApplyPayload(disabledPayload), Is.True);
        Assert.That(service.GetAdminPanelLinks(), Is.Empty);

        // Older revision rollback must be rejected.
        Assert.That(service.TryApplyPayload(enabledPayload), Is.False);
    }

    /// <summary>Verifies offline cache persistence across service restarts and expiration after offlineFallbackMaxAgeDays.</summary>
    [Test]
    public void OfflineCacheFallbackPersistsAndExpiresAfterMaxAge()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var writer = new HubCommunityLinksService(this._cachePath, utcNow: () => t0);

        var payload = BuildPayloadJson(
            masterEnabled: true,
            revision: 1,
            offlineFallbackMaxAgeDays: 7,
            links:
            [
                BuildLink("discord-main", "discord", true, "https://discord.gg/hnmo", "Join Discord", "Vào Discord", ["admin-panel"], order: 1, revision: 1),
            ]);
        Assert.That(writer.TryApplyPayload(payload, "hub-cdn-fetch"), Is.True);

        // Fresh instance within 7 days serves cached link offline.
        var readerWithinAge = new HubCommunityLinksService(this._cachePath, utcNow: () => t0.AddDays(6));
        Assert.That(readerWithinAge.GetAdminPanelLinks(), Has.Count.EqualTo(1));

        // Fresh instance past 7 days fails closed.
        var readerExpired = new HubCommunityLinksService(this._cachePath, utcNow: () => t0.AddDays(8));
        Assert.That(readerExpired.GetAdminPanelLinks(), Is.Empty);
    }

    /// <summary>Verifies unknown schemaVersion and GitHub text in labels are rejected.</summary>
    [Test]
    public void InvalidSchemaVersionAndGitHubLabelsAreRejected()
    {
        var service = new HubCommunityLinksService(this._cachePath);

        var badSchema = BuildPayloadJson(
            schemaVersion: 2,
            masterEnabled: true,
            revision: 1,
            links: []);
        Assert.That(service.TryApplyPayload(badSchema), Is.False);

        var githubLabel = BuildPayloadJson(
            masterEnabled: true,
            revision: 1,
            links:
            [
                BuildLink("discord-main", "discord", true, "https://discord.gg/hnmo", "github." + "com/hnmo", "Discord", ["admin-panel"], order: 1, revision: 1),
            ]);
        Assert.That(service.TryApplyPayload(githubLabel), Is.False);
    }

    /// <summary>Verifies <see cref="AdminCommunityLinks"/> renders EN/VI labels and hides when Hub disables links.</summary>
    [Test]
    public void ComponentRendersLocalizedButtonsAndHidesWhenDisabled()
    {
        var now = new DateTimeOffset(2026, 12, 30, 3, 0, 0, TimeSpan.Zero);
        var service = new HubCommunityLinksService(this._cachePath, utcNow: () => now);
        service.TryApplyPayload(BuildPayloadJson(
            masterEnabled: true,
            revision: 1,
            links:
            [
                BuildLink("discord-main", "discord", true, "https://discord.gg/hnmo", "Join Discord", "Vào Discord", ["admin-panel"], order: 1, revision: 1),
                BuildLink("zalo-main", "zalo", true, "https://zalo.me/g/hnmo", "Zalo Group", "Nhóm Zalo", ["admin-panel"], order: 2, revision: 1),
            ]));

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(service);

            var cut = ctx.Render<AdminCommunityLinks>();
            var discord = cut.Find("#community-link-discord-main");
            var zalo = cut.Find("#community-link-zalo-main");

            Assert.Multiple(() =>
            {
                Assert.That(discord.GetAttribute("href"), Is.EqualTo("https://discord.gg/hnmo"));
                Assert.That(discord.GetAttribute("target"), Is.EqualTo("_blank"));
                Assert.That(discord.GetAttribute("rel"), Is.EqualTo("noopener noreferrer"));
                Assert.That(discord.TextContent.Trim(), Is.EqualTo("Vào Discord"));
                Assert.That(zalo.GetAttribute("href"), Is.EqualTo("https://zalo.me/g/hnmo"));
                Assert.That(zalo.TextContent.Trim(), Is.EqualTo("Nhóm Zalo"));
            });

            // Hub disables masterEnabled -> component updates and renders empty.
            service.TryApplyPayload(BuildPayloadJson(masterEnabled: false, revision: 2, links: []));
            cut.WaitForState(() => cut.FindAll("#admin-community-links").Count == 0);
            Assert.That(cut.Markup.Trim(), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private static string BuildPayloadJson(
        bool masterEnabled,
        long revision,
        object[] links,
        int schemaVersion = 1,
        int offlineFallbackMaxAgeDays = 14)
        => JsonSerializer.Serialize(new
        {
            schemaVersion,
            masterEnabled,
            revision,
            updatedAtUtc = "2026-12-30T03:00:00Z",
            offlineFallbackMaxAgeDays,
            supportedLocales = new[] { "en", "vi" },
            links,
        });

    private static object BuildLink(
        string id,
        string kind,
        bool enabled,
        string url,
        string en,
        string vi,
        string[] surfaces,
        int order,
        long revision)
        => new
        {
            id,
            kind,
            enabled,
            url,
            label = new { en, vi },
            surfaces,
            order,
            updatedAtUtc = "2026-12-30T03:00:00Z",
            revision,
            openExternally = true,
        };
}
