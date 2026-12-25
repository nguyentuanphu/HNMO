// <copyright file="ItemDefinitionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.ItemDefinitions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Integration checks for the Item Definitions Admin page and public website override feed.
/// </summary>
[TestFixture]
public class ItemDefinitionsPageTests
{
    private string? _statePath;

    /// <summary>Initializes isolated <see cref="HNMO.GameLogic.PlugIns.HnmoStateStore"/> storage.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-items-web-{Guid.NewGuid():N}.json");
        ItemDefinitionStateStore.FilePath = this._statePath;
    }

    /// <summary>Removes temporary test state.</summary>
    [TearDown]
    public void TearDown()
    {
        ItemDefinitionStateStore.FilePath = ItemDefinitionStateStore.DefaultFilePath;
        if (this._statePath is not null && File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies <see cref="ItemDefinitions"/> declares route <c>/item-definitions</c> and <see cref="WebsiteItemsController"/> exposes stored overrides.</summary>
    [Test]
    public void ExposesRouteAndWebsiteFeed()
    {
        var routeAttr = typeof(ItemDefinitions).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/item-definitions"));

        ItemDefinitionStateStore.Upsert(new ItemClientMetadata
        {
            Group = 0,
            Number = 50,
            NameEn = "Test Halberd",
            NameVi = "Kích Thử Nghiệm",
            Width = 2,
            Height = 4,
            DropLevel = 75,
            StrengthRequirement = 400,
            GlowColor = "azure",
            TooltipTextEn = "Test note EN",
            TooltipTextVi = "Ghi chú VI",
        });

        var controller = new WebsiteItemsController
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };
        var result = controller.Get() as OkObjectResult;
        Assert.That(result, Is.Not.Null);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        Assert.That(doc.RootElement.GetProperty("count").GetInt32(), Is.EqualTo(1));
        var first = doc.RootElement.GetProperty("items")[0];
        Assert.That(first.GetProperty("name").GetProperty("vi").GetString(), Is.EqualTo("Kích Thử Nghiệm"));
        Assert.That(first.GetProperty("glowColor").GetString(), Is.EqualTo("azure"));
        Assert.That(first.GetProperty("tooltip").GetProperty("en").GetString(), Is.EqualTo("Test note EN"));
    }

    /// <summary>A new item for a slot needs classes, and gets both; undoing a change of another item restores the server's values.</summary>
    [Test]
    public void NewItemGetsSlotAndClassesAndUndoRestoresTheServer()
    {
        using var context = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider().CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        var slot = context.CreateNew<HNMO.DataModel.Configuration.Items.ItemSlotType>();
        slot.Description = new LocalizedString("Helm");
        config.ItemSlotTypes.Add(slot);
        var knight = context.CreateNew<CharacterClass>();
        knight.Number = 4;
        knight.Name = new LocalizedString("Dark Knight");
        config.CharacterClasses.Add(knight);
        var sword = context.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        (sword.Group, sword.Number, sword.Width, sword.Height, sword.DropLevel, sword.Name) = (0, 1, 1, 2, 10, new LocalizedString("Sword"));
        config.Items.Add(sword);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings());
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(dataSource.Object);
        ctx.Services.AddSingleton(hostSettings.Object);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<ILogger<ItemDefinitions>>());
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        var cut = ctx.Render<ItemDefinitions>();
        void Click(string text) => cut.WaitForElements("button").First(b => b.TextContent.Trim() == text).Click();

        Click("Edit");
        cut.FindAll("input[type=number][max='255']")[0].Change("77");
        Click("Save Item Definition");
        cut.WaitForAssertion(() => Assert.That(sword.DropLevel, Is.EqualTo(77)));
        cut.WaitForElement("#item-reset").Click();
        cut.WaitForAssertion(() => Assert.That(sword.DropLevel, Is.EqualTo(10)));
        Assert.That(ItemDefinitionStateStore.GetAll(), Is.Empty);

        cut.WaitForElements("button").First(b => b.TextContent.Contains("New", StringComparison.Ordinal)).Click();
        cut.WaitForElement("#item-slot").Change("0");
        Click("Save Item Definition");
        Assert.That(config.Items, Has.Count.EqualTo(1), "nobody could wear it");
        cut.WaitForElement("#item-class-4").Change(true);
        Click("Save Item Definition");
        cut.WaitForAssertion(() => Assert.That(config.Items, Has.Count.EqualTo(2)));
        var created = config.Items.Last();
        Assert.That(created.ItemSlot, Is.SameAs(slot));
        Assert.That(created.QualifiedCharacters, Is.EqualTo(new[] { knight }));
    }

    /// <summary>i326: remote admins see only the loose Data folder name (and sync status/toast), while host sees full path only in <c>&lt;details&gt;</c>.</summary>
    [Test]
    public void DataRootPathIsHiddenFromRemoteAdminsAndBehindDetailsOnHost()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-item-parent-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(tempRoot, "Data");
        Directory.CreateDirectory(Path.Combine(dataDir, "Items"));
        File.WriteAllText(Path.Combine(dataDir, "Items", "Group00_Sword.json"), """{"items":[]}""");
        try
        {
            ItemDefinitionStateStore.Upsert(new ItemClientMetadata { Group = 0, Number = 1, NameEn = "Sword", NameVi = "Kiếm", Width = 1, Height = 2 });

            static BunitContext CreateContext(string dataPath, IHttpContextAccessor httpAccessor, Mock<IToastService> toast)
            {
                var gameConfig = new Mock<GameConfiguration>();
                gameConfig.SetupGet(c => c.Items).Returns([]);
                var dataSource = new Mock<IDataSource<GameConfiguration>>();
                dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IContext>());
                dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig.Object);

                var hostSettings = new Mock<IHostSettingsService>();
                hostSettings.Setup(s => s.Load()).Returns(new HostSettings { DataPath = dataPath });

                var ctx = new BunitContext();
                ctx.Services.AddSingleton(dataSource.Object);
                ctx.Services.AddSingleton(hostSettings.Object);
                ctx.Services.AddSingleton(toast.Object);
                ctx.Services.AddSingleton(Mock.Of<ILogger<ItemDefinitions>>());
                ctx.Services.AddSingleton(httpAccessor);
                return ctx;
            }

            var remoteHttp = new DefaultHttpContext();
            remoteHttp.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            remoteHttp.Request.Host = new HostString("localhost", 8095);
            remoteHttp.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
            var remoteToast = new Mock<IToastService>();
            using var remoteCtx = CreateContext(dataDir, new HttpContextAccessor { HttpContext = remoteHttp }, remoteToast);
            var remoteCut = remoteCtx.Render<ItemDefinitions>();
            remoteCut.WaitForState(() => remoteCut.FindAll("#item-data-root-info").Count > 0);
            remoteCut.FindAll("button").First(b => b.TextContent.Contains("Sync to Data Folder")).Click();

            Assert.Multiple(() =>
            {
                Assert.That(remoteCut.Find("#item-data-root-info").TextContent, Does.Contain("Data"));
                Assert.That(remoteCut.Markup, Does.Not.Contain(tempRoot));
                Assert.That(remoteCut.FindAll("#item-data-root-details"), Is.Empty);
                remoteToast.Verify(t => t.ShowSuccess(It.Is<string>(m => m.Contains("Data", StringComparison.Ordinal) && !m.Contains(tempRoot, StringComparison.Ordinal)), null));
            });

            var hostHttp = new DefaultHttpContext();
            hostHttp.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            hostHttp.Request.Host = new HostString("localhost", 8095);
            using var hostCtx = CreateContext(dataDir, new HttpContextAccessor { HttpContext = hostHttp }, new Mock<IToastService>());
            var hostCut = hostCtx.Render<ItemDefinitions>();
            hostCut.WaitForState(() => hostCut.FindAll("#item-data-root-details").Count > 0);
            var info = hostCut.Find("#item-data-root-info");
            var details = hostCut.Find("#item-data-root-details");
            var withoutDetails = info.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(withoutDetails, Does.Contain("Data").And.Not.Contain(tempRoot));
                Assert.That(details.QuerySelector("summary")!.TextContent, Is.EqualTo("Show details"));
                Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(dataDir));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>i326: remote sync <c>IOException</c> referencing a child file under <c>_resolvedDataRoot</c> scrubs parent directories.</summary>
    [Test]
    public void RemoteSyncIoErrorScrubsChildFileParentPath()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-item-io-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(tempRoot, "Data");
        var swordFile = Path.Combine(dataDir, "Items", "Group00_Sword.json");
        Directory.CreateDirectory(Path.Combine(dataDir, "Items"));
        File.WriteAllText(swordFile, """{"items":[]}""");
        try
        {
            ItemDefinitionStateStore.Upsert(new ItemClientMetadata { Group = 0, Number = 1, NameEn = "Sword", NameVi = "Kiếm", Width = 1, Height = 2 });
            using var fileLock = new FileStream(swordFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var gameConfig = new Mock<GameConfiguration>();
            gameConfig.SetupGet(c => c.Items).Returns([]);
            var dataSource = new Mock<IDataSource<GameConfiguration>>();
            dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IContext>());
            dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig.Object);

            var hostSettings = new Mock<IHostSettingsService>();
            hostSettings.Setup(s => s.Load()).Returns(new HostSettings { DataPath = dataDir });

            var remoteHttp = new DefaultHttpContext();
            remoteHttp.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            remoteHttp.Request.Host = new HostString("localhost", 8095);
            remoteHttp.Request.Headers["X-Forwarded-For"] = "203.0.113.5";

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(dataSource.Object);
            ctx.Services.AddSingleton(hostSettings.Object);
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton(Mock.Of<ILogger<ItemDefinitions>>());
            ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = remoteHttp });

            var cut = ctx.Render<ItemDefinitions>();
            cut.WaitForState(() => cut.FindAll("#item-data-root-info").Count > 0);
            cut.FindAll("button").First(b => b.TextContent.Contains("Sync to Data Folder")).Click();

            var alert = cut.Find(".alert-danger");
            Assert.Multiple(() =>
            {
                Assert.That(alert.TextContent, Does.Contain("Group00_Sword.json"));
                Assert.That(alert.TextContent, Does.Not.Contain(tempRoot));
                Assert.That(cut.Markup, Does.Not.Contain(tempRoot));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
