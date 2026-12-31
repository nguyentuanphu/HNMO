// <copyright file="RateTuningPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// bUnit tests for the party experience on the admin panel page Rate Tuning.
/// </summary>
[TestFixture]
public sealed class RateTuningPageTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugIn = null!;

    /// <summary>Sets up the page with a stored configuration.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            this._plugIn = setup.CreateNew<PlugInConfiguration>();
            this._plugIn.TypeId = typeof(RateTuningPlugIn).GUID;
            this._plugIn.IsActive = true;
            this._plugIn.SetConfiguration(new RateTuningConfiguration(), null);
            config.PlugInConfigurations.Add(this._plugIn);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, RateTuningPlugIn>();
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false }));
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<RateTuning>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>The table shows the usual values; saving them unchanged stores nothing, so the game stays as it is.</summary>
    [Test]
    public void UsualPartyValuesAreNotStored()
    {
        var cut = this._context.Render<RateTuning>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#rt-party-2").GetAttribute("value"), Is.EqualTo("160")), Timeout);
        Assert.That(cut.Find("#rt-party-set-5").GetAttribute("value"), Is.EqualTo("300"));

        this.Save(cut);
        Assert.That(this.Saved.PartyExpBonuses, Is.Empty);
    }

    /// <summary>A changed value is stored with the whole table, and the button puts the usual values back.</summary>
    [Test]
    public void ChangedPartyValuesAreStoredAndCanBeReset()
    {
        var cut = this._context.Render<RateTuning>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#rt-party-3"), Has.Count.EqualTo(1)), Timeout);
        cut.Find("#rt-party-3").Change(250);
        cut.Find("#rt-party-set-3").Change(99999);
        this.Save(cut);
        Assert.That(this.Saved.PartyExpBonuses.Select(e => (e.PartySize, e.ExpPercent, e.DifferentClassesExpPercent)), Is.EqualTo(new[] { (2, 160, 0), (3, 250, 10000), (4, 200, 270), (5, 220, 300) }));

        cut.Find("#rt-party-reset").Click();
        this.Save(cut);
        Assert.That(this.Saved.PartyExpBonuses, Is.Empty);
    }

    /// <summary>An out-of-range Soul rate is rejected by validation and not saved.</summary>
    [Test]
    public void InvalidSoulRateIsNotSaved()
    {
        var cut = this._context.Render<RateTuning>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#rtSoulBase"), Has.Count.EqualTo(1)), Timeout);
        cut.Find("#rtSoulBase").Change(101);
        cut.Find("button.btn-primary").Click();

        Assert.Multiple(() =>
        {
            Assert.That(this.Saved.SoulSuccessRatePercent, Is.Not.EqualTo(101));
            Assert.That(cut.Markup, Does.Not.Contain("Rate tuning settings saved."));
        });
    }

    private RateTuningConfiguration Saved => this._plugIn.GetConfiguration<RateTuningConfiguration>(null)!;

    private void Save(IRenderedComponent<RateTuning> cut)
    {
        cut.Find("button.btn-primary").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Rate tuning settings saved.")), Timeout);
    }
}
