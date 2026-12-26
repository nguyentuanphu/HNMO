// <copyright file="LeftoversPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Tests of the <see cref="Leftovers"/> page.
/// </summary>
[TestFixture]
public class LeftoversPageTests
{
    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<Leftovers>(".lo-recipe");
        cut.Find("#lo-0-rate").Change("66");
        page.SaveAndCompare(cut, "#lo-save", c => c.Recipes[0].SuccessRatePercent = 66);
    }

    /// <summary>A new exchange is built only from names, and its sentence tells what happens.</summary>
    /// <param name="language">The language.</param>
    /// <param name="sentence">The sentence.</param>
    [TestCase("en", "3 × Jewel of Bless and 5,000 Zen become Jewel of Soul")]
    [TestCase("vi", "3 × Jewel of Bless và 5")]
    public void ANewRecipeIsChosenByName(string language, string sentence)
    {
        using var page = CreatePage(language);
        var cut = page.Render<Leftovers>(".lo-recipe");
        page.Choose(cut, "lo-add", "Jewel of Soul");
        page.Choose(cut, "lo-1-in-add", "Jewel of Bless");
        cut.Find("#lo-1-in-0-count").Change("3");
        cut.Find("#lo-1-zen").Change("5000");
        Assert.That(cut.FindAll(".lo-recipe")[1].TextContent, Does.Contain(sentence));

        page.Save(cut, "#lo-save");
        var added = page.Saved.Recipes[1];
        Assert.That((added.OutputGroup, added.OutputNumber, added.ZenCost, added.Enabled), Is.EqualTo(((byte)14, (short)14, 5000, true)));
        Assert.That(added.Inputs.Select(i => (i.Group, i.Number, i.Count, i.ExactLevel, i.NameEn)), Is.EqualTo(new[] { ((byte)14, (short)13, 3, -1, "Jewel of Bless") }));
        Assert.That(added.Id, Is.Not.EqualTo(page.Saved.Recipes[0].Id));
    }

    /// <summary>An offer keeps the amounts which were typed; it isn't cut to a smaller one without a word.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnOfferKeepsLargeAmountsAsync()
    {
        using var page = CreatePage();
        var cut = page.Render<Leftovers>(".lo-recipe");
        var reward = cut.FindComponents<RewardFields>().Single().Instance;
        await cut.InvokeAsync(() => reward.CoinsChanged.InvokeAsync(2_500_000)).ConfigureAwait(false);
        await cut.InvokeAsync(() => reward.ZenChanged.InvokeAsync(1_900_000_000)).ConfigureAwait(false);
        page.SaveAndCompare(cut, "#lo-save", c => (c.ExchangeOffers[0].RewardCoins, c.ExchangeOffers[0].RewardZen) = (2_500_000, 1_900_000_000));
    }

    /// <summary>A box of a certain level has the name which players know, also in what is saved.</summary>
    [Test]
    public void ABoxGetsTheNameOfItsLevel()
    {
        using var page = CreatePage();
        var cut = page.Render<Leftovers>(".lo-recipe");
        cut.Find("#lo-0-in-1-level").Change("9");
        Assert.That(cut.Find(".lo-recipe").TextContent, Does.Contain("Box of Kundun +2"));
        page.SaveAndCompare(cut, "#lo-save", c =>
        {
            var box = c.Recipes[0].Inputs[1];
            (box.ExactLevel, box.NameEn, box.NameVi) = (9, "Box of Kundun +2", "Hộp Kundun +2");
        });
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, CombiningLeftoversPlugIn, CombiningLeftoversConfiguration> CreatePage(string language = "en") => new(
        file => new CombiningLeftoversConfiguration
        {
            FileName = file,
            ExchangeNpcNumber = 9999,
            Recipes =
            [
                new()
                {
                    Id = "recipe-2", NameEn = "Old", NameVi = "Cũ", Enabled = false, SuccessRatePercent = 55, ZenCost = 12, OutputGroup = 15, OutputNumber = 499, OutputLevel = 3, RequiredStageBoxLevel = 4,
                    Inputs = [new() { Group = 13, Number = 498, ExactLevel = 2, Count = 4, NameEn = "Thing", NameVi = "Món" }, new() { Group = 14, Number = 11, ExactLevel = -1, Count = 2 }],
                },
            ],
            ExchangeOffers = [new() { Id = "x", InputGroup = 15, InputNumber = 497, InputLevel = 6, InputCount = 9, RewardCoins = 3, RewardZen = 77, RewardItemCount = 2, RewardGroup = 12, RewardNumber = 496, RewardLevel = 7 }],
        },
        language);
}
