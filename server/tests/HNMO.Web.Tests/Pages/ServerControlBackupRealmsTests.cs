// <copyright file="ServerControlBackupRealmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Bunit;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// i273: the backup list of the Server control page names each backup's file and the realms it holds, and a backup that
/// lacks a realm the launcher refused is restored only when the host presses "Restore anyway".
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerControlBackupRealmsTests
{
    private const string Status = """
        {"webGame":true,"database":true,"gameServer":true,"launcherEnabled":true,"isLaunching":false,"autoStartEnabled":false,"serviceInstalled":false,"backupTotalBytes":3145728,
         "backups":[
           {"fileName":"hnmo-backup-20261219-140000.zip","sizeBytes":2097152,"createdSydney":"2026-12-19 14:00:00","databases":["hnmo","hnmo_s9","hnmo_arena","hnmo_classic"]},
           {"fileName":"hnmo-backup-20261201-090000.zip","sizeBytes":1048576,"createdSydney":"2026-12-01 09:00:00","databases":null}]}
        """;

    private CultureInfo _previousCulture = null!;
    private Func<string?>? _previousUrl;

    /// <summary>Keeps the culture and launcher address hook.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousUrl = ServerControl.LauncherUrlForTests;
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        CultureInfo.CurrentUICulture = new CultureInfo("en");
    }

    /// <summary>Puts them back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        ServerControl.LauncherUrlForTests = this._previousUrl;
    }

    /// <summary>Each row shows the file name the launcher sends and the realms inside; an older backup says unknown.</summary>
    [Test]
    public void BackupRowsShowFileNameAndRealms()
    {
        var handler = new LauncherStub();
        using var context = NewContext();
        using var client = new HttpClient(handler);
        var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        page.WaitForAssertion(() => Assert.That(page.FindAll(".server-control-backup-realms"), Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));

        Assert.That(page.Markup, Does.Contain("hnmo-backup-20261219-140000.zip"));
        var realms = page.FindAll(".server-control-backup-realms").Select(e => e.TextContent.Trim()).ToList();
        Assert.That(realms[0], Is.EqualTo("Season 6.3, Season 9, Arena, Classic 0.97d"));
        Assert.That(realms[1], Is.EqualTo("Unknown (older backup)"));
    }

    /// <summary>Refused for a missing realm: the page offers "Restore anyway", which sends allowMissingRealms.</summary>
    [Test]
    public void RefusedRestoreOffersRestoreAnyway()
    {
        var handler = new LauncherStub();
        using var context = NewContext();
        using var client = new HttpClient(handler);
        var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        page.WaitForAssertion(() => Assert.That(page.FindAll(".server-control-backup-realms"), Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));

        page.FindAll("button").First(b => b.TextContent.Trim() == "Restore").Click();
        page.Find("#server-control-restore-yes").Click();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-control-restore-anyway"), Is.Not.Empty), TimeSpan.FromSeconds(10));
        Assert.That(handler.RestoreBodies.Single(), Does.Not.Contain("allowMissingRealms"));

        page.Find("#server-control-restore-anyway-yes").Click();
        page.WaitForAssertion(() => Assert.That(handler.RestoreBodies, Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));
        Assert.That(handler.RestoreBodies[1], Does.Contain("\"allowMissingRealms\":true").And.Contain("hnmo-backup-20261219-140000.zip"));
    }

    /// <summary>The copies which HNMO kept are listed with date and size; one is only deleted after a second click.</summary>
    [Test]
    public void OldWorldsAreListedAndDeletedOnlyAfterAsking()
    {
        var handler = new LauncherStub();
        using var context = NewContext();
        using var client = new HttpClient(handler);
        var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        page.WaitForState(() => page.FindAll(".server-control-old-world").Count == 2, TimeSpan.FromSeconds(10));
        var rows = page.FindAll(".server-control-old-world").Select(row => row.TextContent).ToList();
        Assert.That(rows[0], Does.Contain("2026-12-23 00:12").And.Contain("Season 6.3 and the accounts").And.Contain("12.0 MB"));
        Assert.That(rows[1], Does.Contain("2026-12-22 23:00").And.Not.Contain("accounts"));

        page.FindAll(".server-control-old-world button")[1].Click();
        Assert.That(handler.Deleted, Is.Empty);
        page.Find("#server-control-old-world-yes").Click();
        page.WaitForState(() => page.FindAll(".server-control-old-world").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(handler.Deleted, Is.EqualTo(new[] { "hnmo_s6_old_20261222120000" }));
    }

    /// <summary>Refused for an older unverified backup: the page offers a confirmation banner that sends allowLegacyUnverified.</summary>
    [Test]
    public void LegacyUnverifiedRestoreOffersConfirmBanner()
    {
        var handler = new LauncherStub { FirstRestoreKey = "legacyBackupUnverified" };
        using var context = NewContext();
        using var client = new HttpClient(handler);
        var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        page.WaitForAssertion(() => Assert.That(page.FindAll(".server-control-backup-realms"), Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));

        page.FindAll("button").First(b => b.TextContent.Trim() == "Restore").Click();
        page.Find("#server-control-restore-yes").Click();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-control-restore-legacy"), Is.Not.Empty), TimeSpan.FromSeconds(10));
        Assert.That(page.Find("#server-control-restore-legacy").TextContent, Does.Contain("older backup, not checksum-verified"));
        Assert.That(handler.RestoreBodies.Single(), Does.Not.Contain("allowLegacyUnverified"));

        page.Find("#server-control-restore-legacy-yes").Click();
        page.WaitForAssertion(() => Assert.That(handler.RestoreBodies, Has.Count.EqualTo(2)), TimeSpan.FromSeconds(10));
        Assert.That(handler.RestoreBodies[1], Does.Contain("\"allowLegacyUnverified\":true").And.Contain("hnmo-backup-20261219-140000.zip"));
    }

    /// <summary>A backup made while the coins couldn't be held says so, in the host's language; a normal one doesn't.</summary>
    /// <param name="language">The language of the page.</param>
    /// <param name="coinsAgree">What the launcher answers.</param>
    /// <param name="expected">Part of the message.</param>
    [TestCase("en", "false", "may not match")]
    [TestCase("vi", "false", "có thể không khớp")]
    [TestCase("en", "true", "Backup created.")]
    [TestCase("vi", "true", "Đã tạo bản sao lưu.")]
    public void BackupSaysWhenCoinsMayNotMatch(string language, string coinsAgree, string expected)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        var handler = new LauncherStub { BackupAnswer = $$"""{"databaseDump":true,"coinsAgree":{{coinsAgree}}}""" };
        using var context = NewContext();
        using var client = new HttpClient(handler);
        var page = context.Render<ServerControl>(p => p.Add(c => c.Client, client));
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-control-backup-now"), Is.Not.Empty), TimeSpan.FromSeconds(10));

        page.Find("#server-control-backup-now").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#server-control-message").TextContent, Does.Contain(expected)), TimeSpan.FromSeconds(10));
    }

    private static BunitContext NewContext()
    {
        var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");
        return context;
    }

    private sealed class LauncherStub : HttpMessageHandler
    {
        public string FirstRestoreKey { get; init; } = "restoreMissingRealms";

        public string? BackupAnswer { get; init; }

        public List<string> RestoreBodies { get; } = [];

        public List<string> Deleted { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/api/control/restore")
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                lock (this.RestoreBodies)
                {
                    this.RestoreBodies.Add(body);
                }

                return body.Contains("allowMissingRealms\":true", StringComparison.Ordinal) || body.Contains("allowLegacyUnverified\":true", StringComparison.Ordinal)
                    ? Json(HttpStatusCode.OK, """{"ok":true,"dbRestored":true,"message":"Backup and database restored."}""")
                    : Json(HttpStatusCode.Conflict, $$"""{"ok":false,"messageKey":"{{this.FirstRestoreKey}}","message":"Confirmation required.","missingDatabases":["hnmo_s9"]}""");
            }

            if (this.BackupAnswer is { } backupAnswer && request.RequestUri!.AbsolutePath == "/api/control/backup")
            {
                return Json(HttpStatusCode.OK, backupAnswer);
            }

            if (request.RequestUri!.AbsolutePath == "/api/control/old-worlds/delete")
            {
                using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                this.Deleted.Add(body.RootElement.GetProperty("name").GetString()!);
                return Json(HttpStatusCode.OK, """{"ok":true}""");
            }

            if (request.RequestUri.AbsolutePath == "/api/control/old-worlds")
            {
                var rows = new[]
                {
                    """{"name":"hnmo_old_20261222131200","isSeasonSixOnly":false,"atUtc":"2026-12-22T13:12:00Z","sizeBytes":12582912}""",
                    """{"name":"hnmo_s6_old_20261222120000","isSeasonSixOnly":true,"atUtc":"2026-12-22T12:00:00Z","sizeBytes":1048576}""",
                };
                return Json(HttpStatusCode.OK, $$"""{"oldWorlds":[{{string.Join(',', rows.Where(row => !this.Deleted.Any(row.Contains)))}}]}""");
            }

            return Json(HttpStatusCode.OK, Status);
        }

        private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
            new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
