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
        Assert.That(cut.Find("#muun-drop").GetAttribute("value"), Is.EqualTo("0.5"));
        cut.Find("#muun-drop").Change("1.25");
        cut.Find("#pentagram-drop").Change("0.07");
        cut.FindAll("#muun-energy input")[0].Change("15");
        this.Save(cut);

        var saved = this.Saved();
        Assert.Multiple(() =>
        {
            Assert.That(saved.MuunDropRatePermille, Is.EqualTo(125));
            Assert.That(saved.PentagramDropChance, Is.EqualTo(7));
            Assert.That(saved.MuunLevelUpEnergyCosts, Is.EqualTo(new[] { 15, 20, 30, 40 }));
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
