// <copyright file="TalismansPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Configuration persistence tests for <see cref="Talismans"/> and <see cref="TalismanPlugIn"/>.
/// </summary>
[TestFixture]
public class TalismansPageTests
{
    /// <summary>Verifies Talismans is off by default and round-trips rules via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadsDefaultOffStateAndPersistsTalismanRulesAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(TalismanPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (_, activeBefore, savedBefore) = await PlugInSettings.ReadStoredAsync<TalismanConfiguration>(
            persistence,
            typeof(TalismanPlugIn),
            default).ConfigureAwait(false);
        Assert.That(activeBefore, Is.False);
        Assert.That(savedBefore, Is.Null);

        using (var editCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var stored = (await editCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .First(r => r.TypeId == typeof(TalismanPlugIn).GUID);
            stored.IsActive = true;
            stored.CustomConfiguration = JsonSerializer.Serialize(new TalismanConfiguration
            {
                GlobalStatPointsCap = 8000,
                Talismans =
                [
                    new TalismanDefinitionConfig
                    {
                        ItemGroup = 13,
                        ItemNumber = 81,
                        NameEn = "Custom Figurine",
                        NameVi = "Tượng Thử Nghiệm",
                        BonusDefense = 120,
                    },
                ],
                StatConsumables =
                [
                    new StatConsumableDefinitionConfig
                    {
                        ItemGroup = 14,
                        ItemNumber = 95,
                        NameEn = "Hero Tome",
                        NameVi = "Bí Kíp Anh Hùng",
                        PointsPerUse = 25,
                        TargetBucket = "str",
                    },
                ],
            });
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, activeAfter, savedAfter) = await PlugInSettings.ReadStoredAsync<TalismanConfiguration>(
            persistence,
            typeof(TalismanPlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(activeAfter, Is.True);
        Assert.That(savedAfter, Is.Not.Null);
        Assert.That(savedAfter!.GlobalStatPointsCap, Is.EqualTo(8000));
        Assert.That(savedAfter.Talismans[0].BonusDefense, Is.EqualTo(120));
        Assert.That(savedAfter.StatConsumables[0].TargetBucket, Is.EqualTo("str"));
        Assert.That(savedAfter.StatConsumables[0].PointsPerUse, Is.EqualTo(25));
    }

    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<Talismans>(".talisman");
        cut.Find("#tal-cap").Change("4321");
        page.SaveAndCompare(cut, "#tal-save", c => c.GlobalStatPointsCap = 4321);
    }

    /// <summary>An item and a buff are chosen by name; the sentence says what the item gives.</summary>
    /// <param name="language">The language.</param>
    /// <param name="sentence">The sentence.</param>
    [TestCase("en", "Kris gives 15 damage, 15 defense, 7 attack speed and the buff Greater Defense")]
    [TestCase("vi", "Kris cho 15 sát thương, 15 phòng thủ, 7 tốc độ đánh và hiệu ứng Greater Defense")]
    public void ANewTalismanIsChosenByName(string language, string sentence)
    {
        using var page = CreatePage(language);
        var cut = page.Render<Talismans>(".talisman");
        page.Choose(cut, "tal-add", "Kris");
        cut.Find("#tal-1-speed").Change("7");
        cut.Find("#tal-1-buff").Change("1");
        Assert.That(cut.FindAll(".talisman")[1].TextContent, Does.Contain(sentence));

        page.Save(cut, "#tal-save");
        var added = page.Saved.Talismans[1];
        Assert.That((added.ItemGroup, added.ItemNumber, added.NameEn, added.BonusAttackSpeed, added.GrantedMagicEffectNumber), Is.EqualTo(((byte)0, (short)0, "Kris", 7, (short?)1)));
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, TalismanPlugIn, TalismanConfiguration> CreatePage(string language = "en")
    {
        var page = new EasyPageHarness<IPlayerStateChangedPlugIn, TalismanPlugIn, TalismanConfiguration>(
            file => new TalismanConfiguration
            {
                FileName = file,
                Talismans = [new() { ItemGroup = 15, ItemNumber = 499, MinItemLevel = 0, NameEn = "Old", NameVi = "Cũ", StackCopies = true, MaxStacks = 64, BonusExpPercent = 2.25f, CriticalChancePercent = 3.5f, GrantedMagicEffectNumber = 999 }],
                StatConsumables = [new() { ItemGroup = 14, ItemNumber = 498, PointsPerUse = 25, MaxCapOverride = 0, TargetBucket = "cmd" }],
            },
            language);
        using var context = page.Persistence.CreateNewContext(page.Game);
        var effect = context.CreateNew<MagicEffectDefinition>();
        (effect.Number, effect.Name) = (1, "Greater Defense");
        page.Game.MagicEffects.Add(effect);
        return page;
    }
}
