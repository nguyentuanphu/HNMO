// <copyright file="WelcomeCoinsCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Tests the part of the coins page where the host sets the welcome coins of new accounts (i393).</summary>
[TestFixture]
[NonParallelizable]
public class WelcomeCoinsCardTests
{
    private readonly List<AdminAuditEntry> _audit = [];
    private readonly SignedInUser _signedIn = new();
    private BunitContext _context = null!;
    private CultureInfo _previousCulture = null!;
    private DirectoryInfo _folder = null!;
    private string? _previousPath;

    private string SettingsPath => Path.Combine(this._folder.FullName, "hnmo-settings.json");

    /// <summary>Sets up the host's settings and signs the host in.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._folder = Directory.CreateTempSubdirectory("hnmo-welcome-card-");
        this._previousPath = AdminGiftAuthorityService.HostSettingsPathOverride;
        AdminGiftAuthorityService.HostSettingsPathOverride = this.SettingsPath;
        HostSettingsStore.Save(this.SettingsPath, new HostSettings { HostLoginName = "boss", GiftAutoUnbindDays = 12 });
        this._audit.Clear();
        this._context = new BunitContext();
        var audit = new Mock<IAdminAuditRepository>();
        audit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<System.Threading.CancellationToken>())).Callback((AdminAuditEntry entry, System.Threading.CancellationToken _) => this._audit.Add(entry));
        this._context.Services.AddSingleton(audit.Object);
        this._context.Services.AddSingleton<AuthenticationStateProvider>(this._signedIn);
        this.SignIn("boss");
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminGiftAuthorityService.HostSettingsPathOverride = this._previousPath;
        this._folder.Delete(true);
    }

    /// <summary>The host changes the amount and the coin type; the other settings stay, and the change is in the history.</summary>
    [Test]
    public void HostChangesAmountAndCoinType()
    {
        var card = this._context.Render<WelcomeCoinsCard>();
        Assert.That(card.Find("#welcome-coins-amount").GetAttribute("value"), Is.EqualTo("1000"));
        Assert.That(card.Find("#welcome-coins-type").GetAttribute("value"), Is.EqualTo("WCoinC"));

        Save(card, "250", "WCoinP");

        card.WaitForState(() => card.FindAll("#welcome-coins-info").Count == 1);
        var settings = HostSettingsStore.TryLoad(this.SettingsPath)!;
        Assert.That((settings.WelcomeCoins, settings.WelcomeCoinType, settings.GiftAutoUnbindDays), Is.EqualTo((250, "WCoinP", 12)));
        Assert.That(WelcomeCoins.ReadOffer()?.ToString(), Is.EqualTo("250 WCoinP"));
        Assert.That(this._audit.Single().Operation, Is.EqualTo("welcome_coins_save"));
        Assert.That(this._audit.Single().ArgumentsJson, Does.Contain("250").And.Contain("WCoinP"));
    }

    /// <summary>0 switches the welcome coins off, and the page says so in both languages.</summary>
    /// <param name="language">The language.</param>
    /// <param name="text">A part of the text.</param>
    [TestCase("en", "get no coins")]
    [TestCase("vi", "không nhận coin")]
    public void ZeroGivesNothing(string language, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var card = this._context.Render<WelcomeCoinsCard>();
        Save(card, "0", "WCoinC");

        card.WaitForState(() => card.FindAll("#welcome-coins-info").Any(i => i.TextContent.Contains(text)));
        Assert.That(HostSettingsStore.TryLoad(this.SettingsPath)!.WelcomeCoins, Is.Zero);
    }

    /// <summary>An amount which isn't possible is refused with a reason, and nothing changes.</summary>
    /// <param name="amount">What the host wrote.</param>
    [TestCase("-1")]
    [TestCase("1000001")]
    [TestCase("many")]
    [TestCase("")]
    public void ImpossibleAmountIsRefused(string amount)
    {
        var card = this._context.Render<WelcomeCoinsCard>();
        Save(card, amount, "WCoinP");

        card.WaitForState(() => card.FindAll("#welcome-coins-error").Any(e => e.TextContent.Contains("0 to 1,000,000")));
        var settings = HostSettingsStore.TryLoad(this.SettingsPath)!;
        Assert.That((settings.WelcomeCoins, settings.WelcomeCoinType), Is.EqualTo((1000, "WCoinC")));
        Assert.That(this._audit, Is.Empty);
    }

    /// <summary>Only the host may change it: another administrator sees it, but can't save, also not with an old page.</summary>
    [Test]
    public void OnlyTheHostMayChangeIt()
    {
        var old = this._context.Render<WelcomeCoinsCard>();
        this.SignIn("helper");
        Save(old, "5", "WCoinC");
        old.WaitForState(() => old.FindAll("#welcome-coins-error").Any(e => e.TextContent.Contains("Only the host")));
        Assert.That(HostSettingsStore.TryLoad(this.SettingsPath)!.WelcomeCoins, Is.EqualTo(1000));

        var card = this._context.Render<WelcomeCoinsCard>();
        Assert.That(card.Find("#welcome-coins-save").HasAttribute("disabled"), Is.True);
        Assert.That(card.Find("#welcome-coins-amount").HasAttribute("disabled"), Is.True);
    }

    /// <summary>Settings which can't be read are never replaced; the page says it instead of failing.</summary>
    [Test]
    public void DamagedSettingsAreLeftAlone()
    {
        var card = this._context.Render<WelcomeCoinsCard>();
        File.WriteAllText(this.SettingsPath, "{ damaged");
        Save(card, "5", "WCoinC");
        card.WaitForState(() => card.FindAll("#welcome-coins-error").Count == 1);
        Assert.That(File.ReadAllText(this.SettingsPath), Is.EqualTo("{ damaged"));

        var opened = this._context.Render<WelcomeCoinsCard>();
        Assert.That(opened.FindAll("#welcome-coins-error"), Has.Count.EqualTo(1));
        Assert.That(opened.Find("#welcome-coins-save").HasAttribute("disabled"), Is.True);
    }

    private static void Save(IRenderedComponent<WelcomeCoinsCard> card, string amount, string coinType)
    {
        card.Find("#welcome-coins-amount").Change(amount);
        card.Find("#welcome-coins-type").Change(coinType);
        card.Find("#welcome-coins-save").Click();
    }

    private void SignIn(string name) => this._signedIn.Name = name;

    private sealed class SignedInUser : AuthenticationStateProvider
    {
        public string Name { get; set; } = string.Empty;

        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, this.Name), new Claim(ClaimTypes.Role, "Administrator")], "test"))));
    }
}
