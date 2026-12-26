// <copyright file="ServerAnnouncementsPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;

/// <summary>Tests of the <see cref="ServerAnnouncementsPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class ServerAnnouncementsPreviewTests
{
    /// <summary>Every message is shown with its colour, in its order and in the player's language.</summary>
    [Test]
    public void ShowsTheMessagesInTheirOrder()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, true, ("Hello||vi=Chào", MessageType.GoldenCenter), ("Second", MessageType.BlueNormal), ("Third", MessageType.GuildNotice), ("Fourth", MessageType.SlideNotice));

        Assert.That(cut.FindAll("#sa-preview-hidden"), Is.Empty);
        Assert.That(cut.FindAll(".sa-preview__part").Select(part => part.TextContent), Is.EqualTo(new[] { "Hello", "Second", "[Notice for guild members] Third", "Fourth" }));
        Assert.That(cut.FindAll(".sa-preview__part").Select(part => part.ClassList.Last()), Is.EqualTo(new[] { "pp-golden", "pp-blue", "pp-green", "pp-slide" }));

        cut.Find("#sa-preview-vi").Change(true);
        Assert.That(cut.FindAll(".sa-preview__part").Select(part => part.TextContent).Take(3), Is.EqualTo(new[] { "Chào", "Second", "Thông báo trong Hội: Third" }), "English fills an empty Vietnamese text.");
    }

    /// <summary>A long message is cut where the game server cuts it.</summary>
    [Test]
    public void CutsALongMessageLikeTheServer()
    {
        using var harness = new PreviewHarness();
        var text = new string('ạ', 100);
        var cut = Render(harness, true, (text, MessageType.BlueNormal));
        var parts = cut.FindAll(".sa-preview__part").Select(part => part.TextContent).ToList();
        Assert.That(parts, Is.EqualTo(MessageDisplay.Split(text)).And.Count.EqualTo(2));
        Assert.That(cut.FindAll(".sa-preview__long"), Has.Count.EqualTo(1));
    }

    /// <summary>Classic doesn't know running text; the other seasons do.</summary>
    /// <param name="season">The season.</param>
    /// <param name="css">The class of the text.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, "pp-slide")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "pp-slide")]
    [TestCase(HnmoSeasonInstance.Arena, "pp-slide")]
    [TestCase(HnmoSeasonInstance.Classic, "pp-golden")]
    public void RunningTextDependsOnTheSeason(string season, string css)
    {
        using var harness = new PreviewHarness(season: season);
        var cut = Render(harness, true, ("Hello", MessageType.SlideNotice));
        Assert.That(cut.Find(".sa-preview__part").ClassList, Does.Contain(css));
        Assert.That(cut.FindAll(".sa-preview__old"), Has.Count.EqualTo(season == HnmoSeasonInstance.Classic ? 1 : 0));
    }

    /// <summary>Off, one empty message and only empty messages are said in words.</summary>
    [Test]
    public void SaysWhatPlayersDoNotSee()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, false, ("Hello", MessageType.BlueNormal), (string.Empty, MessageType.BlueNormal));
        Assert.That(cut.Find("#sa-preview-hidden").TextContent, Is.EqualTo("Players don't see this now, because it is off."));
        Assert.That(cut.FindAll(".sa-preview__empty"), Has.Count.EqualTo(1));

        cut = Render(harness, true, (string.Empty, MessageType.BlueNormal));
        Assert.That(cut.Find("#sa-preview-hidden").TextContent, Does.Contain("no message has a text"));
        Assert.That(cut.FindAll("#sa-preview-view"), Is.Empty);
    }

    /// <summary>The host's texts are only text.</summary>
    [Test]
    public void TextsOfTheHostStayText()
    {
        using var harness = new PreviewHarness("vi");
        var cut = Render(harness, true, (PreviewHarness.Script, MessageType.BlueNormal));
        PreviewHarness.AssertHarmless(cut);
        Assert.That(cut.Find(".sa-preview__part").TextContent, Is.EqualTo(PreviewHarness.Script));
    }

    private static IRenderedComponent<ServerAnnouncementsPreview> Render(PreviewHarness harness, bool isOn, params (string Text, MessageType Type)[] messages)
    {
        var configuration = new ServerAnnouncementsConfiguration { Messages = [.. messages.Select(message => new ServerAnnouncementsConfiguration.Announcement { Text = message.Text, Type = message.Type })] };
        return harness.Context.Render<ServerAnnouncementsPreview>(p => p
            .Add(c => c.Configuration, configuration)
            .AddCascadingValue(ServerAnnouncementsPreview.SwitchedOnName, isOn));
    }
}
