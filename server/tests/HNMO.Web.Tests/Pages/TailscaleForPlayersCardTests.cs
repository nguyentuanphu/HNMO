// <copyright file="TailscaleForPlayersCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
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
        HostFeatureSource.Use(null);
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
        HostFeatureSource.Use(null);
        CultureInfo.CurrentUICulture = this._culture;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
    }

    /// <summary>Off by default; a change is saved at once, and what another page changed meanwhile stays.</summary>
    /// <param name="language">The UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void AChangeIsSavedAtOnce(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        Assert.That(card.Find("#profile-tailscale-players p.small").ClassList, Does.Contain("text-body-secondary").And.Not.Contain("text-muted"));
        Assert.That(card.Find("#tailscale-players").HasAttribute("checked"), Is.False);
        Assert.That(card.Find("#tailscale-players-state").ClassList, Does.Contain("text-body-secondary").And.Not.Contain("text-danger"));
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith(language == "vi" ? "Đang tắt:" : "Off:"));

        this._file = new HostSettings { WelcomeCoins = 25 };
        card.Find("#tailscale-players").Change(true);
        Assert.That((this._file.ShowTailscaleToPlayers, this._file.WelcomeCoins), Is.EqualTo((true, 25)));
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith(language == "vi" ? "Đang bật:" : "On:"));
        Assert.That(card.Find("#tailscale-players-state").ClassList, Does.Contain("text-success").And.Not.Contain("text-danger"));

        card.Find("#tailscale-players").Change(false);
        Assert.That(this._file.ShowTailscaleToPlayers, Is.False);
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith(language == "vi" ? "Đang tắt:" : "Off:"));
        Assert.That(card.Find("#tailscale-players-state").ClassList, Does.Contain("text-body-secondary"));
    }

    /// <summary>Without Tailscale the switch is grey and says why; what is on can still be turned off.</summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="shown">Whether it was on.</param>
    [TestCase("en", false)]
    [TestCase("en", true)]
    [TestCase("vi", false)]
    [TestCase("vi", true)]
    public void WithoutTailscaleItSaysWhy(string language, bool shown)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this._file.ShowTailscaleToPlayers = shown;
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => false));
        Assert.That(card.Find("#tailscale-players").HasAttribute("disabled"), Is.EqualTo(!shown));
        Assert.That(card.Find("#tailscale-players-state").ClassList, Does.Contain("text-body-secondary"));
        Assert.That(card.Find("#tailscale-players-state").TextContent, Does.StartWith(language == "vi" ? "Tailscale không chạy trên máy này" : "Tailscale isn't running"));
    }

    /// <summary>When the host rule switches Tailscale off, it says so using consistent "server" wording in Vietnamese.</summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="shown">Whether it was already on.</param>
    [TestCase("en", false)]
    [TestCase("en", true)]
    [TestCase("vi", false)]
    [TestCase("vi", true)]
    public void WhenFunctionIsSwitchedOffItUsesServerWording(string language, bool shown)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        HostFeatureSource.Use(now => new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.Tailscale] = false })));
        this._file.ShowTailscaleToPlayers = shown;
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));

        Assert.That(card.Find("#tailscale-players").HasAttribute("disabled"), Is.EqualTo(!shown));
        var state = card.Find("#tailscale-players-state");
        Assert.That(state.ClassList, Does.Contain("text-body-secondary").And.Not.Contain("text-danger"));
        if (language == "vi")
        {
            Assert.That(state.TextContent, Is.EqualTo("Chức năng này đang tắt với server này."));
            Assert.That(state.TextContent, Does.Not.Contain("máy chủ"));
        }
        else
        {
            Assert.That(state.TextContent, Is.EqualTo("This function is switched off for this server."));
        }
    }

    /// <summary>A file which can't be written is told with error styling, and the switch keeps its place.</summary>
    /// <param name="language">The UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void AFailureIsTold(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this._service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("held"));
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        card.Find("#tailscale-players").Change(true);

        var state = card.Find("#tailscale-players-state");
        Assert.That(state.TextContent, Does.StartWith(language == "vi" ? "Chưa lưu được:" : "This wasn't saved"));
        Assert.That(state.ClassList, Does.Contain("text-danger").And.Not.Contain("text-body-secondary").And.Not.Contain("text-success"));
        Assert.That(state.GetAttribute("role"), Is.EqualTo("alert"));
        Assert.That(card.Find("#tailscale-players").HasAttribute("checked"), Is.False);
    }

    /// <summary>An unreadable settings file during save also surfaces the error state cleanly.</summary>
    [Test]
    public void AnUnreadableFileDuringSaveIsTold()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        this._service.Setup(s => s.LoadToSave()).Throws(new HostSettingsUnreadableException(new IOException("held")));
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        card.Find("#tailscale-players").Change(true);

        var state = card.Find("#tailscale-players-state");
        Assert.That(state.TextContent, Is.EqualTo("Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại."));
        Assert.That(state.ClassList, Does.Contain("text-danger"));
        Assert.That(card.Find("#tailscale-players").HasAttribute("checked"), Is.False);
    }

    /// <summary>When Hub feature availability changes live, the card updates without losing Vietnamese language.</summary>
    [Test]
    public void FeatureAvailabilityChangesUpdateLiveInVietnamese()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        using var context = this.CreateContext();
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));
        Assert.That(card.Find("#tailscale-players").HasAttribute("disabled"), Is.False);

        HostFeatureSource.Use(now => new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            now,
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.PhonePlay] = false })));
        HubFeatureGate.Default.NotifyChanged();

        card.WaitForAssertion(() =>
        {
            Assert.That(card.Find("#tailscale-players").HasAttribute("disabled"), Is.True);
            Assert.That(card.Find("#tailscale-players-state").TextContent, Is.EqualTo("Chức năng này đang tắt với server này."));
        });
    }

    /// <summary>Card renders cleanly across all four seasons in EN and VI without raw tokens or forbidden words.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="language">The UI culture.</param>
    [TestCase("s6", "en")]
    [TestCase("s6", "vi")]
    [TestCase("s9", "en")]
    [TestCase("s9", "vi")]
    [TestCase("arena", "en")]
    [TestCase("arena", "vi")]
    [TestCase("classic", "en")]
    [TestCase("classic", "vi")]
    public void RendersCleanlyAcrossAllFourSeasonsInEnAndVi(string season, string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var context = this.CreateContext(season);
        var card = context.Render<TailscaleForPlayersCard>(p => p.Add(c => c.FindTailscale, () => true));

        Assert.That(card.Find("#profile-tailscale-players-title").TextContent, Is.EqualTo(language == "vi" ? "Tailscale cho người chơi" : "Tailscale for players"));
        Assert.That(card.Find("label[for=tailscale-players]").TextContent, Is.EqualTo(language == "vi" ? "Hiện Tailscale cho người chơi" : "Show Tailscale to players"));
        Assert.That(card.Markup, Does.Not.Contain("||").And.Not.Contain("@src=").And.Not.Contain("@stamp="));
        Assert.That(card.Markup, Does.Not.Contain("licence").IgnoreCase.And.Not.Contain("license").IgnoreCase.And.Not.Contain("giấy phép").IgnoreCase);
    }

    private BunitContext CreateContext(string? season = null)
    {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.Services.AddSingleton(this._service.Object);
        if (!string.IsNullOrEmpty(season))
        {
            context.Services.AddSingleton(new AdminPanelSeason(season));
        }

        return context;
    }
}
