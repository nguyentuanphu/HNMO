// <copyright file="DifficultyPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Text.Json.Nodes;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests the page which sets the server to easy, medium or hard: shows first what changes, writes it, and goes back.</summary>
[TestFixture]
[NonParallelizable]
public class DifficultyPageTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The preview writes nothing; "no" closes it.</summary>
    /// <param name="language">The language.</param>
    /// <param name="text">A text of the preview.</param>
    [TestCase("en", "Chaos Machine +15")]
    [TestCase("vi", "Máy Chaos +15")]
    public void ThePreviewWritesNothing(string language, string text)
    {
        using var page = new World(language: language);
        var before = page.State;
        var cut = page.Render();

        cut.Find("#difficulty-choose-easy").Click();
        var preview = cut.WaitForElement("#difficulty-preview", Timeout);
        Assert.That(preview.TextContent, Does.Contain(text).And.Contain("150").And.Contain("280"));
        cut.Find("#difficulty-no").Click();

        Assert.That(cut.FindAll("#difficulty-preview, #difficulty-back"), Is.Empty);
        Assert.That(page.State, Is.EqualTo(before));
    }

    /// <summary>A preset is written, everything else in the reset options stays, and going back brings back exactly what was there.</summary>
    [Test]
    public void AppliesAndGoesBack()
    {
        using var page = new World(options =>
        {
            options.MaximumResets = 77;
            options.Tiers[0].Points = 123;
            options.Tiers[0].Zen = 42;
            options.Tiers[2].Coins = 9;
        });
        page.Resets.CustomConfiguration = "{ \"FromALaterVersion\": 5," + page.Resets.CustomConfiguration![1..];
        var before = page.State;
        var cut = page.Render();

        Choose(cut, "#difficulty-choose-hard");
        Assert.That(page.Harness.Saved.Preset, Is.EqualTo("hard"));
        Assert.That(page.Harness.Saved.UpgradePercents, Is.EqualTo(DifficultyPreset.Hard.Upgrades));
        var options = page.ResetOptions;
        Assert.That(options.Tiers.Select(tier => (tier.RequiredLevel, tier.Zen)), Is.EqualTo(new[] { (400, 10_000_000), (400, 20_000_000), (400, 40_000_000) }));
        Assert.That((options.MaximumResets, options.Tiers[0].Points, options.Tiers[2].Coins), Is.EqualTo((77, 123, 9)));
        Assert.That(page.Resets.CustomConfiguration, Does.Contain("FromALaterVersion"));

        Choose(cut, "#difficulty-back");
        Assert.That(cut.FindAll("#difficulty-back"), Is.Empty, "only once");
        Assert.That(page.Harness.Saved.Previous, Is.Null);
        Assert.That(JsonNode.DeepEquals(JsonNode.Parse(page.Resets.CustomConfiguration!), JsonNode.Parse(before.Resets!)), Is.True);
        Assert.That(page.Harness.Saved.ExperiencePercent, Is.EqualTo(100));
    }

    /// <summary>What goes back is stored: a page which is opened later, like after a restart, offers it too, and a switched off difficulty is off again.</summary>
    [Test]
    public void GoesBackAfterARestart()
    {
        using var page = new World();
        page.Harness.PlugIn.IsActive = false;
        Choose(page.Render(), "#difficulty-choose-easy");
        Assert.That(page.Harness.PlugIn.IsActive, Is.True);

        Choose(page.Render(), "#difficulty-back");
        Assert.That(page.Harness.PlugIn.IsActive, Is.False);
    }

    /// <summary>From one preset to the next one and back is the preset before.</summary>
    [Test]
    public void GoesBackToThePresetBefore()
    {
        using var page = new World();
        var cut = page.Render();
        Choose(cut, "#difficulty-choose-easy");
        Choose(cut, "#difficulty-choose-hard");
        Choose(cut, "#difficulty-back");
        Assert.That(page.Harness.Saved.Preset, Is.EqualTo("easy"));
        Assert.That(page.ResetOptions.Tiers.Select(tier => tier.RequiredLevel), Is.EqualTo(new[] { 280, 320, 350 }));
    }

    /// <summary>A tier which was edited after the preset stays when it goes back, and the page says so.</summary>
    [Test]
    public void KeepsATierWhichWasEditedSince()
    {
        using var page = new World();
        var cut = page.Render();
        Choose(cut, "#difficulty-choose-hard");
        var options = page.ResetOptions;
        options.Tiers[1].Zen = 5;
        page.Resets.SetConfiguration(options, null);

        cut.Find("#difficulty-back").Click();
        Assert.That(cut.WaitForElement("#difficulty-kept", Timeout).TextContent, Does.StartWith("1 "));
        Yes(cut);
        Assert.That(page.ResetOptions.Tiers.Select(tier => (tier.RequiredLevel, tier.Zen)), Is.EqualTo(new[] { (350, 5_000_000), (400, 5), (400, 20_000_000) }));
    }

    /// <summary>Settings which were changed after the preview aren't overwritten, and nothing at all is written.</summary>
    [Test]
    public void AChangeInTheMeantimeIsNotOverwritten()
    {
        using var page = new World();
        var cut = page.Render();
        cut.Find("#difficulty-choose-easy").Click();
        cut.WaitForElement("#difficulty-preview", Timeout);
        var options = page.ResetOptions;
        options.Tiers[0].Zen = 5;
        page.Resets.SetConfiguration(options, null);
        var before = page.State;

        cut.Find("#difficulty-yes").Click();
        cut.WaitForState(() => cut.FindAll("#difficulty-message").Count > 0, Timeout);
        Assert.That(cut.Find("#difficulty-message").ClassName, Does.Contain("alert-danger"));
        Assert.That(page.State, Is.EqualTo(before));
    }

    /// <summary>The same preset again changes nothing, so what goes back stays what it was.</summary>
    [Test]
    public void TheSamePresetTwice()
    {
        using var page = new World();
        var cut = page.Render();
        Choose(cut, "#difficulty-choose-easy");
        var before = page.State;
        cut.Find("#difficulty-choose-easy").Click();
        cut.WaitForState(() => cut.FindAll("#difficulty-message").Count > 0 && cut.Find("#difficulty-message").TextContent.Contains("already", StringComparison.Ordinal), Timeout);
        Assert.That(cut.FindAll("#difficulty-preview"), Is.Empty);
        Assert.That(page.State, Is.EqualTo(before));
    }

    /// <summary>A level which the game doesn't have is never needed; a price which grows with each reset stays.</summary>
    [Test]
    public void RespectsTheGameAndTheHost()
    {
        using var page = new World(options => options.Tiers[2].ZenTimesResetNumber = true);
        page.Harness.Game.MaximumLevel = 350;
        Choose(page.Render(), "#difficulty-choose-hard");
        Assert.That(page.ResetOptions.Tiers.Select(tier => (tier.RequiredLevel, tier.Zen)), Is.EqualTo(new[] { (350, 10_000_000), (350, 20_000_000), (350, 20_000_000) }));
    }

    /// <summary>Reset options which were never stored get the tiers of the program first; switched off ones stay off, and the page says so.</summary>
    [Test]
    public void ResetOptionsWhichAreOffOrEmpty()
    {
        using var page = new World();
        page.Resets.IsActive = false;
        page.Resets.CustomConfiguration = null;
        var cut = page.Render();
        cut.Find("#difficulty-choose-easy").Click();
        cut.WaitForElement("#difficulty-resets-off", Timeout);
        Yes(cut);
        Assert.That(page.Resets.IsActive, Is.False);
        Assert.That(page.ResetOptions.Tiers.Select(tier => tier.RequiredLevel), Is.EqualTo(new[] { 280, 320, 350 }));
    }

    /// <summary>Preview shows final EXP rate (base × server × difficulty) before/after and warns when highest exceeds 5,000x.</summary>
    [Test]
    public void PreviewShowsFinalExpRateAndWarnsAboveFiveThousand()
    {
        using var page = new World();
        page.Harness.Game.ExperienceRate = 1;
        using (var serverContext = page.Harness.Persistence.CreateNewContext(page.Harness.Game))
        {
            var server1 = serverContext.CreateNew<HNMO.DataModel.Configuration.GameServerDefinition>();
            server1.ServerID = 0;
            server1.ExperienceRate = 100;
            var server2 = serverContext.CreateNew<HNMO.DataModel.Configuration.GameServerDefinition>();
            server2.ServerID = 1;
            server2.ExperienceRate = 900;
            serverContext.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var cut = page.Render();
        cut.Find("#difficulty-choose-easy").Click();
        cut.WaitForElement("#difficulty-preview", Timeout);

        var previewText = cut.Find("#difficulty-preview").TextContent;
        Assert.That(previewText, Does.Contain("100"));
        Assert.That(previewText, Does.Contain("900"));
        Assert.That(previewText, Does.Contain("2,000"));
        Assert.That(previewText, Does.Contain("18,000"));
        Assert.That(cut.Find("#difficulty-high-exp-warning").TextContent, Does.Contain("18,000"));
    }

    /// <summary>When the second plug-in (ResetOptions) changes in between, the first plug-in (Difficulty) is rolled back too.</summary>
    [Test]
    public void ChangeToSecondSettingInBetween_RollsBackFirstSetting()
    {
        using var page = new World();
        var cut = page.Render();
        cut.Find("#difficulty-choose-easy").Click();
        cut.WaitForElement("#difficulty-preview", Timeout);

        var updatedResets = new ResetOptionsConfiguration();
        updatedResets.Tiers[0].RequiredLevel = 399;
        page.Resets.SetConfiguration(updatedResets, null);
        var beforeDifficulty = (page.Harness.PlugIn.IsActive, page.Harness.PlugIn.CustomConfiguration);
        var beforeResets = (page.Resets.IsActive, page.Resets.CustomConfiguration);

        cut.Find("#difficulty-yes").Click();
        cut.WaitForState(() => cut.FindAll("#difficulty-message").Count > 0, Timeout);
        Assert.That(cut.Find("#difficulty-message").ClassName, Does.Contain("alert-danger"));
        Assert.That((page.Harness.PlugIn.IsActive, page.Harness.PlugIn.CustomConfiguration), Is.EqualTo(beforeDifficulty));
        Assert.That((page.Resets.IsActive, page.Resets.CustomConfiguration), Is.EqualTo(beforeResets));
    }

    /// <summary>Arena shows a notice and does not offer or apply difficulty presets.</summary>
    [Test]
    public void ArenaSeason_ShowsNoticeAndAppliesNothing()
    {
        var previous = HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value;
        HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = true;
        try
        {
            using var page = new World();
            var cut = page.Harness.Render<Difficulty>("#difficulty-arena-notice");
            Assert.That(cut.Find("#difficulty-arena-notice"), Is.Not.Null);
            Assert.That(cut.FindAll("#difficulty-choose-easy"), Is.Empty);
        }
        finally
        {
            HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = previous;
        }
    }

    /// <summary>Go back keeps rates that were manually edited after choosing a preset and says which ones were kept.</summary>
    [Test]
    public void GoBack_KeepsManuallyEditedRatesAndSaysSo()
    {
        using var page = new World();
        var cut = page.Render();
        Choose(cut, "#difficulty-choose-easy");

        var edited = page.Harness.PlugIn.GetConfiguration<DifficultyConfiguration>(null)!;
        edited.ExperiencePercent = 777;
        page.Harness.PlugIn.SetConfiguration(edited, null);

        cut.Find("#difficulty-back").Click();
        cut.WaitForElement("#difficulty-kept-rates", Timeout);
        Assert.That(cut.Find("#difficulty-kept-rates").TextContent, Does.Contain("Experience"));

        Yes(cut);
        var after = page.Harness.PlugIn.GetConfiguration<DifficultyConfiguration>(null)!;
        Assert.That(after.ExperiencePercent, Is.EqualTo(777));
        Assert.That(after.ItemDropPercent, Is.EqualTo(100));
    }

    private static void Choose(IRenderedComponent<Difficulty> cut, string button)
    {
        cut.Find(button).Click();
        cut.WaitForElement("#difficulty-preview", Timeout);
        Yes(cut);
    }

    private static void Yes(IRenderedComponent<Difficulty> cut)
    {
        cut.Find("#difficulty-yes").Click();
        cut.WaitForState(() => cut.FindAll("#difficulty-message").Count > 0, Timeout);
        Assert.That(cut.Find("#difficulty-message").ClassName, Does.Contain("alert-success"), cut.Find("#difficulty-message").TextContent);
    }

    private sealed class World : IDisposable
    {
        public World(Action<ResetOptionsConfiguration>? change = null, string language = "en")
        {
            this.Harness = new(_ => new(), language);
            this.Harness.Game.MaximumLevel = 400;
            this.Harness.Context.Services.GetRequiredService<PlugInManager>().RegisterPlugIn<IPeriodicTaskPlugIn, ResetOptionsPlugIn>();
            using var context = this.Harness.Persistence.CreateNewContext(this.Harness.Game);
            this.Resets = context.CreateNew<PlugInConfiguration>();
            var options = new ResetOptionsConfiguration();
            change?.Invoke(options);
            (this.Resets.TypeId, this.Resets.IsActive) = (typeof(ResetOptionsPlugIn).GUID, true);
            this.Resets.SetConfiguration(options, null);
            this.Harness.Game.PlugInConfigurations.Add(this.Resets);
        }

        public EasyPageHarness<IFeaturePlugIn, DifficultyPlugIn, DifficultyConfiguration> Harness { get; }

        public PlugInConfiguration Resets { get; }

        public ResetOptionsConfiguration ResetOptions => this.Resets.GetConfiguration<ResetOptionsConfiguration>(null)!;

        public (bool, string?, bool, string? Resets) State => (this.Harness.PlugIn.IsActive, this.Harness.PlugIn.CustomConfiguration, this.Resets.IsActive, this.Resets.CustomConfiguration);

        public IRenderedComponent<Difficulty> Render() => this.Harness.Render<Difficulty>("#difficulty-choose-easy");

        public void Dispose() => this.Harness.Dispose();
    }
}
