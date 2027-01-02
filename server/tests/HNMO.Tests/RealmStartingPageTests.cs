// <copyright file="RealmStartingPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;

/// <summary>Tests of the page a host sees while HNMO still starts.</summary>
[TestFixture]
public class RealmStartingPageTests
{
    /// <summary>
    /// The page opens the panel with a script: a <c>meta refresh</c> doesn't reload the sign-up address, which has a <c>#</c> part.
    /// </summary>
    [Test]
    public void OpensThePanelWithAScriptAndKeepsTheRefreshOnlyForBrowsersWithoutScripts()
    {
        var page = RealmStartingPage.Render("Season 6.3", "Season 6.3", 12);
        Assert.That(page, Does.Contain("location.reload()"));
        Assert.That(page, Does.Contain($"answer.headers.get('{RealmStartingPage.HeaderName}')"), "client/web/tests/realm-starting-page.test.mjs runs the script");
        Assert.That(page, Does.Contain("<noscript><meta http-equiv=\"refresh\" content=\"5\" /></noscript>"));
        Assert.That(page.Split("http-equiv=\"refresh\""), Has.Length.EqualTo(2));
        Assert.That(page, Does.Contain("data-seconds=\"12\""));
        Assert.That(page, Does.Contain("0m 12s").And.Contain("0 phút 12 giây"));
    }

    /// <summary>Internal "Shared Host" names are shown as "HNMO", with no "mùa giải" wording and a language switch.</summary>
    [Test]
    public void HidesSharedHostAndSeasonJargonAndIncludesLanguageSwitch()
    {
        var page = RealmStartingPage.Render("Shared Host", "Máy chủ dùng chung", 75);
        Assert.That(page, Does.Not.Contain("Shared Host"));
        Assert.That(page, Does.Not.Contain("Máy chủ dùng chung"));
        Assert.That(page, Does.Not.Contain("mùa giải"));
        Assert.That(page, Does.Contain("HNMO is starting…"));
        Assert.That(page, Does.Contain("HNMO đang khởi động…"));
        Assert.That(page, Does.Contain("id=\"lang-en\"").And.Contain("id=\"lang-vi\""));
        Assert.That(page, Does.Contain("1m 15s").And.Contain("1 phút 15 giây"));
        Assert.That(page, Does.Contain("HNMO has stopped. Open HNMO Server again."));
        Assert.That(page, Does.Contain("HNMO đã dừng. Anh/chị mở lại HNMO Server."));
        Assert.That(page, Does.Not.Contain("One host account"));
        Assert.That(page, Does.Contain("save/logs/server.log"));
    }

    /// <summary>Both languages are present separately for every season and no title mixes them together.</summary>
    /// <param name="nameEn">The English name.</param>
    /// <param name="nameVi">The Vietnamese name.</param>
    [TestCase("Season 6.3", "Season 6.3")]
    [TestCase("Season 9", "Season 9")]
    [TestCase("Arena", "Đấu trường (Arena)")]
    [TestCase("Classic 0.97d", "Classic 0.97d")]
    public void SpeaksOneLanguageAtATime(string nameEn, string nameVi)
    {
        var page = RealmStartingPage.Render(nameEn, nameVi);
        Assert.That(page, Does.Contain("<title>HNMO — Starting…</title>"));
        Assert.That(page, Does.Contain($"{nameEn} is starting…").And.Contain($"{nameVi} đang khởi động…"));
        Assert.That(page, Does.Not.Contain("same host account"));
        Assert.That(page, Does.Not.Contain("id=\"elapsed\""));
    }

    /// <summary>While the data of the worlds is moved, the page says that instead of talking about a first start.</summary>
    [Test]
    public void SaysAnotherReasonInBothLanguages()
    {
        var page = RealmStartingPage.Render("Season 6.3", "Season 6.3", null, "The data is being moved (40%).", "Đang chuyển dữ liệu <40%>.");
        Assert.That(page, Does.Contain("The data is being moved (40%). This page opens"));
        Assert.That(page, Does.Contain("&lt;40%&gt;. Trang này"));
        Assert.That(page, Does.Not.Contain("first start").And.Not.Contain("thiết lập cơ sở dữ liệu"));
    }

    /// <summary>A name is text, never HTML.</summary>
    [Test]
    public void EncodesTheName()
        => Assert.That(RealmStartingPage.Render("<b>x</b>", "<b>y</b>"), Does.Not.Contain("<b>"));
}
