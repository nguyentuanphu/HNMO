// <copyright file="ImportServerPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.ServerImporter;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Integration checks for <see cref="ImportServer"/> route declaration and backup store listing.
/// </summary>
[TestFixture]
public class ImportServerPageTests
{
    /// <summary>Verifies <see cref="ImportServer"/> registers route <c>/import-server</c> and backup snapshots serialize cleanly.</summary>
    [Test]
    public void RegistersRouteAndManagesBackupSnapshots()
    {
        var routeAttr = typeof(ImportServer)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/import-server"));

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-imp-page-{Guid.NewGuid():N}");
        try
        {
            var id = $"import-test-{Guid.NewGuid():N}";
            LegacyImportBackupSnapshot.SaveAtomic(tempDir, new LegacyImportBackupSnapshot
            {
                BackupId = id,
                CreatedAtSydney = "2026-11-18 21:00:00",
                SourceVersion = LegacyServerVersion.Season6,
                SummaryText = "Season6: 4 applied, 1 skipped",
            });

            var list = LegacyImportBackupSnapshot.ListAll(tempDir);
            Assert.That(list.Any(x => x.BackupId == id), Is.True);
            LegacyImportBackupSnapshot.Delete(tempDir, id);
            Assert.That(LegacyImportBackupSnapshot.TryLoad(tempDir, id), Is.Null);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>i326: remote admins cannot access the local-filesystem importer; host sees folder name by default with full path inside <c>&lt;details&gt;</c>.</summary>
    [Test]
    public void RemoteRequestsAreGatedAndHostMissingFolderShowsDetails()
    {
        var remoteHttp = new DefaultHttpContext();
        remoteHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        remoteHttp.Request.Host = new HostString("localhost", 8095);
        remoteHttp.Request.Headers["X-Forwarded-For"] = "203.0.113.10";

        var hostHttp = new DefaultHttpContext();
        hostHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        hostHttp.Request.Host = new HostString("localhost", 8095);

        using var remoteCtx = CreateCtx(remoteHttp);
        var remoteCut = remoteCtx.Render<ImportServer>();
        Assert.Multiple(() =>
        {
            Assert.That(remoteCut.FindAll("#import-server-host-only"), Has.Count.EqualTo(1));
            Assert.That(remoteCut.FindAll("input"), Is.Empty);
        });

        var missingPath = Path.Combine(Path.GetTempPath(), $"hnmo-missing-parent-{Guid.NewGuid():N}", "OldMu");
        using var hostCtx = CreateCtx(hostHttp);
        var hostCut = hostCtx.Render<ImportServer>();
        hostCut.Find("input[type='text']").Change(missingPath);
        hostCut.FindAll("button").First(b => b.TextContent.Contains("Run Dry-Run Preview")).Click();
        hostCut.WaitForState(() => hostCut.FindAll("#import-server-status").Count > 0);
        var alert = hostCut.Find("#import-server-status");
        var details = hostCut.Find("#import-server-status-details");
        var withoutDetails = alert.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(withoutDetails, Does.Contain("OldMu").And.Not.Contain(missingPath));
            Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(missingPath));
        });
    }

    /// <summary>With the accounts in a shared database, the page doesn't import accounts, and says why; the rest can be imported.</summary>
    [Test]
    public void AccountsAreNotImportedIntoOneSeasonAlone()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);
        using var context = CreateCtx(http);
        context.Services.AddSingleton(Mock.Of<ISharedPersistenceContextProvider>(shared => shared.IsSeparateDatabase == true));
        var folder = Directory.CreateTempSubdirectory("hnmo-import-").FullName;
        try
        {
            var page = context.Render<ImportServer>();
            Assert.That(page.Find("#impDb").HasAttribute("disabled"), Is.True);
            Assert.That(page.Find("#impDbOff").TextContent, Does.Contain("shared account list"));
            Assert.That(page.Find("#impDb").HasAttribute("checked"), Is.False);
            page.Find("input[type='text']").Change(folder);
            page.Find("#impDb").Change(true);
            page.FindAll("button").First(b => b.TextContent.Contains("Run Dry-Run Preview")).Click();
            page.WaitForState(() => page.FindAll("#import-server-status").Count > 0);
            Assert.That(page.Find("#import-server-status").TextContent, Does.Contain("shared account list"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static BunitContext CreateCtx(HttpContext http)
    {
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        settings.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(Path.GetTempPath(), "hnmo-settings.json"));
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
        ctx.Services.AddSingleton(Mock.Of<IPersistenceContextProvider>());
        ctx.Services.AddSingleton(settings.Object);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<ILogger<ImportServer>>());
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        ctx.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.AdminPageTitle>();
        return ctx;
    }
}
