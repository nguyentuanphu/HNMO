// <copyright file="WebsiteBannerPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.PlayerPreviews;
using HNMO.Web.AdminPanel.Services;

/// <summary>Tests of the <see cref="WebsiteBannerPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class WebsiteBannerPreviewTests
{
    /// <summary>The banner has the host's name, text, links and colours, and the website's words in the player's language.</summary>
    [Test]
    public void ShowsTheBannerInBothLanguages()
    {
        using var harness = new PreviewHarness();
        var brand = new HostBrandSettings { Name = "Titan", ShortDescription = "For friends", WebsiteLink = "https://titan.example/start", DiscordLink = "https://chat.example/a", AccentColor = "#112233" };
        var cut = Render(harness, brand);

        Assert.That(cut.Find(".banner-preview__name").TextContent, Does.Contain("Titan").And.Contain("S6.3"));
        Assert.That(cut.Find("#website-banner-preview-description").TextContent, Is.EqualTo("For friends"));
        Assert.That(cut.FindAll(".banner-preview__link").Select(link => link.TextContent), Is.EqualTo(new[] { "titan.example", "chat.example" }));
        Assert.That(cut.Find(".banner-preview").GetAttribute("style"), Does.Contain("--bp-accent:#112233").And.Contain($"--bp-bg:{WebsiteThemePalette.All[0].Background}"));
        Assert.That(cut.Find(".banner-preview__crest").TextContent, Is.EqualTo("H"));
        Assert.That(cut.FindAll("#website-banner-preview-missing"), Is.Empty);
        Assert.That(cut.Find(".banner-preview").TextContent, Does.Contain("Enter the game →"));
        PreviewHarness.AssertHarmless(cut);

        cut.Find("#website-banner-preview-vi").Change(true);
        Assert.That(cut.Find(".banner-preview").TextContent, Does.Contain("Vào trò chơi →"));
    }

    /// <summary>An empty description and links which the website refuses are said in words.</summary>
    [Test]
    public void SaysWhatPlayersDoNotSee()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, new HostBrandSettings { WebsiteLink = "http://titan.example", DiscordLink = "javascript:alert(1)", ZaloLink = "https://zalo.example/a" });

        Assert.That(cut.Find(".banner-preview__name").TextContent, Does.Contain(HostBrandSettings.DefaultName));
        Assert.That(cut.FindAll("#website-banner-preview-description, #website-banner-preview-links"), Is.Empty);
        Assert.That(cut.FindAll("#website-banner-preview-missing li"), Has.Count.EqualTo(4));
    }

    /// <summary>A colour which is no colour never gets into the style, and texts stay texts.</summary>
    [Test]
    public void TextsAndColoursOfTheHostAreHarmless()
    {
        using var harness = new PreviewHarness();
        var cut = Render(harness, new HostBrandSettings { Name = "A & B", ShortDescription = PreviewHarness.Script, AccentColor = "red;background:url(//x)", TextColor = "#12345" });

        PreviewHarness.AssertHarmless(cut);
        Assert.That(cut.Find("#website-banner-preview-description").TextContent, Is.EqualTo("scriptalert(1)/script"), "The website takes the signs away, too.");
        Assert.That(cut.Find(".banner-preview").GetAttribute("style"), Does.Not.Contain("url").And.Contain($"--bp-accent:{WebsiteThemePalette.All[0].Accent};").And.Contain($"--bp-text:{WebsiteThemePalette.All[0].Text}"));
    }

    /// <summary>The badge names the season of the panel.</summary>
    /// <param name="season">The season.</param>
    /// <param name="badge">The badge.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, "S6.3")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "S9")]
    [TestCase(HnmoSeasonInstance.Arena, "Arena")]
    [TestCase(HnmoSeasonInstance.Classic, "Classic 0.97d")]
    public void TheBadgeNamesTheSeason(string season, string badge)
    {
        using var harness = new PreviewHarness(season: season);
        Assert.That(Render(harness, new HostBrandSettings()).Find(".banner-preview__name .pp-badge").TextContent, Is.EqualTo(badge));
    }

    private static IRenderedComponent<WebsiteBannerPreview> Render(PreviewHarness harness, HostBrandSettings brand) =>
        harness.Context.Render<WebsiteBannerPreview>(p => p.Add(c => c.Brand, brand));
}
