// <copyright file="BufferNpcPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Configuration persistence tests for <see cref="BufferNpc"/> and <see cref="BufferNpcPlugIn"/>.
/// </summary>
[TestFixture]
public class BufferNpcPageTests
{
    /// <summary>Verifies Buffer NPC is off by default and round-trips configuration via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadsDefaultOffStateAndPersistsUpdatedSettings()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(BufferNpcPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (_, activeBefore, savedBefore) = await PlugInSettings.ReadStoredAsync<BufferNpcConfiguration>(
            persistence,
            typeof(BufferNpcPlugIn),
            default).ConfigureAwait(false);
        Assert.That(activeBefore, Is.False);
        Assert.That(savedBefore, Is.Null);

        using (var editCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var stored = (await editCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .First(r => r.TypeId == typeof(BufferNpcPlugIn).GUID);
            stored.IsActive = true;
            stored.CustomConfiguration = JsonSerializer.Serialize(new BufferNpcConfiguration
            {
                MaxLevel = 300,
                MaxResets = 5,
                DurationSeconds = 2400,
                ZenCost = 2000,
                NpcNumbers = [257, 240],
                BuffEffectNumbers = [3, 1, 2, 4],
            });
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, activeAfter, savedAfter) = await PlugInSettings.ReadStoredAsync<BufferNpcConfiguration>(
            persistence,
            typeof(BufferNpcPlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(activeAfter, Is.True);
        Assert.That(savedAfter, Is.Not.Null);
        Assert.That(savedAfter!.MaxLevel, Is.EqualTo(300));
        Assert.That(savedAfter.MaxResets, Is.EqualTo(5));
        Assert.That(savedAfter.DurationSeconds, Is.EqualTo(2400));
        Assert.That(savedAfter.ZenCost, Is.EqualTo(2000));
        Assert.That(savedAfter.NpcNumbers, Is.EqualTo(new short[] { 257, 240 }));
        Assert.That(savedAfter.BuffEffectNumbers, Is.EqualTo(new short[] { 3, 1, 2, 4 }));
    }

    /// <summary>What this season doesn't have, and the order of the blessings, stay when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<BufferNpc>("#buf-zen");
        cut.Find("#buf-zen").Change("4321");
        page.SaveAndCompare(cut, "#buf-save", c => c.ZenCost = 4321);
    }

    /// <summary>NPCs are chosen by name, blessings with switches, and the sentence follows.</summary>
    [Test]
    public void ChoosesNpcsAndBlessings()
    {
        using var page = CreatePage();
        page.AddNpc(257, "Elf Soldier");
        var cut = page.Render<BufferNpc>("#buf-zen");
        page.Choose(cut, "buf-npcs-add", "Elf Soldier");
        cut.Find("#buf-eff-777").Change(false);
        cut.Find("#buf-eff-5").Change(true);
        cut.Find("#buf-limitresets").Change(false);
        cut.Find("#buf-duration").Change("1800");
        Assert.That(cut.Find(".event-card__summary").TextContent, Does.Contain("up to level 90").And.Contain("Elf Soldier").And.Contain("3 blessing(s) for 30 minute(s)"));

        page.Save(cut, "#buf-save");
        Assert.That(page.Saved.NpcNumbers, Is.EqualTo(new short[] { 9999, 257 }));
        Assert.That(page.Saved.BuffEffectNumbers, Is.EqualTo(new short[] { 2, 1, 5 }));
        Assert.That(page.Saved.MaxResets, Is.EqualTo(-1));
    }

    /// <summary>A season whose characters get further than level 1,000 can use such a level; it isn't cut without a word.</summary>
    [Test]
    public void AHighLevelIsSavedAsTyped()
    {
        using var page = CreatePage();
        page.Game.MaximumLevel = 1500;
        var cut = page.Render<BufferNpc>("#buf-save");
        cut.Find("#buf-maxlevel").Change("1200");
        page.Save(cut, "#buf-save");
        Assert.That(page.Saved.MaxLevel, Is.EqualTo(1200));
    }

    private static EasyPageHarness<IPlayerTalkToNpcPlugIn, BufferNpcPlugIn, BufferNpcConfiguration> CreatePage() =>
        new(_ => new BufferNpcConfiguration { MaxLevel = 90, MaxResets = 3, DurationSeconds = 77, ZenCost = 5, NpcNumbers = [9999], BuffEffectNumbers = [777, 2, 1] });
}
