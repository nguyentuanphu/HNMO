// <copyright file="ServerAnnouncementsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>Tests of the page <see cref="ServerAnnouncements"/>.</summary>
[TestFixture]
public class ServerAnnouncementsPageTests
{
    /// <summary>Everything else stays when one text is changed, also a language which the page doesn't show.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<ServerAnnouncements>(".sa-message");
        cut.Find("#sa-0-vi").Change("Xin chào ||\nmọi người");
        page.SaveAndCompare(cut, "#server-announcements-settings-save", c => c.Messages.First().Text = c.Messages.First().Text.WithTranslation(CultureInfo.GetCultureInfo("vi"), "Xin chào | mọi người"));
    }

    /// <summary>Messages are added, moved and removed; the sentence follows.</summary>
    [Test]
    public void MessagesAreAddedMovedAndRemoved()
    {
        using var page = CreatePage();
        var cut = page.Render<ServerAnnouncements>(".sa-message");
        Assert.That(cut.Find("#sa-summary").TextContent, Does.Contain("Every 1.5 minute(s)").And.Contain("2 message(s)"));
        cut.Find("#sa-add").Click();
        cut.Find("#sa-2-en").Change("Third");
        cut.Find("#sa-2-type").Change(nameof(MessageType.SlideNotice));
        cut.Find("#sa-2-up").Click();
        cut.Find("#sa-0-remove").Click();
        cut.Find("#sa-interval").Change("0");
        Assert.That(cut.Find("#sa-summary").TextContent, Does.Contain("Every 10 seconds").And.Contain("2 message(s)"));

        page.Save(cut, "#server-announcements-settings-save");
        Assert.That(page.Saved.Messages.Select(m => (m.Text.Value, m.Type)), Is.EqualTo(new[] { ((string?)"Third", MessageType.SlideNotice), ("Second", MessageType.BlueNormal) }));
    }

    /// <summary>The preview follows every keystroke and the switch, before anything is saved.</summary>
    [Test]
    public void ThePreviewFollowsTheFields()
    {
        using var page = CreatePage();
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<ServerAnnouncements>(".sa-message");
        Assert.That(cut.FindAll("#sa-preview-hidden"), Is.Empty);

        cut.Find("#sa-0-en").Input("Typed now ");
        Assert.That(cut.Find(".sa-preview__part").TextContent, Does.EndWith("Typed now"));
        cut.Find("#sa-0-type").Change(nameof(MessageType.GoldenCenter));
        Assert.That(cut.Find(".sa-preview__part").ClassList, Does.Contain("pp-golden"));
        cut.Find("#sa-1-remove").Click();
        Assert.That(cut.FindAll(".sa-preview__part"), Has.Count.EqualTo(1));
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(before), "Nothing is saved.");
    }

    /// <summary>While the announcements are off, the preview says so.</summary>
    [Test]
    public void ThePreviewSaysThatItIsOff()
    {
        using var page = CreatePage();
        page.PlugIn.IsActive = false;
        var cut = page.Render<ServerAnnouncements>(".sa-message");
        Assert.That(cut.Find("#sa-preview-hidden").TextContent, Does.Contain("it is off"));
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, ServerAnnouncementsPlugIn, ServerAnnouncementsConfiguration> CreatePage() =>
        new(_ => new ServerAnnouncementsConfiguration
        {
            Interval = TimeSpan.FromSeconds(90),
            Messages =
            [
                new() { Text = "Hello||vi=Chào||de=Hallo", Type = MessageType.GuildNotice },
                new() { Text = "Second", Type = MessageType.BlueNormal },
            ],
        });
}
