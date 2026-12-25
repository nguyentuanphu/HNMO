// <copyright file="FixedOptionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Configuration persistence tests for <see cref="FixedOptions"/> and <see cref="FixedItemOptionsPlugIn"/>.
/// </summary>
[TestFixture]
public class FixedOptionsPageTests
{
    /// <summary>Verifies FixedItemOptions is off by default and round-trips rules via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadsDefaultOffStateAndPersistsFixedOptionRulesAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(FixedItemOptionsPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (_, activeBefore, savedBefore) = await PlugInSettings.ReadStoredAsync<FixedItemOptionsConfiguration>(
            persistence,
            typeof(FixedItemOptionsPlugIn),
            default).ConfigureAwait(false);
        Assert.That(activeBefore, Is.False);
        Assert.That(savedBefore, Is.Null);

        using (var editCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var stored = (await editCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .First(r => r.TypeId == typeof(FixedItemOptionsPlugIn).GUID);
            stored.IsActive = true;
            stored.CustomConfiguration = JsonSerializer.Serialize(new FixedItemOptionsConfiguration
            {
                Enabled = true,
                Rules =
                [
                    new FixedItemOptionRule
                    {
                        Id = "ds_swords",
                        Label = "DS Box Swords Luck",
                        ItemGroup = 0,
                        ItemNumber = -1,
                        SourceFilter = "box_event",
                        PinLuck = true,
                        MinLevel = 7,
                    },
                ],
            });
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, activeAfter, savedAfter) = await PlugInSettings.ReadStoredAsync<FixedItemOptionsConfiguration>(
            persistence,
            typeof(FixedItemOptionsPlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(activeAfter, Is.True);
        Assert.That(savedAfter, Is.Not.Null);
        Assert.That(savedAfter!.Rules[0].PinLuck, Is.True);
        Assert.That(savedAfter.Rules[0].MinLevel, Is.EqualTo(7));
        Assert.That(savedAfter.Rules[0].SourceFilter, Is.EqualTo("box_event"));
    }

    /// <summary>The notice names the converted rules with their options, and once confirmed it stays away; the rules don't change.</summary>
    /// <param name="language">The language.</param>
    /// <param name="option">The name of an option in this language.</param>
    /// <returns>Async task.</returns>
    [TestCase("en", "Attack speed")]
    [TestCase("vi", "Tốc độ đánh")]
    public async Task ConvertedRulesAreShownOnceAsync(string language, string option)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var (context, row) = await CreateAsync(FixedItemOptionsConversion.Convert("""{"Enabled":true,"Rules":[{"Id":"a","Label":"Swords","ItemGroup":0,"ForcedExcellentBits":1},{"Id":"b","Label":"Untouched"}]}""")!).ConfigureAwait(false);
            using var ui = context;
            var notice = ui.Render<FixedOptionsChangeNotice>();
            notice.WaitForElement("#fixed-options-change-notice");
            Assert.That(notice.Markup, Does.Contain("Swords").And.Contain(option).And.Not.Contain("Untouched"));

            await notice.Find("#fixed-options-change-confirm").ClickAsync(new()).ConfigureAwait(false);
            notice.WaitForState(() => notice.FindAll("#fixed-options-change-notice").Count == 0);

            var saved = row.GetConfiguration<FixedItemOptionsConfiguration>(null)!;
            Assert.That(saved.Rules.Select(rule => rule.ForcedExcellentBits), Is.EqualTo(new[] { 21, 0 }));
            Assert.That(saved.AreExcellentBitsConverted, Is.True);
            Assert.That(ui.Render<FixedOptionsChangeNotice>().FindAll("#fixed-options-change-notice"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Each excellent option has its own box: clearing the third one saves exactly that, and the rules count as converted.</summary>
    [Test]
    public void ClearingAnOptionSavesExactlyThisOne()
    {
        using var page = CreatePage();
        var cut = page.Render<FixedOptions>(".fio-rule");
        var boxes = cut.FindAll("#fio-0-bits input");
        Assert.That(boxes, Has.Count.EqualTo(3), "the options 1, 3 and 6 are chosen");
        boxes[1].Change(false);
        page.SaveAndCompare(cut, "#fio-save", c => c.Rules[0].ForcedExcellentBits = 33);
        Assert.That(page.Saved.AreExcellentBitsConverted, Is.True);
    }

    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<FixedOptions>(".fio-rule");
        cut.Find("#fio-0-label").Change("Changed");
        page.SaveAndCompare(cut, "#fio-save", c => c.Rules[0].Label = "Changed");
    }

    /// <summary>The items are chosen by kind or by name, and the sentence of the rule follows.</summary>
    [Test]
    public void ARuleIsWrittenWithNames()
    {
        using var page = CreatePage();
        var cut = page.Render<FixedOptions>(".fio-rule");
        cut.Find("#fio-1-kind").Change("0");
        Assert.That(cut.FindAll(".fio-rule")[1].QuerySelector("strong")!.TextContent, Is.EqualTo("All: Swords: always luck"));
        cut.Find("#fio-1-kind").Change("one");
        page.Choose(cut, "fio-1-item", "Jewel of Bless");
        cut.Find("#fio-1-source").Change("drop");
        cut.Find("#fio-1-level").Change("9");
        Assert.That(cut.FindAll(".fio-rule")[1].QuerySelector("strong")!.TextContent, Is.EqualTo("Jewel of Bless from monsters: always luck and at least level +9"));
        page.SaveAndCompare(cut, "#fio-save", c => (c.Rules[1].ItemGroup, c.Rules[1].ItemNumber, c.Rules[1].SourceFilter, c.Rules[1].MinLevel) = (14, 13, "drop", 9));
    }

    private static EasyPageHarness<IFeaturePlugIn, FixedItemOptionsPlugIn, FixedItemOptionsConfiguration> CreatePage() =>
        new(_ => new FixedItemOptionsConfiguration
        {
            AreExcellentBitsConverted = true,
            Rules =
            [
                new() { Id = "old", Label = "Old", Enabled = false, ItemGroup = 12, ItemNumber = 499, MapNumber = 999, SourceFilter = "box_event", MinOptionLevel = 7, MinExcellentCount = 2, ForcedExcellentBits = 37 },
                new() { Id = "all", Label = "All", ItemGroup = -1, ItemNumber = -1, PinLuck = true },
            ],
        });

    private static async Task<(BunitContext Context, PlugInConfiguration Row)> CreateAsync(string settings)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var setup = persistence.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();
        var row = setup.CreateNew<PlugInConfiguration>();
        row.TypeId = typeof(FixedItemOptionsPlugIn).GUID;
        row.IsActive = true;
        row.CustomConfiguration = settings;
        game.PlugInConfigurations.Add(row);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, FixedItemOptionsPlugIn>();
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(new PluginWriteOperations(persistence, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
        context.AddAdministratorAuthorization();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return (context, row);
    }
}
