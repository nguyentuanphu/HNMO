// <copyright file="RealmStartingPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;

/// <summary>Tests of the page a host sees while a season still starts.</summary>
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
        Assert.That(page, Does.Contain("<span id=\"elapsed\">12</span>s"));
    }

    /// <summary>Both languages are there for every season; nothing tells a new host to use an account they don't have yet.</summary>
    /// <param name="nameEn">The English name.</param>
    /// <param name="nameVi">The Vietnamese name.</param>
    [TestCase("Season 6.3", "Season 6.3")]
    [TestCase("Season 9", "Season 9")]
    [TestCase("Arena", "Đấu trường (Arena)")]
    [TestCase("Classic 0.97d", "Cổ điển 0.97d")]
    public void SpeaksBothLanguages(string nameEn, string nameVi)
    {
        var page = RealmStartingPage.Render(nameEn, nameVi);
        Assert.That(page, Does.Contain($"<title>HNMO — {nameEn} is starting… / {nameVi} đang khởi động…</title>"));
        Assert.That(page, Does.Contain("when it is ready").And.Contain("khi sẵn sàng"));
        Assert.That(page, Does.Not.Contain("same host account"));
        Assert.That(page, Does.Not.Contain("id=\"elapsed\""));
    }

    /// <summary>While the data of the worlds is moved, the page says that instead of talking about a first start.</summary>
    [Test]
    public void SaysAnotherReasonInBothLanguages()
    {
        var page = RealmStartingPage.Render("Season 6.3", "Season 6.3", null, "The data is being moved (40%).", "Đang chuyển dữ liệu <40%>.");
        Assert.That(page, Does.Contain("<p>The data is being moved (40%). This page opens"));
        Assert.That(page, Does.Contain("&lt;40%&gt;. Trang này"));
        Assert.That(page, Does.Not.Contain("first start").And.Not.Contain("thiết lập cơ sở dữ liệu"));
    }

    /// <summary>A name is text, never HTML.</summary>
    [Test]
    public void EncodesTheName()
        => Assert.That(RealmStartingPage.Render("<b>x</b>", "<b>y</b>"), Does.Not.Contain("<b>"));
}
