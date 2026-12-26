// <copyright file="AdminEmptyStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>Verifies every AdminPanel DataTable and standalone data table declares an empty state.</summary>
[TestFixture]
public sealed class AdminEmptyStateTests
{
    private static string PagesDirectory =>
        Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "server", "src", "Web", "AdminPanel", "Pages"));

    [Test]
    public void AllDataTables_DefineEmptyTemplate()
    {
        var filesWithDataTable = Directory.GetFiles(PagesDirectory, "*.razor")
            .Where(path => File.ReadAllText(path).Contains("<DataTable", System.StringComparison.Ordinal))
            .ToList();

        Assert.That(filesWithDataTable, Is.Not.Empty);
        foreach (var path in filesWithDataTable)
        {
            var text = File.ReadAllText(path);
            var tableCount = text.Split("<DataTable", System.StringSplitOptions.None).Length - 1;
            var emptyCount = text.Split("<EmptyTemplate>", System.StringSplitOptions.None).Length - 1;
            Assert.That(emptyCount, Is.EqualTo(tableCount), $"{Path.GetFileName(path)} has {tableCount} DataTable(s) but {emptyCount} EmptyTemplate(s).");
        }
    }

    [TestCase("AccountSafety.razor")]
    [TestCase("AdminUsers.razor")]
    [TestCase("Alliance.razor")]
    [TestCase("AuditHistory.razor")]
    [TestCase("ContentActivation.razor")]
    [TestCase("GameplayRules.razor")]
    [TestCase("RateTuning.razor")]
    public void StandaloneTables_HaveEmptyStateRows(string fileName)
    {
        var path = Path.Combine(PagesDirectory, fileName);
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("colspan="), $"{fileName} should render a colspan empty-state row when empty.");
    }

    [Test]
    public async Task ContentActivation_EmptyList_ShowsEmptyStateRow()
    {
        using var ctx = CreateContentActivationContext(out var prevCulture);
        try
        {
            var cut = ctx.Render<ContentActivation>();
            cut.WaitForAssertion(() =>
                Assert.That(cut.Markup, Does.Contain("No entries match your search or the Only active / Only inactive filter.")),
                TimeSpan.FromSeconds(15));
            await Task.CompletedTask.ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    [Test]
    public async Task ContentActivation_SearchWithNoMatch_ShowsEmptyStateRow()
    {
        using var ctx = CreateContentActivationContext(out var prevCulture, withSampleMap: true);
        try
        {
            var cut = ctx.Render<ContentActivation>();
            cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Lorencia")), TimeSpan.FromSeconds(15));

            cut.Find("input[type='search']").Input("zzznomatch");
            cut.WaitForAssertion(() =>
                Assert.That(cut.Markup, Does.Contain("No entries match your search or the Only active / Only inactive filter.")),
                TimeSpan.FromSeconds(15));
            await Task.CompletedTask.ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    private static BunitContext CreateContentActivationContext(out CultureInfo prevCulture, bool withSampleMap = false)
    {
        prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var persistence = new InMemoryPersistenceContextProvider();
        using var db = persistence.CreateNewContext();
        var config = db.CreateNew<GameConfiguration>();
        if (withSampleMap)
        {
            var map = db.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            map.IntroducedIn = GameVersion.Version029;
            config.Maps.Add(map);
        }

        db.SaveChangesAsync().GetAwaiter().GetResult();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var ops = new ContentActivationOperations(persistence, source.Object, AdminOperationTestServices.CreateExecutor(audit: new InMemoryAdminAuditRepository()), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(ops);
        ctx.Services.AddSingleton<IModalService>(new TestModalService(true));
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<ILogger<ContentActivation>>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return ctx;
    }
}
