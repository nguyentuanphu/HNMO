// <copyright file="OnboardingStarterKitPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the admin panel's "Onboarding and starter kit" page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class OnboardingStarterKitPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugin = null!;
    private Mock<IToastService> _toast = null!;
    private Mock<IDataSource<GameConfiguration>> _source = null!;
    private GameConfiguration _config = null!;

    /// <summary>
    /// Sets up the page with the default onboarding configuration.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        this._config = setup.CreateNew<GameConfiguration>();
        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = typeof(OnboardingPlugIn).GUID;
        this._plugin.IsActive = true;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new OnboardingConfiguration());
        this._config.PlugInConfigurations.Add(this._plugin);
        var knight = setup.CreateNew<CharacterClass>();
        knight.Number = 4;
        knight.Name = "Dark Knight";
        knight.CanGetCreated = true;
        this._config.CharacterClasses.Add(knight);
        var sword = setup.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        sword.Group = 0;
        sword.Number = 0;
        sword.Width = 1;
        sword.Height = 1;
        sword.MaximumItemLevel = 15;
        sword.IsActive = true;
        sword.Name = "Short Sword";
        this._config.Items.Add(sword);
        var potion = setup.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        potion.Group = 14;
        potion.Number = 3;
        potion.Width = 1;
        potion.Height = 1;
        potion.Durability = 9;
        potion.IsActive = true;
        potion.Name = "Large Healing Potion";
        this._config.Items.Add(potion);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        this._source = new Mock<IDataSource<GameConfiguration>>();
        this._source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, OnboardingPlugIn>();
        var writes = new PluginWriteOperations(provider, this._source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(this._source.Object);
        this._context.Services.AddSingleton(writes);
        this._toast = new Mock<IToastService>();
        this._context.Services.AddSingleton(this._toast.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<OnboardingStarterKit>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>
    /// Restores the culture and disposes the test context.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>
    /// A ready-made kit is shown first, then taken over into the form, and one button brings the old kit back. The saved
    /// settings aren't touched by any of it.
    /// </summary>
    [Test]
    public void ReadyMadeKitIsShownTakenOverAndTakenBack()
    {
        var saved = this._plugin.CustomConfiguration;
        var page = this._context.Render<OnboardingStarterKit>();
        page.WaitForElement(".kit-preset", LoadTimeout);
        page.Find(".kit-preset[data-preset='Easy']").Click();
        Assert.That(page.Find(".kit-preset-preview").TextContent, Does.Contain("50,000 → 300,000"));
        Assert.That(page.Find("#kit-preview-zen").TextContent, Does.Contain("50,000"), "looking changes nothing");

        page.Find(".kit-preset-apply").Click();
        Assert.That(page.Find("#kit-preview-zen").TextContent, Does.Contain("300,000"));
        Assert.That(page.FindAll(".kit-preset-notice"), Has.Count.EqualTo(1));

        page.Find(".kit-preset-undo").Click();
        Assert.That(page.Find("#kit-preview-zen").TextContent, Does.Contain("50,000"));
        Assert.That(page.FindAll(".kit-preset-undo"), Is.Empty);
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(saved));
    }

    /// <summary>
    /// The spot of a "walk to" step is chosen on the map; only its two numbers change.
    /// </summary>
    [Test]
    public void TheSpotOfAStepIsChosenOnTheMap()
    {
        var before = new OnboardingConfiguration();
        before.Steps.Clear();
        before.Steps.Add(new OnboardingStep { Id = "walk", Kind = OnboardingStepKind.WalkTo, TitleEn = "Walk", TitleVi = "Đi", MapNumber = 77, X = 5, Y = 6, Radius = 4 });
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(before);
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#step-place-0").Count == 1, LoadTimeout);
        Assert.That(cut.Find("#step-place-0 .map-place__name").TextContent, Does.Contain("5 / 6"));
        cut.Find("#step-place-0 .map-place__value").Click();
        cut.Find("#step-place-0-x").Change("201");
        cut.Find(".map-place__close").Click();
        cut.Find("#onboarding-save").Click();

        cut.WaitForState(() => this._plugin.CustomConfiguration?.Contains("201", StringComparison.Ordinal) is true, LoadTimeout);
        var saved = JsonSerializer.Deserialize<OnboardingConfiguration>(this._plugin.CustomConfiguration!)!.Steps.Single();
        Assert.That((saved.MapNumber, saved.X, saved.Y, saved.Radius), Is.EqualTo(((short)77, (byte)201, (byte)6, before.Steps.Single().Radius)));
    }

    /// <summary>
    /// The page lists the steps and the kit; edits, a moved step, a new step and a new class item are saved into the
    /// plug-in's configuration.
    /// </summary>
    [Test]
    public void EditsAreSavedIntoThePlugInConfiguration()
    {
        var defaultSteps = new OnboardingConfiguration().Steps.Count;
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count == defaultSteps, LoadTimeout);
        Assert.That(cut.Markup, Does.Contain("Talk to a merchant").And.Contain("Nói chuyện với một thương nhân"));
        Assert.That(cut.FindAll("#kit-items .kit-item"), Has.Count.EqualTo(new StarterKitConfiguration().Items.Count));
        Assert.That(cut.Find("#kit-items .kit-class").InnerHtml, Does.Contain("Dark Knight"), "The classes come from the game data.");

        cut.Find("#onboarding-level").Change("5");
        cut.Find("#kit-zen").Change("12345");
        cut.Find("#kit-who").Change("account");
        cut.Find("[data-step='kill-10'] .step-up").Click();
        cut.Find("#onboarding-add").Click();
        cut.Find("#kit-add-4 button").Click();
        cut.Find(".lookup-number__choice").Click();
        cut.Find(".lookup-number__choice").Click();
        cut.Find("#onboarding-save").Click();

        cut.WaitForState(() => this._plugin.CustomConfiguration?.Contains("12345", StringComparison.Ordinal) is true, LoadTimeout);
        var saved = JsonSerializer.Deserialize<OnboardingConfiguration>(this._plugin.CustomConfiguration!)!;
        Assert.That(saved.NewCharacterMaxLevel, Is.EqualTo(5));
        Assert.That(saved.StarterKit.Zen, Is.EqualTo(12345));
        Assert.That(saved.StarterKit.PerAccount, Is.True);
        Assert.That(saved.Steps, Has.Count.EqualTo(defaultSteps + 1));
        Assert.That(saved.Steps.First().Id, Is.EqualTo("kill-10"), "Moved up.");
        Assert.That(saved.StarterKit.Items.Last().ClassNumber, Is.EqualTo(4));
    }

    /// <summary>
    /// The preview follows the fields, the switches and the order of the steps, before anything is saved.
    /// </summary>
    [Test]
    public void ThePreviewFollowsTheFields()
    {
        var before = this._plugin.CustomConfiguration;
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);

        cut.Find("#kit-zen").Input("12345");
        Assert.That(cut.Find("#newcomer-preview-chat").TextContent, Does.Contain("12,345 zen"));

        cut.Find("[data-step='kill-10'] .step-up").Click();
        cut.Find("[data-step='kill-10'] .step-title-en").Input("Typed now");
        Assert.That(cut.Find("#newcomer-preview-guide").TextContent, Does.Contain("Typed now"));
        Assert.That(cut.Find(".newcomer-preview__step").TextContent, Does.Contain("1. Typed now"));

        cut.Find("#kit-enabled").Change(false);
        Assert.That(cut.FindAll("#newcomer-preview-kit-off"), Has.Count.EqualTo(1));
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(before), "Nothing is saved.");
    }

    /// <summary>
    /// The previews of the page show the buff and the cash shop step only when players get them.
    /// </summary>
    /// <param name="isOn">Whether the item of the buff and the cash shop are switched on.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThePreviewsLeaveOutWhatIsSwitchedOffAsync([Values] bool isOn)
    {
        var effect = new HNMO.Persistence.BasicModel.MagicEffectDefinition();
        effect.PowerUpDefinitions.Add(new HNMO.Persistence.BasicModel.PowerUpDefinition { TargetAttribute = HNMO.GameLogic.Attributes.Stats.TotalStrength, Boost = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue() });
        this._config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 43, Name = "Seal", IsActive = isOn, ConsumeEffect = effect });
        this._config.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration();
        using (var context = this._context.Services.GetRequiredService<IPersistenceContextProvider>().CreateNewContext())
        {
            var shop = context.CreateNew<PlugInConfiguration>();
            shop.TypeId = typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn).GUID;
            shop.IsActive = isOn;
            this._config.PlugInConfigurations.Add(shop);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#newcomer-preview-website").Count > 0, LoadTimeout);

        Assert.That(cut.FindAll("#kit-preview-buff"), Has.Count.EqualTo(isOn ? 1 : 0));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent.Contains("Open the cash shop", StringComparison.Ordinal), Is.EqualTo(isOn));
        Assert.That(cut.Find("#newcomer-preview-website").TextContent.Contains("Seal for 60 minutes", StringComparison.Ordinal), Is.EqualTo(isOn));
        Assert.That(cut.Find("[data-step='open-cash-shop']"), Is.Not.Null, "The host can still edit the step.");
    }

    /// <summary>
    /// K3 (owner decision): the starter kit is a reward setting. An Administrator who is neither the host nor a
    /// delegate can't save it; nothing changes. The test above is the control (the host saves).
    /// </summary>
    [Test]
    public void AnAdministratorWhoIsNotTheHostCanNotSaveTheStarterKit()
    {
        var before = this._plugin.CustomConfiguration;
        K3TestHostSetup.UseHost("someone-else", "someone-else-id");
        try
        {
            var cut = this._context.Render<OnboardingStarterKit>();
            cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);
            cut.Find("#kit-zen").Change("12345");
            cut.Find("#onboarding-save").Click();
            Thread.Sleep(500);
            Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(before));
            this._toast.Verify(t => t.ShowError(It.Is<string>(m => m.Contains("Only the host account", StringComparison.Ordinal))), Times.Once);
        }
        finally
        {
            K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
        }
    }

    /// <summary>
    /// Saving without a change keeps every value, also the ones the page doesn't show and an item this season doesn't have.
    /// </summary>
    [Test]
    public void SavingWithoutAChangeKeepsEverything()
    {
        var before = new OnboardingConfiguration();
        before.StarterKit.Items.Add(new StarterKitItem { Group = 15, Number = 499, Count = 2, Durability = 7, ExcellentOptions = 63, OptionLevel = 7, Skill = true, Luck = true, ClassNumber = 4 });
        before.Steps.First().Reward.Items.Add(new MissionItemReward { Group = 15, Number = 498, Level = 3, Count = 4 });
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(before);

        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);
        cut.Find("#kit-zen").Change((before.StarterKit.Zen + 1).ToString(CultureInfo.InvariantCulture));
        cut.Find("#onboarding-save").Click();
        before.StarterKit.Zen++;
        cut.WaitForState(() => this._plugin.CustomConfiguration!.Contains($"{before.StarterKit.Zen}", StringComparison.Ordinal), LoadTimeout);

        var saved = JsonSerializer.Deserialize<OnboardingConfiguration>(this._plugin.CustomConfiguration!)!;
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(JsonSerializer.Serialize(before)));
    }

    /// <summary>
    /// A step shows only the fields its kind needs, and "any" is a word instead of a number.
    /// </summary>
    [Test]
    public void AStepShowsOnlyWhatItsKindNeeds()
    {
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);
        Assert.That(cut.Find("[data-step='kill-10'] .edit-row__text").TextContent, Does.Contain("Defeat 10 × any monster"));
        Assert.That(cut.FindAll("[data-step='kill-10'] .edit-row__body > .event-fields > .event-fields__wide > .lookup-number"), Has.Count.EqualTo(2), "The monster and the map.");
        cut.Find("[data-step='kill-10'] .step-kind").Change("ReachLevel");
        Assert.That(cut.Find("[data-step='kill-10'] .edit-row__text").TextContent, Does.Contain("Reach level 10"));
        Assert.That(cut.FindAll("[data-step='kill-10'] .edit-row__body > .event-fields > .event-fields__wide > .lookup-number"), Is.Empty);
        cut.Find("[data-step='kill-10'] .step-kind").Change("UseItem");
        cut.Find("[data-step='kill-10'] .step-item").Change("14");
        Assert.That(cut.Find("[data-step='kill-10'] .edit-row__text").TextContent, Does.Contain("Use 10 × anything from"));
    }

    /// <summary>
    /// A potion which is added counts single pieces: its stack size isn't written into the kit.
    /// </summary>
    [Test]
    public void AnAddedPotionCountsSinglePieces()
    {
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#kit-add--1 button").Count == 1, LoadTimeout);
        cut.Find("#kit-add--1 button").Click();
        cut.Find(".lookup-number__search").Input("Healing Potion");
        cut.Find(".lookup-number__choice").Click();
        cut.Find("#onboarding-save").Click();
        cut.WaitForAssertion(() => Assert.That(JsonSerializer.Deserialize<OnboardingConfiguration>(this._plugin.CustomConfiguration!)!.StarterKit.Items.Last(), Has.Property("Group").EqualTo(14).And.Property("Durability").EqualTo(0).And.Property("Count").EqualTo(1)), LoadTimeout);
    }

    /// <summary>
    /// Invalid entries are listed and nothing is saved.
    /// </summary>
    [Test]
    public void InvalidEntriesAreNotSaved()
    {
        var before = this._plugin.CustomConfiguration;
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);
        cut.Find("[data-step='kill-10'] .step-id").Change("talk-merchant");
        cut.Find("#onboarding-save").Click();
        cut.WaitForState(() => cut.FindAll("#onboarding-errors li").Count > 0, LoadTimeout);
        Assert.That(cut.Find("#onboarding-errors").TextContent, Does.Contain(string.Format(Resources.OnboardingErrorDuplicateId, "talk-merchant")));
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>
    /// The messages name the item, the class and the step instead of their numbers.
    /// </summary>
    [Test]
    public void ErrorsNameTheItemAndTheClass()
    {
        var game = new HNMO.Persistence.BasicModel.GameConfiguration();
        game.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 58, Name = "Test Sword", IsActive = false });
        game.CharacterClasses.Add(new HNMO.Persistence.BasicModel.CharacterClass { Number = 4, Name = "Dark Knight" });
        var step = new OnboardingStep { Id = "one", TitleEn = "First step", Target = 1 };
        var errors = OnboardingStarterKit.Apply(
            new OnboardingConfiguration { FileName = string.Empty },
            [(step, "0 58 0 1"), (new OnboardingStep { Id = "two", TitleEn = "Second step", Target = 0 }, "a sword")],
            string.Empty,
            [new StarterKitItem { Group = 0, Number = 58, Count = 0, ClassNumber = 4 }, new StarterKitItem { Group = 0, Number = 58, Count = 1, ClassNumber = -1 }],
            game);
        Assert.That(errors, Is.EqualTo(new[]
        {
            string.Format(Resources.OnboardingErrorTarget, "Second step"),
            string.Format(Resources.MissionsErrorItems, "Second step"),
            string.Format(Resources.OnboardingErrorKitItem, "Test Sword for Dark Knight"),
            string.Format(Resources.OnboardingErrorInactiveItem, "Test Sword for Dark Knight"),
            string.Format(Resources.OnboardingErrorInactiveItem, "Test Sword for every class"),
            string.Format(Resources.OnboardingErrorInactiveItem, "Test Sword (First step)"),
        }));
    }

    /// <summary>
    /// The preview of a kit which is off shows no reward at all, though its items, zen and coins are set.
    /// </summary>
    [Test]
    public void ThePreviewOfADisabledKitShowsNoRewards()
    {
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#kit-preview-zen").Count > 0, LoadTimeout);
        Assert.That(cut.FindAll("#kit-preview-nothing"), Is.Empty);

        cut.InvokeAsync(() => cut.Find("#kit-enabled").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false })).GetAwaiter().GetResult();

        cut.WaitForState(() => cut.FindAll("#kit-preview-nothing").Count == 1, LoadTimeout);
        Assert.That(cut.FindAll("#kit-preview-items, #kit-preview-zen, #kit-preview-coins, #kit-preview-points, #kit-preview-buff"), Is.Empty);
    }

    /// <summary>
    /// The page reads the plug-in's row from the database, not from the panel's cached configuration, which can miss a
    /// row the game server added at its first start.
    /// </summary>
    [Test]
    public void TheSettingsAreReadFromTheDatabase()
    {
        this._source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#onboarding-steps .guide-step").Count > 0, LoadTimeout);
        Assert.That(cut.Markup, Does.Not.Contain(Resources.OnboardingNotInstalled));
    }

    /// <summary>Shows a warning beside any starter kit item or buff that is inactive in the current season.</summary>
    [Test]
    public void ShowsWarningBesideInactiveKitItemsAndBuff()
    {
        var cut = this._context.Render<OnboardingStarterKit>();
        cut.WaitForState(() => cut.FindAll("#kit-buff-card").Count > 0, LoadTimeout);

        Assert.That(cut.FindAll(".kit-buff-inactive-warning"), Is.Not.Empty);
        Assert.That(cut.FindAll(".kit-item-inactive-warning"), Is.Not.Empty);
    }
}
