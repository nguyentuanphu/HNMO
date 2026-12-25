// <copyright file="NewsPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.GameLogic.PlugIns.News;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;

/// <summary>Tests of the <see cref="NewsPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class NewsPreviewTests
{
    /// <summary>A post which is out stands on the website, on the login screen and in the chat, in the player's language.</summary>
    [Test]
    public void ShowsThePostInBothLanguages()
    {
        using var harness = new PreviewHarness();
        var post = CreatePost();
        post.IsPinned = true;
        var cut = Render(harness, post);

        Assert.That(cut.FindAll("#news-preview-hidden"), Is.Empty);
        Assert.That(cut.Find("#news-preview-website").TextContent, Does.Contain("[Pinned]").And.Contain("Opening").And.Contain("Come in"));
        Assert.That(cut.Find("#news-preview-login").TextContent, Does.Contain("Server news & announcements (1)").And.Contain("Opening"));
        Assert.That(cut.Find("#news-preview-chat").TextContent, Is.EqualTo("[News] Opening — Come in"));

        cut.Find("#news-preview-vi").Change(true);
        Assert.That(cut.Find("#news-preview-website").TextContent, Does.Contain("[Ghim]").And.Contain("Khai mở").And.Contain("Mời vào"));
        Assert.That(cut.Find("#news-preview-login").TextContent, Does.Contain("Tin tức & Thông báo (1)"));
        Assert.That(cut.Find("#news-preview-chat").TextContent, Is.EqualTo("[Tin tức] Khai mở — Mời vào"));
    }

    /// <summary>An empty language is filled from the other one, as when the post is saved.</summary>
    [Test]
    public void AnEmptyLanguageShowsTheOtherOne()
    {
        using var harness = new PreviewHarness("vi");
        var cut = Render(harness, new NewsPost { TitleEn = "Opening", PublishAtUtc = DateTime.UtcNow.AddMinutes(-1) });
        Assert.That(cut.Find("#news-preview-chat").TextContent, Is.EqualTo("[Tin tức] Opening"));
    }

    /// <summary>Without a title there is nothing to see.</summary>
    [Test]
    public void WithoutATitleThereIsNothing()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, new NewsPost { BodyEn = "Come in" });
        Assert.That(cut.Find("#news-preview-hidden").TextContent, Does.Contain("no title"));
        Assert.That(cut.FindAll("#news-preview-view"), Is.Empty);
    }

    /// <summary>A later post tells its time, and it sends no chat line when it's saved.</summary>
    [Test]
    public void ALaterPostTellsItsTime()
    {
        using var harness = new PreviewHarness();
        var post = CreatePost();
        post.PublishAtUtc = DateTime.UtcNow.AddDays(2);
        var cut = Render(harness, post);
        Assert.That(cut.Find("#news-preview-hidden").TextContent, Does.Contain(NewsStore.FormatSydney(post.PublishAtUtc)));
        Assert.That(cut.Find("#news-preview-website").TextContent, Does.Contain("Opening"), "It shows how it will look.");
        Assert.That(cut.Find("#news-preview-chat-off").TextContent, Does.Contain("comes out later"));
    }

    /// <summary>Every switch which hides the post is named at its place.</summary>
    [Test]
    public void SwitchesWhichAreOffAreNamed()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, CreatePost(), new NewsConfiguration { AllowWebsite = false, ShowLoginPanel = false, ChatNoticeOnPublish = false });
        Assert.That(cut.FindAll("#news-preview-hidden"), Is.Empty);
        Assert.That(cut.FindAll("#news-preview-website-off, #news-preview-login-off, #news-preview-chat-off"), Has.Count.EqualTo(3));

        cut = Render(harness, CreatePost(), isActive: false);
        Assert.That(cut.Find("#news-preview-hidden").TextContent, Does.Contain("news system is off"));
        Assert.That(cut.FindAll("#news-preview-website-off, #news-preview-login-off, #news-preview-chat-off"), Has.Count.EqualTo(3));
    }

    /// <summary>The login screen has five places and the website as many as the host sets; pinned posts come first.</summary>
    [Test]
    public void OtherPostsCanTakeThePlaces()
    {
        using var harness = new PreviewHarness();
        var others = Enumerable.Range(0, 5).Select(i => new NewsPost { Id = $"other-{i}", TitleEn = $"Other {i}", IsPinned = true, PublishAtUtc = DateTime.UtcNow.AddDays(-1) }).ToList();
        var cut = Render(harness, CreatePost(), others: others);
        Assert.That(cut.FindAll("#news-preview-website"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#news-preview-login-full").TextContent, Does.Contain("first 5 posts"));

        cut = Render(harness, CreatePost(), new NewsConfiguration { MaxVisiblePosts = 5 }, others: others);
        Assert.That(cut.Find("#news-preview-website-full").TextContent, Does.Contain("5 places"));

        // The post itself, saved before, doesn't take a second place.
        var edited = CreatePost();
        edited.Id = "other-0";
        edited.IsPinned = true;
        cut = Render(harness, edited, new NewsConfiguration { MaxVisiblePosts = 5 }, others: others);
        Assert.That(cut.Find("#news-preview-login").TextContent, Does.Contain("(5)"));
    }

    /// <summary>The login screen always shows the news of Season 6.3.</summary>
    /// <param name="season">The season of the panel.</param>
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public void OtherSeasonsAreNotOnTheLoginScreen(string season)
    {
        using var harness = new PreviewHarness(season: season);
        var cut = Render(harness, CreatePost());
        Assert.That(cut.FindAll("#news-preview-login"), Is.Empty);
        Assert.That(cut.FindAll("#news-preview-login-season"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#news-preview-website"), Has.Count.EqualTo(1));
    }

    /// <summary>The host's texts are only text, and a picture of a stranger's site isn't loaded.</summary>
    [Test]
    public void TextsOfTheHostStayText()
    {
        using var harness = new PreviewHarness();
        var post = CreatePost();
        (post.TitleEn, post.BodyEn, post.ImageUrl) = (PreviewHarness.Script, PreviewHarness.Script, "https://example.com/a.png");
        var cut = Render(harness, post);
        PreviewHarness.AssertHarmless(cut);
        Assert.That(cut.FindAll("img"), Is.Empty);
        Assert.That(cut.Find("#news-preview-website").TextContent, Does.Contain(PreviewHarness.Script).And.Contain("https://example.com/a.png"));

        post.ImageUrl = "javascript:alert(1)";
        cut = Render(harness, post);
        Assert.That(cut.Find("#news-preview-website").TextContent, Does.Contain("this address can't be used").And.Not.Contain("javascript:"));
    }

    private static NewsPost CreatePost() => new()
    {
        TitleEn = "Opening",
        TitleVi = "Khai mở",
        BodyEn = "Come in",
        BodyVi = "Mời vào",
        PublishAtUtc = DateTime.UtcNow.AddMinutes(-1),
    };

    private static IRenderedComponent<NewsPreview> Render(PreviewHarness harness, NewsPost post, NewsConfiguration? configuration = null, bool isActive = true, IReadOnlyList<NewsPost>? others = null) =>
        harness.Context.Render<NewsPreview>(p => p
            .Add(c => c.Draft, post)
            .Add(c => c.Configuration, configuration ?? new NewsConfiguration())
            .Add(c => c.IsActive, isActive)
            .Add(c => c.OtherPosts, others ?? []));
}
