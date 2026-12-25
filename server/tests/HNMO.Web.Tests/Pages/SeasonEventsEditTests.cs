// <copyright file="SeasonEventsEditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the fields of the pages "Season 6 events" and "Season 9 events".
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonEventsEditTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugin = null!;
    private string _file = null!;

    /// <summary>Uses English texts.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-season-events-{Guid.NewGuid():N}.json");
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores the culture and disposes the test context.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        File.Delete(this._file);
    }

    /// <summary>The length of the blessing is shown in minutes; seconds which are no whole minute stay until the host changes them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheBlessingIsEditedInMinutesAsync()
    {
        var cut = await this.OpenAsync<S6Events>(typeof(S6EventsPlugIn), new S6EventsConfiguration { FileName = this._file, XMasEnabled = true, Enabled = true, XMasBuffDurationSeconds = 100 }).ConfigureAwait(false);
        Assert.That(cut.Find("#s6-xmas-blessing").GetAttribute("value"), Is.EqualTo("1.67"));
        cut.Find("#s6-xmas-blessing").Blur();
        this.SaveUnchanged(cut);
        Assert.That(this.Saved<S6EventsConfiguration>().XMasBuffDurationSeconds, Is.EqualTo(100));

        cut.Find("#s6-xmas-blessing").Change("45");
        this.Save(cut);
        Assert.That(this.Saved<S6EventsConfiguration>().XMasBuffDurationSeconds, Is.EqualTo(2700));
    }

    /// <summary>
    /// The chance of a Lucky Coin is edited in per cent. Settings saved before it existed show 10 %, and stay as they are
    /// until the host changes something; then only the changed value is written.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheChanceOfALuckyCoinIsEditedInPercentAsync()
    {
        var cut = await this.OpenAsync<S6Events>(typeof(S6EventsPlugIn), new { FileName = this._file, Enabled = true, XMasMinReset = 3 }).ConfigureAwait(false);
        Assert.That(cut.Find("#s6-luckycoin-drop").GetAttribute("value"), Is.EqualTo("10"));
        this.SaveUnchanged(cut);

        cut.Find("#s6-luckycoin-drop").Change("2.5");
        this.Save(cut);
        var saved = this.Saved<S6EventsConfiguration>();
        Assert.That((saved.LuckyCoinDropRatePer10k, saved.XMasMinReset), Is.EqualTo((250, 3)));
        Assert.That(this._plugin.CustomConfiguration, Does.Not.Contain(nameof(S6EventsConfiguration.XMasBuffDurationSeconds)));
    }

    /// <summary>In Vietnamese an invasion without a Vietnamese name has its English one, and the time zone is chosen from a list.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnInvasionAlwaysHasATitleAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var settings = new SeasonNineEventsConfiguration { FileName = this._file, TimeZone = "Somewhere/Else" };
        settings.Invasions = [new S9InvasionScheduleEntry { Id = "mine", NameEn = "My invasion", NameVi = " " }];
        var cut = await this.OpenAsync<S9Events>(typeof(SeasonNineEventsPlugIn), settings).ConfigureAwait(false);
        Assert.That(cut.Find("#s9-invasion-mine").TextContent, Does.Contain("My invasion"));

        this.SaveUnchanged(cut);
        Assert.That(this.Saved<SeasonNineEventsConfiguration>().TimeZone, Is.EqualTo("Somewhere/Else"), "an unknown zone stays");
        cut.Find("select#s9Zone").Change("Australia/Sydney");
        this.Save(cut);
        Assert.That(this.Saved<SeasonNineEventsConfiguration>().TimeZone, Is.EqualTo("Australia/Sydney"));
    }

    /// <summary>The time zone of the Season 6 events is chosen from a list.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheZoneOfTheSeasonSixEventsIsChosenAsync()
    {
        var cut = await this.OpenAsync<S6Events>(typeof(S6EventsPlugIn), new S6EventsConfiguration { FileName = this._file, TimeZone = "Somewhere/Else" }).ConfigureAwait(false);
        Assert.That(cut.Find("select#s6Zone").GetAttribute("value"), Is.EqualTo("Somewhere/Else"));
        cut.Find("select#s6Zone").Change("Australia/Sydney");
        this.Save(cut);
        Assert.That(this.Saved<S6EventsConfiguration>().TimeZone, Is.EqualTo("Australia/Sydney"));
    }

    /// <summary>Another value changed elsewhere stays and is shown then; the same one is refused with the input kept; saving again works.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WhatWasChangedElsewhereStaysAsync()
    {
        var settings = new S6EventsConfiguration { FileName = this._file, XMasEnabled = true, Enabled = true, XMasBuffDurationSeconds = 60 };
        var cut = await this.OpenAsync<S6Events>(typeof(S6EventsPlugIn), settings).ConfigureAwait(false);
        settings.TimeZone = "Europe/Paris";
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(settings);

        cut.Find("#s6-xmas-blessing").Change("45");
        this.Save(cut);
        var saved = this.Saved<S6EventsConfiguration>();
        Assert.That((saved.XMasBuffDurationSeconds, saved.TimeZone), Is.EqualTo((2700, "Europe/Paris")));
        cut.WaitForAssertion(() => Assert.That(cut.Find("select#s6Zone").GetAttribute("value"), Is.EqualTo("Europe/Paris")), LoadTimeout);

        cut.Find("#s6-xmas-blessing").Change("46");
        this.Save(cut);
        Assert.That(this.Saved<S6EventsConfiguration>().XMasBuffDurationSeconds, Is.EqualTo(2760));

        saved.XMasBuffDurationSeconds = 120;
        var elsewhere = this._plugin.CustomConfiguration = JsonSerializer.Serialize(saved);
        cut.WaitForState(() => cut.FindAll("#s6-xmas-blessing").Count == 1, LoadTimeout);
        cut.Find("#s6-xmas-blessing").Change("47");
        cut.FindAll(".event-save .btn-primary").First().Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".alert-danger").TextContent, Does.StartWith("Not saved.")), LoadTimeout);
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(elsewhere));
        Assert.That(cut.Find("#s6-xmas-blessing").GetAttribute("value"), Is.EqualTo("47"));
    }

    private async Task<IRenderedComponent<TPage>> OpenAsync<TPage>(Type plugIn, object settings)
        where TPage : IComponent
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var game = setup.CreateNew<GameConfiguration>();
        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = plugIn.GUID;
        this._plugin.IsActive = true;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(settings, settings.GetType());
        game.PlugInConfigurations.Add(this._plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, SeasonNineEventsPlugIn>();
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<TPage>>());
        var cut = this._context.Render<TPage>();
        cut.WaitForState(() => cut.FindAll(".event-grid").Count == 1, LoadTimeout);
        return cut;
    }

    private void Save<TPage>(IRenderedComponent<TPage> cut)
        where TPage : IComponent
    {
        this._plugin.CustomConfiguration += " ";
        var before = this._plugin.CustomConfiguration;
        cut.FindAll(".event-save .btn-primary").First().Click();
        cut.WaitForState(() => this._plugin.CustomConfiguration != before, LoadTimeout);
    }

    // Nothing is written then, so the message tells that it is done.
    private void SaveUnchanged<TPage>(IRenderedComponent<TPage> cut)
        where TPage : IComponent
    {
        var before = this._plugin.CustomConfiguration;
        cut.FindAll(".event-save .btn-primary").First().Click();
        cut.WaitForState(() => cut.FindAll(".alert-success").Count == 1, LoadTimeout);
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(before));
    }

    private T Saved<T>()
        where T : class => PlugInSettings.Parse<T>(this._plugin.CustomConfiguration)!;
}
