// <copyright file="RemoteSupportConsentCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>The card which gives the linked hub account the permission to control this server for some hours.</summary>
[TestFixture]
[NonParallelizable]
public sealed class RemoteSupportConsentCardTests
{
    private readonly List<(string Step, string Text)> _done = [];
    private CultureInfo _culture = null!;
    private HostSettings _file = null!;
    private Mock<IHostSettingsService> _service = null!;
    private Mock<IAdminAuditRepository> _audit = null!;

    /// <summary>Sets up a settings file and an audit.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._done.Clear();
        this._file = new HostSettings { WelcomeCoins = 25 };
        this._service = new Mock<IHostSettingsService>();
        this._service.Setup(s => s.Load()).Returns(() => this._file);
        this._service.Setup(s => s.LoadToSave()).Returns(() => this._file);
        this._service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => this._done.Add(("save", string.Empty))).Returns(Task.CompletedTask);
        this._audit = new Mock<IAdminAuditRepository>();
        this._audit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>()))
            .Returns((AdminAuditEntry entry, CancellationToken _) =>
            {
                this._done.Add(("audit", entry.Operation));
                return ValueTask.CompletedTask;
            });
    }

    /// <summary>Puts the language back.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>The permission is really saved, after its line in the history, and another page sees it; taking it back works at once.</summary>
    [Test]
    public void ThePermissionIsSavedAndTakenBack()
    {
        using var context = this.CreateContext();
        var card = this.Render(context, true);
        card.Find("#remote-support-enable-btn").Click();
        Assert.That(this._done, Is.EqualTo(new[] { ("audit", "hub_remote_consent_given"), ("save", string.Empty) }));
        Assert.That(HubRemoteControlConsent.IsGiven(this._file, DateTimeOffset.UtcNow), Is.True);
        Assert.That(this._file.WelcomeCoins, Is.EqualTo(25));

        var second = this.Render(context, true);
        Assert.That(second.Find("#remote-support-countdown").TextContent, Does.Contain("60"));
        second.Find("#remote-support-revoke-btn").Click();
        Assert.That(this._file.HubRemoteControlUntilUtc, Is.Null);
        Assert.That(this._done[^1], Is.EqualTo(("audit", "hub_remote_consent_revoked")));
        Assert.That(second.FindAll("#remote-support-countdown"), Is.Empty);
    }

    /// <summary>Without a link it says why it can't be given; what was given can still be taken back.</summary>
    /// <param name="language">The language.</param>
    /// <param name="text">The start of the text.</param>
    [TestCase("en", "Link this server")]
    [TestCase("vi", "Hãy liên kết server")]
    public void WithoutALinkItSaysWhy(string language, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var context = this.CreateContext();
        var card = this.Render(context, false);
        Assert.That(card.Find("#remote-support-enable-btn").HasAttribute("disabled"), Is.True);
        Assert.That(card.Find("#remote-support-blocked").TextContent, Does.StartWith(text));

        this._file.HubRemoteControlUntilUtc = DateTimeOffset.UtcNow.AddMinutes(10);
        this.Render(context, false).Find("#remote-support-revoke-btn").Click();
        Assert.That(this._file.HubRemoteControlUntilUtc, Is.Null);
    }

    /// <summary>When the history can't be written the permission isn't given; taking it back doesn't depend on it.</summary>
    [Test]
    public void TheHistoryComesFirst()
    {
        this._audit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>())).Throws(new IOException("no database"));
        using var context = this.CreateContext();
        var card = this.Render(context, true);
        card.Find("#remote-support-enable-btn").Click();
        Assert.That(this._file.HubRemoteControlUntilUtc, Is.Null);
        Assert.That(card.Find("#remote-support-error").TextContent, Is.Not.Empty);

        this._file.HubRemoteControlUntilUtc = DateTimeOffset.UtcNow.AddMinutes(10);
        this.Render(context, true).Find("#remote-support-revoke-btn").Click();
        Assert.That(this._file.HubRemoteControlUntilUtc, Is.Null);
    }

    private BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.Services.AddLogging();
        context.AddAuthorization().SetAuthorized("host");
        context.Services.AddSingleton(this._service.Object);
        context.Services.AddSingleton(this._audit.Object);
        return context;
    }

    private IRenderedComponent<RemoteSupportConsentCard> Render(BunitContext context, bool isLinked)
        => context.Render<RemoteSupportConsentCard>(p => p.Add(c => c.CheckLinked, () => isLinked));
}
