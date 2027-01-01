// <copyright file="S9SystemsEditTests.cs" company="HNMO">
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
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the easy fields of the admin panel's "Season 9 systems" page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class S9SystemsEditTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugin = null!;

    /// <summary>
    /// Sets up the page with the default configuration.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = typeof(SeasonNineSystemsPlugIn).GUID;
        this._plugin.IsActive = true;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration());
        config.PlugInConfigurations.Add(this._plugin);
        foreach (var (number, name, kind) in new[] { (3, "Spider", NpcObjectKind.Monster), (229, "Marlon", NpcObjectKind.PassiveNpc), (682, "Monica", NpcObjectKind.PassiveNpc) })
        {
            var monster = setup.CreateNew<MonsterDefinition>();
            monster.Number = (short)number;
            monster.Designation = name;
            monster.ObjectKind = kind;
            config.Monsters.Add(monster);
        }

        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, SeasonNineSystemsPlugIn>();
        var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<S9Systems>>());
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

    /// <summary>Saving without a change writes the same settings; the built-in lists stay empty in the file.</summary>
    [Test]
    public void SavingWithoutAChangeKeepsEverything()
    {
        var cut = this.Render();
        cut.Find("#s9-save").Click();
        cut.WaitForState(() => cut.FindAll(".alert-success").Count == 1, LoadTimeout);

        Assert.That(JsonSerializer.Serialize(this.Saved()), Is.EqualTo(JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true })));
    }

    /// <summary>Chances are shown in percent and saved as the game reads them.</summary>
    [Test]
    public void ChancesAreEditedInPercent()
    {
        var cut = this.Render();
        Assert.That(cut.Find("#pentagram-drop").GetAttribute("value"), Is.EqualTo((new SeasonNineSystemsConfiguration().PentagramDropChance / 100.0).ToString(CultureInfo.InvariantCulture)));
        cut.Find("#pentagram-drop").Change("0.07");
        cut.FindAll("#muun-energy input")[0].Change("15");
        this.Save(cut);

        var saved = this.Saved();
        Assert.Multiple(() =>
        {
            Assert.That(saved.PentagramDropChance, Is.EqualTo(7));
            Assert.That(saved.MuunLevelUpEnergyCosts, Is.EqualTo(new[] { 15, 20, 30, 40 }));
        });
    }

    /// <summary>The pentagrams of certain monsters are on at first and can be switched off.</summary>
    [Test]
    public void PentagramsOfMonstersCanBeSwitchedOff()
    {
        var cut = this.Render();
        Assert.That(cut.Find("#pentagram-monsters").HasAttribute("checked"), Is.True);
        cut.Find("#pentagram-monsters").Change(false);
        this.Save(cut);
        Assert.That(this.Saved().PentagramDropsOfMonsters, Is.False);
    }

    /// <summary>The NPC fields offer the NPCs and no monsters; the default NPC is one of them.</summary>
    /// <param name="field">The field.</param>
    [TestCase("muun-npc")]
    [TestCase("pentagram-npc")]
    public void NpcFieldsOfferNpcs(string field)
    {
        var cut = this.Render();
        cut.Find($"#{field} button").Click();
        var choices = cut.FindAll(".lookup-number__choice").Select(choice => choice.TextContent).ToList();
        Assert.That(choices, Has.Some.Contains("Monica").And.Some.Contains("Marlon").And.None.Contains("Spider"));
        cut.FindAll(".lookup-number__choice").Single(choice => choice.TextContent.Contains("Marlon", StringComparison.Ordinal)).Click();
        this.Save(cut);
        var saved = this.Saved();
        Assert.That(field == "muun-npc" ? saved.MuunExchangeNpcNumber : saved.PentagramMixNpcNumber, Is.EqualTo(229));
    }

    /// <summary>A stored number which isn't in the list is shown and stays: a monster with its name, an unknown one as unknown.</summary>
    [Test]
    public void OtherNumbersOfNpcsStay()
    {
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { MuunExchangeNpcNumber = 3, PentagramMixNpcNumber = 9998 });
        var cut = this.Render();
        Assert.That(cut.Find("#muun-npc").TextContent, Does.Contain("Spider"));
        Assert.That(cut.Find("#pentagram-npc").TextContent, Does.Contain("Unknown in this season"));
        cut.Find("#pentagram-drop").Change("0.07");
        this.Save(cut);
        Assert.That((this.Saved().MuunExchangeNpcNumber, this.Saved().PentagramMixNpcNumber), Is.EqualTo((3, 9998)));
    }

    /// <summary>The inner numbers and the drop chance without an effect aren't on the page, and saving keeps them.</summary>
    [Test]
    public void HiddenValuesStay()
    {
        var pet = SeasonNineSystemsCatalog.Muuns[0] with { Id = 7001, MuunType = 77, OptionIndex = 8001 };
        var option = SeasonNineSystemsCatalog.MuunOptions[0] with { Index = 8001 };
        var errtel = new ErrtelOptionSetting { Index = 9001, ErrtelNumber = 221, Rank = 1, Rate = 100, Name = "Mine %d" };
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { MuunDropRatePermille = 321, MuunPets = [pet], MuunOptions = [option], ErrtelOptions = [errtel] });
        var cut = this.Render();
        foreach (var (button, row) in new[] { ("#muun-show", ".muun-pet"), ("#muun-options-show", ".muun-option"), ("#errtel-show", ".errtel-option") })
        {
            cut.Find(button).Click();
            cut.Find(row).TriggerEvent("ontoggle", EventArgs.Empty);
            Assert.That(cut.FindAll($"{row} .event-fields"), Is.Not.Empty);
        }

        Assert.That(cut.FindAll("input").Select(input => input.GetAttribute("value")), Has.None.AnyOf("7001", "77", "8001", "9001"));
        Assert.That(cut.Find(".s9-systems").TextContent, Does.Not.Contain("Inner"));

        cut.Find("#muun-7001-name").Change("My Muun");
        cut.Find("#opt-8001-name").Change("Text %d");
        cut.Find("#errtel-9001-name").Change("Other %d");
        this.Save(cut);
        var saved = this.Saved();
        Assert.Multiple(() =>
        {
            Assert.That(saved.MuunDropRatePermille, Is.EqualTo(321));
            Assert.That(saved.MuunPets, Is.EqualTo(new[] { pet with { Name = "My Muun" } }));
            Assert.That(saved.MuunOptions, Is.EqualTo(new[] { option with { Name = "Text %d" } }));
            Assert.That(saved.ErrtelOptions!.Select(entry => (entry.Index, entry.Name)), Is.EqualTo(new[] { (9001, "Other %d") }));
        });
    }

    /// <summary>A Muun is described in words, and a change of one leaves all others and all its other values alone.</summary>
    [Test]
    public void OneChangedMuunLeavesTheOthersAlone()
    {
        var cut = this.Render();
        cut.Find("#muun-show").Click();
        var rows = cut.FindAll(".muun-pet");
        Assert.That(rows, Has.Count.EqualTo(SeasonNineSystemsCatalog.Muuns.Count));
        Assert.That(rows.Any(row => row.TextContent.Contains("Unknown effect", StringComparison.Ordinal)), Is.False);
        var first = SeasonNineSystemsCatalog.Muuns[0];
        cut.FindAll(".muun-pet")[0].TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find($"#muun-{first.Id}-name").Change("My Muun");
        this.Save(cut);

        var saved = this.Saved().MuunPets!;
        var expected = JsonSerializer.Serialize(SeasonNineSystemsCatalog.Muuns).Replace(JsonSerializer.Serialize(first), JsonSerializer.Serialize(first with { Name = "My Muun" }), StringComparison.Ordinal);
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(expected));
    }

    /// <summary>The bonus of an errtel keeps its exact values, and a chance to take one out is saved in its place.</summary>
    [Test]
    public void ErrtelTablesKeepTheirExactValues()
    {
        var cut = this.Render();
        cut.Find("#errtel-show").Click();
        cut.FindAll(".errtel-option")[0].TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find(".errtel-option input[id^=errtel-]").Change("Other text %d");
        cut.Find("#rates-show").Click();
        cut.Find("#errtel-rates input[aria-label='Rank 2, level 3']").Change("12.5");
        this.Save(cut);

        var saved = this.Saved();
        var builtIn = SeasonNineSystemsCatalog.ErrtelOptions[0];
        Assert.Multiple(() =>
        {
            Assert.That(saved.ErrtelOptions![0].Name, Is.EqualTo("Other text %d"));
            Assert.That(saved.ErrtelOptions![0].Values, Is.EqualTo(builtIn.Values));
            Assert.That(saved.ErrtelOptions![0].MixRates, Is.EqualTo(builtIn.MixRates));
            Assert.That(saved.ErrtelExtractionRates!.Single(rate => rate.Rank == 2 && rate.Level == 3).Rate, Is.EqualTo(1250));
            Assert.That(saved.ErrtelExtractionRates!, Has.Count.EqualTo(55));
        });
    }

    /// <summary>A number which isn't allowed is put right when the field is left, and the inner numbers can't be searched for.</summary>
    [Test]
    public void FieldsShowWhatIsSavedAndTheSearchIgnoresHiddenNumbers()
    {
        var pet = SeasonNineSystemsCatalog.Muuns[0] with { Id = 7001, Name = "Mine" };
        var option = SeasonNineSystemsCatalog.MuunOptions[0] with { Index = 8001 };
        var errtel = new ErrtelOptionSetting { Index = 9001, ErrtelNumber = 221, Rank = 1, Rate = 100, Name = "Mine %d" };
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { MuunPets = [pet], MuunOptions = [option], ErrtelOptions = [errtel] });
        var cut = this.Render();
        cut.Find("#muun-cost-1").Input("-5");
        cut.Find("#muun-cost-1").Change("-5");
        Assert.That(cut.Find("#muun-cost-1").GetAttribute("value"), Is.EqualTo("0"));
        cut.Find("#rates-show").Click();
        cut.Find("#errtel-rate-2-3").Input("150");
        cut.Find("#errtel-rate-2-3").Change("150");
        Assert.That(cut.Find("#errtel-rate-2-3").GetAttribute("value"), Is.EqualTo("100"));
        foreach (var (show, row, search, number) in new[] { ("#muun-show", ".muun-pet", "Search a Muun", "7001"), ("#muun-options-show", ".muun-option", "Search an effect", "8001"), ("#errtel-show", ".errtel-option", "Search a bonus", "9001") })
        {
            cut.Find(show).Click();
            Assert.That(cut.FindAll(row), Has.Count.EqualTo(1));
            cut.Find($"input[aria-label^='{search}']").Input(number);
            Assert.That(cut.FindAll(row), Is.Empty, search);
        }

        this.Save(cut);
        Assert.That(this.Saved().MuunLevelUpEnergyCosts![0], Is.Zero);
        Assert.That(this.Saved().ErrtelExtractionRates!.Single(rate => rate.Rank == 2 && rate.Level == 3).Rate, Is.EqualTo(10000));
    }

    /// <summary>Verifies all 47 monster elements are shown and host edits to all 6 fields are saved.</summary>
    [Test]
    public void RendersAndSavesEditedMonsterElementAttributes()
    {
        var cut = this.Render();
        var cards = cut.FindAll(".monster-element");
        Assert.That(cards, Has.Count.EqualTo(47));

        var firstCard = cards[0];
        firstCard.QuerySelector("select")!.Change(PentagramElement.Fire.ToString());
        var inputs = firstCard.QuerySelectorAll("input[type='number']");
        // Order: DamageMin, DamageMax, AttackRate, DefenseRate, Defense
        inputs[0].Change("901");
        inputs[1].Change("902");
        inputs[2].Change("903");
        inputs[3].Change("904");
        inputs[4].Change("905");

        this.Save(cut);

        var edited = this.Saved().MonsterElements.Single(m => m.MonsterNumber == 586);
        Assert.Multiple(() =>
        {
            Assert.That(edited.Element, Is.EqualTo(PentagramElement.Fire));
            Assert.That(edited.DamageMin, Is.EqualTo(901));
            Assert.That(edited.DamageMax, Is.EqualTo(902));
            Assert.That(edited.AttackRate, Is.EqualTo(903));
            Assert.That(edited.DefenseRate, Is.EqualTo(904));
            Assert.That(edited.Defense, Is.EqualTo(905));
        });
    }

    /// <summary>Verifies the Muun monster drop rate field renders and saves in EN and VI.</summary>
    [Test]
    public void MuunDropRateRendersAndSavesInEnAndVi()
    {
        // Legacy untouched default 50 clears to 0 on load, and hint is shown in EN and VI.
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { MuunDropRatePermille = 50 });
        var cut = this.Render();
        Assert.That(cut.Find("#muun-drop").GetAttribute("value"), Is.EqualTo("0"));
        Assert.That(cut.Find("#muun-drop-hint").TextContent, Does.Contain("0.01 % = about 1 in 10,000 monsters"));

        cut.Find("#muun-drop").Change("12.5");
        this.Save(cut);
        Assert.That(this.Saved().MuunDropRatePermille, Is.EqualTo(1250));
        Assert.That(this.Saved().MuunDropRateDefaultCleared, Is.True);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var viCut = this.Render();
        Assert.That(viCut.Find("#muun-drop").GetAttribute("value"), Is.EqualTo("12.5"));
        Assert.That(viCut.Find("#muun-drop-hint").TextContent, Does.Contain("0.01 % = khoảng 1 trong 10.000 quái"));
        viCut.Find("#muun-drop").Change("0.5");
        this.Save(viCut);
        Assert.That(this.Saved().MuunDropRatePermille, Is.EqualTo(50));
    }

    private IRenderedComponent<S9Systems> Render()
    {
        var cut = this._context.Render<S9Systems>();
        cut.WaitForState(() => cut.FindAll("#s9-save").Count == 1, LoadTimeout);
        return cut;
    }

    private void Save(IRenderedComponent<S9Systems> cut)
    {
        var before = this._plugin.CustomConfiguration;
        cut.Find("#s9-save").Click();
        cut.WaitForState(() => this._plugin.CustomConfiguration != before, LoadTimeout);
    }

    private SeasonNineSystemsConfiguration Saved() => JsonSerializer.Deserialize<SeasonNineSystemsConfiguration>(this._plugin.CustomConfiguration!)!;
}
