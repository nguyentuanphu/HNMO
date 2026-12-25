// <copyright file="TeleportNpcPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.Tests.Pages;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;

/// <summary>
/// Configuration persistence tests for <see cref="TeleportNpc"/> and <see cref="TeleportNpcPlugIn"/>.
/// </summary>
[TestFixture]
public class TeleportNpcPageTests
{
    /// <summary>Verifies TeleportNpc is off by default and round-trips destinations via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadsDefaultOffStateAndPersistsTeleportDestinationsAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(TeleportNpcPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (_, activeBefore, savedBefore) = await PlugInSettings.ReadStoredAsync<TeleportNpcConfiguration>(
            persistence,
            typeof(TeleportNpcPlugIn),
            default).ConfigureAwait(false);
        Assert.That(activeBefore, Is.False);
        Assert.That(savedBefore, Is.Null);

        using (var editCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var stored = (await editCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .First(r => r.TypeId == typeof(TeleportNpcPlugIn).GUID);
            stored.IsActive = true;
            stored.CustomConfiguration = JsonSerializer.Serialize(new TeleportNpcConfiguration
            {
                Enabled = true,
                NpcNumbers = [247],
                CloseAfterWarp = true,
                Destinations =
                [
                    new TeleportDestinationConfig
                    {
                        Id = "atlans",
                        NameEn = "Atlans",
                        NameVi = "Atlans",
                        MapNumber = 7,
                        TargetX = 23,
                        TargetY = 19,
                        MinLevel = 60,
                        ZenCost = 15000,
                    },
                ],
            });
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, activeAfter, savedAfter) = await PlugInSettings.ReadStoredAsync<TeleportNpcConfiguration>(
            persistence,
            typeof(TeleportNpcPlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(activeAfter, Is.True);
        Assert.That(savedAfter, Is.Not.Null);
        Assert.That(savedAfter!.NpcNumbers, Is.EqualTo(new short[] { 247 }));
        Assert.That(savedAfter.Destinations[0].ZenCost, Is.EqualTo(15000));
        Assert.That(savedAfter.Destinations[0].MapNumber, Is.EqualTo(7));
    }

    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<TeleportNpc>(".tp-place");
        cut.Find("#tp-0-zen").Change("4321");
        page.SaveAndCompare(cut, "#tp-save", c => c.Destinations[0].ZenCost = 4321);
    }

    /// <summary>A place and an NPC are chosen by name.</summary>
    [Test]
    public void APlaceIsChosenByName()
    {
        using var page = CreatePage();
        var cut = page.Render<TeleportNpc>(".tp-place");
        page.Choose(cut, "tp-npcs-add", "Lugard");
        page.Choose(cut, "tp-add", "Noria");
        page.ChoosePlace(cut, "tp-1-place", 174, 111);
        Assert.That(cut.FindAll(".tp-place")[1].TextContent, Does.Contain("Noria (174, 111)"));

        page.Save(cut, "#tp-save");
        Assert.That(page.Saved.NpcNumbers, Is.EqualTo(new short[] { 9999, 540 }));
        Assert.That((page.Saved.Destinations[1].MapNumber, page.Saved.Destinations[1].TargetX, page.Saved.Destinations[1].TargetY), Is.EqualTo(((short)3, (byte)174, (byte)111)));
    }

    /// <summary>A stored place on a map this season doesn't have is shown with a warning and stays; a new one changes only the two numbers.</summary>
    [Test]
    public void APlaceOnAnUnknownMapStaysUntilItIsChanged()
    {
        using var page = CreatePage();
        var cut = page.Render<TeleportNpc>(".tp-place");
        Assert.That(cut.Find("#tp-0-place .map-place__name").TextContent, Does.Contain("7 / 8"));
        Assert.That(cut.Find("#tp-0-place .map-place__warning").TextContent, Does.Contain("doesn't have this map").And.Contain("stays"));
        page.SaveAndCompare(cut, "#tp-save", _ => { });

        page.ChoosePlace(cut, "tp-0-place", 20, 21);
        page.SaveAndCompare(cut, "#tp-save", c => (c.Destinations[0].TargetX, c.Destinations[0].TargetY) = (20, 21));
    }

    private static EasyPageHarness<IPlayerTalkToNpcPlugIn, TeleportNpcPlugIn, TeleportNpcConfiguration> CreatePage()
    {
        var page = new EasyPageHarness<IPlayerTalkToNpcPlugIn, TeleportNpcPlugIn, TeleportNpcConfiguration>(_ => new TeleportNpcConfiguration
        {
            NpcNumbers = [9999],
            CloseAfterWarp = false,
            Destinations = [new() { Id = "gone", NameEn = "Gone", NameVi = "Mất", MapNumber = 999, TargetX = 7, TargetY = 8, MinLevel = 3, MaxLevel = 9, MinResets = 2, ZenCost = 5 }],
        });
        page.AddNpc(540, "Lugard");
        page.AddMap(3, "Noria");
        return page;
    }
}
