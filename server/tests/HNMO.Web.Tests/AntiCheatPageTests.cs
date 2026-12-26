// <copyright file="AntiCheatPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Integration checks for <see cref="AntiCheat"/> route and audit log storage.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AntiCheatPageTests
{
    /// <summary>
    /// The strike limit setting says in English and Vietnamese that it only logs (owner decision 5 Dec 2026): no "kick"
    /// label, and a note that nobody is disconnected.
    /// </summary>
    /// <param name="culture">The page language.</param>
    /// <param name="label">The expected label.</param>
    /// <param name="note">The expected note.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "Strike Limit (log only)", "Only logs. Nobody is disconnected.")]
    [TestCase("vi", "Ngưỡng Vi Phạm (chỉ ghi lại)", "Chỉ ghi lại. Không ai bị ngắt kết nối.")]
    public async Task TheStrikeLimitSaysItOnlyLogsAsync(string culture, string label, string note)
    {
        var previous = CultureInfo.CurrentUICulture;
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-ac-page-{Guid.NewGuid():N}.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration configuration;
            using (var setup = provider.CreateNewContext())
            {
                configuration = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(AntiCheatPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new AntiCheatConfiguration { FileName = file });
                configuration.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton(Mock.Of<ILogger<AntiCheat>>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = context.Render<AntiCheat>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("#acStrikeLimit"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

            Assert.That(cut.Find("label[for=acStrikeLimit]").TextContent.Trim(), Is.EqualTo(label));
            Assert.That(cut.Find("#acStrikeLimitHelp").TextContent.Trim(), Is.EqualTo(note));
            Assert.That(cut.FindAll("[role=status] a[href=host-profile]"), Is.Empty, "nothing is held back here");
            HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
            cut.Render();
            Assert.That(cut.FindAll("[role=status] a[href=host-profile]"), Has.Count.EqualTo(1), "a host without a linked account is told what is held back");
            Assert.That(cut.FindAll("#acStrikeLimit"), Has.Count.EqualTo(1), "the settings stay on the page");
            Assert.That(cut.Find("#acMaxAgi").GetAttribute("max"), Is.EqualTo("16777216"), "a server whose players have more than 65,535 agility can set the limit above them");
            Assert.That(cut.Markup, Does.Not.Contain("Strikes Before Kick").And.Not.Contain("Ngưỡng Vi Phạm Ngắt"));
        }
        finally
        {
            HNMO.GameLogic.HostFeatureSource.Use(null);
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>Verifies <see cref="AntiCheat"/> exposes route <c>/anti-cheat</c> and audit store clear/append works cleanly.</summary>
    [Test]
    public void RegistersRouteAndManagesAuditEntries()
    {
        var routeAttr = typeof(AntiCheat)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/anti-cheat"));

        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-ac-page-{Guid.NewGuid():N}.json");
        try
        {
            var store = AntiCheatAuditStore.Open(tempFile);
            store.Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = DateTime.UtcNow,
                    Account = "test1",
                    Character = "Knight1",
                    IpAddress = "198.51.100.5",
                    ViolationType = "SafeZoneAttack",
                    Details = "Blocked in Lorencia",
                    ActionTaken = "Blocked",
                },
                50);
            Assert.That(store.ListRecent(), Has.Count.EqualTo(1));
            store.Clear();
            Assert.That(store.ListRecent(), Is.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
