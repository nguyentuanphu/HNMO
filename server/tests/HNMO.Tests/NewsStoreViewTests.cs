// <copyright file="NewsStoreViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.News;

/// <summary>Tests of the rules of <see cref="NewsStore"/> which the game server and the preview for the host share.</summary>
[TestFixture]
public class NewsStoreViewTests
{
    /// <summary>An empty language is filled from the other one, and the entered post stays as it is.</summary>
    [Test]
    public void CompleteFillsTheOtherLanguage()
    {
        var input = new NewsPost { Id = "a", TitleVi = " Khai mở ", BodyEn = "Come in", ImageUrl = "javascript:alert(1)", IsPinned = true };
        var post = NewsStore.Complete(input)!;

        Assert.That((post.TitleEn, post.TitleVi, post.BodyEn, post.BodyVi), Is.EqualTo(("Khai mở", "Khai mở", "Come in", "Come in")));
        Assert.That(post.ImageUrl, Is.Empty);
        Assert.That((post.Id, post.IsPinned), Is.EqualTo(("a", true)));
        Assert.That((input.TitleEn, input.TitleVi), Is.EqualTo((string.Empty, " Khai mở ")));
    }

    /// <summary>A post without a title can't be stored.</summary>
    [Test]
    public void CompleteNeedsATitle() => Assert.That(NewsStore.Complete(new NewsPost { TitleEn = " ", BodyEn = "Come in" }), Is.Null);

    /// <summary>Later posts are left out, pinned ones come first, then the newest.</summary>
    [Test]
    public void PublishedGivesTheOrderOfThePlayers()
    {
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        NewsPost[] posts =
        [
            new() { Id = "old", PublishAtUtc = now.AddDays(-3) },
            new() { Id = "new", PublishAtUtc = now },
            new() { Id = "pinned", PublishAtUtc = now.AddDays(-9), IsPinned = true },
            new() { Id = "later", PublishAtUtc = now.AddMinutes(1), IsPinned = true },
        ];

        Assert.That(NewsStore.Published(posts, now, 20).Select(post => post.Id), Is.EqualTo(new[] { "pinned", "new", "old" }));
        Assert.That(NewsStore.Published(posts, now, 2).Select(post => post.Id), Is.EqualTo(new[] { "pinned", "new" }));
        Assert.That(NewsStore.Published(posts, now, 0), Has.Count.EqualTo(1), "At least one post is shown.");
    }
}
