// <copyright file="GiftBoxPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Tests of the <see cref="GiftBoxPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class GiftBoxPreviewTests
{
    /// <summary>The letter has the texts, amounts and items in the player's language.</summary>
    [Test]
    public void ShowsTheLetterInBothLanguages()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateLetter());

        Assert.That(cut.FindAll("#gift-box-preview-hidden"), Is.Empty);
        Assert.That(cut.Find("#gift-box-preview-title").TextContent, Is.EqualTo("Welcome"));
        Assert.That(cut.Find("#gift-box-preview-message").TextContent, Is.EqualTo("Have fun"));
        Assert.That(cut.Find("#gift-box-preview-times").TextContent, Does.Contain("Expires: No expiry"));
        Assert.That(cut.FindAll("#gift-box-preview-rewards li").Select(line => line.TextContent.Trim()), Is.EqualTo(new[] { "Coins: 1,500 GoblinPoints", "Zen: 20,000", "2x Sword (+3 Luck)" }));
        Assert.That(cut.Find("#gift-box-preview-collect").TextContent, Is.EqualTo("Collect Reward"));

        cut.Find("#gift-box-preview-vi").Change(true);
        Assert.That(cut.Find("#gift-box-preview-title").TextContent, Is.EqualTo("Chào mừng"));
        Assert.That(cut.Find("#gift-box-preview-times").TextContent, Does.Contain("Hết hạn: Không giới hạn"));
        Assert.That(cut.FindAll("#gift-box-preview-rewards li").Select(line => line.TextContent.Trim()), Is.EqualTo(new[] { "Xu: 1.500 GoblinPoints", "Zen: 20.000", "2x Kiếm (+3 Luck)" }));
    }

    /// <summary>After the deadline the letter is marked, and nothing can be collected.</summary>
    [Test]
    public void ALetterAfterItsDeadlineCanNotBeCollected()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateLetter() with { ExpiresAtUtc = DateTime.UtcNow.AddHours(-1) });
        Assert.That(cut.Find("#gift-box-preview-hidden").TextContent, Does.Contain("deadline is over"));
        Assert.That(cut.Find("#gift-box-preview-row").TextContent, Does.Contain("Expired"));
        Assert.That(cut.FindAll("#gift-box-preview-collect"), Is.Empty);

        cut = Render(harness, CreateLetter() with { ExpiresAtUtc = DateTime.UtcNow.AddHours(1) });
        Assert.That(cut.FindAll("#gift-box-preview-hidden"), Is.Empty);
        Assert.That(cut.Find("#gift-box-preview-row").TextContent, Does.Contain("Ready to claim"));
    }

    /// <summary>Whatever is missing is said in words.</summary>
    [Test]
    public void SaysWhatIsMissing()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateLetter() with { TitleVi = string.Empty });
        Assert.That(cut.Find("#gift-box-preview-hidden").TextContent, Does.Contain("both languages"));
        Assert.That(cut.FindAll("#gift-box-preview-view"), Has.Count.EqualTo(1));

        cut = Render(harness, CreateLetter() with { Reward = new GiftCodeReward() });
        Assert.That(cut.Find("#gift-box-preview-hidden").TextContent, Does.Contain("no gift in it"));

        cut = Render(harness, new GiftBoxSendDraft(Guid.NewGuid(), GiftBoxAudienceKind.Account, string.Empty, null, string.Empty, string.Empty, string.Empty, string.Empty, new GiftCodeReward(), null));
        Assert.That(cut.Find("#gift-box-preview-hidden").TextContent, Does.Contain("letter is empty"));
        Assert.That(cut.FindAll("#gift-box-preview-view"), Is.Empty);

        cut = Render(harness, null);
        Assert.That(cut.Find("#gift-box-preview-hidden").TextContent, Does.Contain("deadline doesn't exist"));
    }

    /// <summary>In the Arena the mailbox is only on the website.</summary>
    [Test]
    public void TheArenaPointsToTheWebsite()
    {
        using var harness = new PreviewHarness(season: HnmoSeasonInstance.Arena);
        Assert.That(Render(harness, CreateLetter()).Find("#gift-box-preview-note").TextContent, Does.Contain("on the website, not in the game"));
        using var other = new PreviewHarness(season: HnmoSeasonInstance.Classic);
        Assert.That(Render(other, CreateLetter()).Find("#gift-box-preview-note").TextContent, Does.Not.Contain("Arena"));
    }

    /// <summary>The host's texts are only text.</summary>
    [Test]
    public void TextsOfTheHostStayText()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateLetter() with { TitleEn = PreviewHarness.Script, MessageEn = PreviewHarness.Script });
        PreviewHarness.AssertHarmless(cut);
        Assert.That(cut.Find("#gift-box-preview-title").TextContent, Is.EqualTo(PreviewHarness.Script));
        Assert.That(cut.Find("#gift-box-preview-message").TextContent, Is.EqualTo(PreviewHarness.Script));
    }

    private static GiftBoxSendDraft CreateLetter() => new(
        Guid.NewGuid(),
        GiftBoxAudienceKind.Account,
        "ann",
        null,
        "Welcome",
        "Chào mừng",
        "Have fun",
        "Chơi vui",
        new GiftCodeReward { Coins = 1500, CoinType = CashShopCoinType.GoblinPoints, Zen = 20000, Items = [new GiftCodeItem { Group = 0, Number = 1, Level = 3, Luck = true, Count = 2 }] },
        null);

    private static IRenderedComponent<GiftBoxPreview> Render(PreviewHarness harness, GiftBoxSendDraft? letter) =>
        harness.Context.Render<GiftBoxPreview>(p => p
            .Add(c => c.Draft, letter)
            .Add(c => c.Items, new List<ItemDefinition> { new() { Group = 0, Number = 1, Name = "Sword||vi=Kiếm" } }));
}
