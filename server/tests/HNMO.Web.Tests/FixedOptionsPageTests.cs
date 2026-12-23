// <copyright file="FixedOptionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using Bunit;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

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
            Rules =
            [
                new() { Id = "old", Label = "Old", Enabled = false, ItemGroup = 12, ItemNumber = 499, MapNumber = 999, SourceFilter = "box_event", MinOptionLevel = 7, MinExcellentCount = 2, ForcedExcellentBits = 37 },
                new() { Id = "all", Label = "All", ItemGroup = -1, ItemNumber = -1, PinLuck = true },
            ],
        });
}
