// <copyright file="OnOffSwitchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using AngleSharp.Html.Dom;
using Bunit;
using HNMO.Web.AdminPanel.Components;

/// <summary>Tests of <see cref="OnOffSwitch"/>: it says what is the case now.</summary>
[TestFixture]
[NonParallelizable]
public sealed class OnOffSwitchTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Sets up the page host.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._context = new BunitContext();
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>The text names the present state, in both languages.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="isOn">The state.</param>
    /// <param name="text">The expected text.</param>
    [TestCase("en", true, "On")]
    [TestCase("en", false, "Off")]
    [TestCase("vi", true, "Đang bật")]
    [TestCase("vi", false, "Đang tắt")]
    public void TextNamesThePresentState(string culture, bool isOn, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var cut = this._context.Render<OnOffSwitch>(p => p.Add(s => s.IsOn, isOn).Add(s => s.Name, "/move"));
        var input = (IHtmlInputElement)cut.Find("input[role=switch]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("label").TextContent, Is.EqualTo(text));
            Assert.That(input.IsChecked, Is.EqualTo(isOn));
            Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("/move"));
            Assert.That(cut.Find("label").GetAttribute("for"), Is.EqualTo(input.Id));
        });
    }

    /// <summary>A click asks for the other state once; while it is saved, further clicks do nothing.</summary>
    [Test]
    public void AsksOnceWhileSaving()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var asked = new List<bool>();
        var saved = new TaskCompletionSource();
        var cut = this._context.Render<OnOffSwitch>(p => p.Add(s => s.IsOn, true).Add(s => s.Name, "x").Add(s => s.OnChange, async (bool isOn) =>
        {
            asked.Add(isOn);
            await saved.Task.ConfigureAwait(true);
        }));

        cut.Find("input").Change(false);
        cut.WaitForAssertion(() => Assert.That(cut.Find("label").TextContent, Is.EqualTo("Saving…")));
        cut.Find("input").Change(false);
        saved.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Find("label").TextContent, Is.EqualTo("On")));
        Assert.That(asked, Is.EqualTo(new[] { false }));
    }

    /// <summary>A refused change brings the switch back: it never shows a state which isn't the case.</summary>
    [Test]
    public void RefusedChangeBringsTheSwitchBack()
    {
        var cut = this._context.Render<OnOffSwitch>(p => p.Add(s => s.IsOn, true).Add(s => s.Name, "x").Add(s => s.OnChange, (bool _) => { }));
        cut.Find("input").Change(false);
        cut.WaitForAssertion(() => Assert.That(((IHtmlInputElement)cut.Find("input")).IsChecked, Is.True));
    }
}
