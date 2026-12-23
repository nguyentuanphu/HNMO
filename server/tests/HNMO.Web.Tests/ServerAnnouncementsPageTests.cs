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
