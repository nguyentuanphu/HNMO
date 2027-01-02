// <copyright file="NewcomerPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>Tests of the <see cref="NewcomerPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class NewcomerPreviewTests
{
    /// <summary>The chat line, the guide window and the website show the settings in the player's language.</summary>
    [Test]
    public void ShowsTheKitAndTheGuideInBothLanguages()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateConfiguration());

        Assert.That(cut.FindAll("#newcomer-preview-hidden"), Is.Empty);
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Is.EqualTo("Welcome! Your starter kit: Apple x9 · 50,000 zen · 20 Goblin Points · an EXP buff for 60 minutes."));
        Assert.That(cut.Find("#newcomer-preview-guide").TextContent, Does.Contain("Step 1 of 2").And.Contain("Hunt").And.Contain("0 / 10").And.Contain("Reward: 1,000 zen").And.Contain("Skip step"));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent, Does.Contain("Every class: Apple x3 (stacks of 3)").And.Contain("1. Hunt (optional)").And.Contain("Characters up to level 10"));

        cut.Find("#newcomer-preview-vi").Change(true);
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Is.EqualTo("Chào mừng! Quà tân thủ của bạn: Táo x9 · 50.000 Zen · 20 Goblin Points · bùa tăng kinh nghiệm trong 60 phút."));
        Assert.That(cut.Find("#newcomer-preview-guide").TextContent, Does.Contain("Bước 1 / 2").And.Contain("Đi săn").And.Contain("1.000 Zen"));
        Assert.That(cut.Find("#newcomer-preview-guide").TextContent, Does.Contain("Second"), "English fills an empty Vietnamese title.");
        Assert.That(cut.Find("#newcomer-preview-website").TextContent, Does.Contain("Mọi lớp: Táo x3 (chồng 3)"));
    }

    /// <summary>The preview tells of no buff when its item is switched off, because then players don't get one.</summary>
    [Test]
    public void SaysNothingOfABuffWhichIsNotGiven()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreateConfiguration(), isBuffItemActive: false);
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Is.EqualTo("Welcome! Your starter kit: Apple x9 · 50,000 zen · 20 Goblin Points."));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent, Does.Not.Contain("60 minutes"));
    }

    /// <summary>Items of another class aren't in the chat line of the chosen class, but on the website.</summary>
    [Test]
    public void TheChatLineIsForTheChosenClass()
    {
        using var harness = new PreviewHarness();
        var configuration = CreateConfiguration();
        configuration.StarterKit.Items.Add(new StarterKitItem { Group = 0, Number = 1, Level = 3, Luck = true, ClassNumber = 4 });

        var cut = Render(harness, configuration);
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Does.Not.Contain("Sword"));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent, Does.Contain("Dark Knight: Sword +3 (luck)"));

        cut = Render(harness, configuration, 4);
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Does.Contain("Apple x9, Sword +3"));
    }

    /// <summary>Everything which is off or empty is said in words.</summary>
    [Test]
    public void SaysWhatPlayersDoNotSee()
    {
        using var harness = new PreviewHarness();
        var configuration = CreateConfiguration();
        configuration.StarterKit.Enabled = false;
        var cut = Render(harness, configuration);
        Assert.That(cut.FindAll("#newcomer-preview-hidden"), Is.Empty);
        Assert.That(cut.FindAll("#newcomer-preview-kit-off"), Has.Count.EqualTo(1));

        configuration.GuideEnabled = false;
        cut = Render(harness, configuration);
        Assert.That(cut.Find("#newcomer-preview-hidden").TextContent, Does.Contain("both are off"));
        Assert.That(cut.FindAll("#newcomer-preview-guide-off"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent, Does.Contain("switched off on this server"));

        configuration = new OnboardingConfiguration
        {
            Steps = [new OnboardingStep { Id = "a", Enabled = false, TitleEn = "Hidden step" }],
            StarterKit = new StarterKitConfiguration { ItemsEnabled = false, ZenEnabled = false, CoinsEnabled = false, ExperienceBuff = new StarterKitBuffConfiguration { Enabled = false } },
        };
        cut = Render(harness, configuration);
        Assert.That(cut.FindAll("#newcomer-preview-kit-empty, #newcomer-preview-guide-empty"), Has.Count.EqualTo(2));
        Assert.That(cut.Markup, Does.Not.Contain("Hidden step"));
    }

    /// <summary>The Arena has no guide window in the game; the other seasons have one.</summary>
    /// <param name="season">The season.</param>
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public void TheGuideWindowDependsOnTheSeason(string season)
    {
        using var harness = new PreviewHarness(season: season);
        var cut = Render(harness, CreateConfiguration());
        var isArena = season == HnmoSeasonInstance.Arena;
        Assert.That(cut.FindAll("#newcomer-preview-guide"), Has.Count.EqualTo(isArena ? 0 : 1));
        Assert.That(cut.FindAll("#newcomer-preview-guide-arena"), Has.Count.EqualTo(isArena ? 1 : 0));
    }

    /// <summary>The host's texts are only text.</summary>
    [Test]
    public void TextsOfTheHostStayText()
    {
        using var harness = new PreviewHarness();
        var configuration = CreateConfiguration();
        (configuration.Steps.First().TitleEn, configuration.Steps.First().HintEn) = (PreviewHarness.Script, PreviewHarness.Script);
        var cut = Render(harness, configuration);
        PreviewHarness.AssertHarmless(cut);
        Assert.That(cut.Find("#newcomer-preview-guide").TextContent, Does.Contain(PreviewHarness.Script));
    }

    private static OnboardingConfiguration CreateConfiguration() => new()
    {
        Steps =
        [
            new OnboardingStep { Id = "hunt", Kind = OnboardingStepKind.KillMonsters, Target = 10, Optional = true, TitleEn = "Hunt", TitleVi = "Đi săn", HintEn = "Go out", HintVi = "Ra ngoài", Reward = new MissionReward { Zen = 1000 } },
            new OnboardingStep { Id = "second", Kind = OnboardingStepKind.JoinParty, TitleEn = "Second" },
        ],
        StarterKit = new StarterKitConfiguration { Items = [new StarterKitItem { Group = 14, Number = 0, Count = 3, Durability = 3 }] },
    };

    private static IRenderedComponent<NewcomerPreview> Render(PreviewHarness harness, OnboardingConfiguration configuration, int classNumber = 0, bool isBuffItemActive = true)
    {
        var game = new BasicModel.GameConfiguration();
        game.Items.Add(new BasicModel.ItemDefinition { Group = 14, Number = 0, Name = "Apple||vi=Táo" });
        game.Items.Add(new BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Sword||vi=Kiếm" });
        var effect = new BasicModel.MagicEffectDefinition();
        effect.PowerUpDefinitions.Add(new BasicModel.PowerUpDefinition { TargetAttribute = HNMO.GameLogic.Attributes.Stats.ExperienceRate, Boost = new BasicModel.PowerUpDefinitionValue() });
        game.Items.Add(new BasicModel.ItemDefinition { Group = 13, Number = 43, Name = "Seal", IsActive = isBuffItemActive, ConsumeEffect = effect });
        game.CharacterClasses.Add(new BasicModel.CharacterClass { Number = 4, Name = "Dark Knight" });
        return harness.Context.Render<NewcomerPreview>(p => p
            .Add(c => c.Configuration, configuration)
            .Add(c => c.GameConfiguration, game)
            .Add(c => c.ClassNumber, classNumber));
    }
}
