// <copyright file="TailscaleForPlayersCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>The switch which shows the Tailscale address to players.</summary>
[TestFixture]
[NonParallelizable]
public sealed class TailscaleForPlayersCardTests
{
    private CultureInfo _culture = null!;
    private string? _previousHub;
    private HostSettings _file = null!;
    private Mock<IHostSettingsService> _service = null!;

    /// <summary>Sets up a settings file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._file = new HostSettings();
        this._service = new Mock<IHostSettingsService>();
        this._service.Setup(s => s.Load()).Returns(() => this._file);
        this._service.Setup(s => s.LoadToSave()).Returns(() => this._file);
        this._service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._culture;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
    }

    /// <summary>Off by default; a change is saved at once, and what another page changed meanwhile stays.</summary>
    [Test]
    public void AChangeIsSavedAtOnce()
    {
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        Assert.That(card.Find("#tailscale-players").HasAttribute("checked"), Is.False);

        this._file = new HostSettings { WelcomeCoins = 25 };
        card.Find("#tailscale-players").Change(true);
        Assert.That((this._file.ShowTailscaleToPlayers, this._file.WelcomeCoins), Is.EqualTo((true, 25)));
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith("On:"));

        card.Find("#tailscale-players").Change(false);
        Assert.That(this._file.ShowTailscaleToPlayers, Is.False);
    }

    /// <summary>Without Tailscale the switch is grey and says why; what is on can still be turned off.</summary>
    /// <param name="shown">Whether it was on.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void WithoutTailscaleItSaysWhy(bool shown)
    {
        this._file.ShowTailscaleToPlayers = shown;
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => false));
        Assert.That(card.Find("#tailscale-players").HasAttribute("disabled"), Is.EqualTo(!shown));
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith("Tailscale isn't running"));
    }

    /// <summary>A file which can't be written is told, and the switch keeps its place.</summary>
    [Test]
    public void AFailureIsTold()
    {
        this._service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("held"));
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        card.Find("#tailscale-players").Change(true);
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith("This wasn't saved"));
        Assert.That(card.Find("#tailscale-players").HasAttribute("checked"), Is.False);
    }

    private BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(this._service.Object);
        return context;
    }
}
