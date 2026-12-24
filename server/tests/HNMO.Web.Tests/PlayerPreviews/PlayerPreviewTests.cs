// <copyright file="PlayerPreviewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using Bunit;
using HNMO.Web.AdminPanel.Components.EasyForm;
using Microsoft.AspNetCore.Components;

/// <summary>Tests of the frame <see cref="PlayerPreview"/>.</summary>
[TestFixture]
[NonParallelizable]
public class PlayerPreviewTests
{
    private static readonly RenderFragment<PlayerPreviewView> Content =
        view => builder => builder.AddContent(0, $"{view.L("Hello", "Xin chào")}, phone: {view.IsPhone}");

    /// <summary>The player's language starts with the panel's one, and both choices change only the content.</summary>
    /// <param name="language">The language of the panel.</param>
    /// <param name="title">The title of the card.</param>
    /// <param name="greeting">The content at the start.</param>
    [TestCase("en", "How players see it", "Hello")]
    [TestCase("vi", "Người chơi sẽ thấy", "Xin chào")]
    public void ShowsTheChosenLanguageAndScreen(string language, string title, string greeting)
    {
        using var harness = new PreviewHarness(language);
        var cut = harness.Context.Render<PlayerPreview>(p => p.Add(c => c.Id, "demo").Add(c => c.ChildContent, Content).Add(c => c.Note, "note"));

        Assert.That(cut.Find("#demo").GetAttribute("aria-labelledby"), Is.EqualTo("demo-heading"));
        Assert.That(cut.Find("#demo-heading").TextContent, Is.EqualTo(title));
        Assert.That(cut.Find("#demo-view").TextContent, Does.Contain(greeting).And.Contain("phone: False"));
        Assert.That(cut.Find("#demo-note").TextContent, Is.EqualTo("note"));
        Assert.That(cut.FindAll("#demo-hidden"), Is.Empty);

        cut.Find("#demo-vi").Change(true);
        cut.Find("#demo-phone").Change(true);
        Assert.That(cut.Find("#demo-view").TextContent, Does.Contain("Xin chào").And.Contain("phone: True"));
        Assert.That(cut.Find("#demo-view").ClassList, Does.Contain("player-preview__screen--phone"));

        cut.Find("#demo-en").Change(true);
        cut.Find("#demo-computer").Change(true);
        Assert.That(cut.Find("#demo-view").TextContent, Does.Contain("Hello").And.Contain("phone: False"));
        Assert.That(cut.Find("#demo-heading").TextContent, Is.EqualTo(title), "The panel keeps its own language.");
    }

    /// <summary>What players don't see is said in words: with the content under it, or alone when there is none.</summary>
    [Test]
    public void SaysWhyPlayersDoNotSeeIt()
    {
        using var harness = new PreviewHarness();
        Func<PlayerPreviewView, string?> off = _ => "It is off.";
        Func<PlayerPreviewView, string?> emptyInVietnamese = view => view.IsVietnamese ? "Nothing here." : null;
        var cut = harness.Context.Render<PlayerPreview>(p => p.Add(c => c.Id, "demo").Add(c => c.ChildContent, Content).Add(c => c.HiddenReason, off).Add(c => c.NothingReason, emptyInVietnamese));

        Assert.That(cut.Find("#demo-hidden").TextContent, Is.EqualTo("It is off."));
        Assert.That(cut.FindAll("#demo-view"), Has.Count.EqualTo(1));

        cut.Find("#demo-vi").Change(true);
        Assert.That(cut.Find("#demo-hidden").TextContent, Is.EqualTo("Nothing here."));
        Assert.That(cut.FindAll("#demo-view"), Is.Empty);
    }

    /// <summary>Everything can be reached with the keyboard, has a label and says what it does.</summary>
    [Test]
    public void ChoicesAreLabelledFields()
    {
        using var harness = new PreviewHarness();
        var cut = harness.Context.Render<PlayerPreview>(p => p.Add(c => c.Id, "demo").Add(c => c.ChildContent, Content));

        Assert.That(cut.FindAll("fieldset legend"), Has.Count.EqualTo(2));
        var choices = cut.FindAll("input[type=radio]");
        Assert.That(choices, Has.Count.EqualTo(4));
        Assert.That(choices.All(choice => choice.ParentElement!.TagName == "LABEL" && !string.IsNullOrWhiteSpace(choice.ParentElement.GetAttribute("title"))), Is.True);
        PreviewHarness.AssertHarmless(cut);
    }

    /// <summary>The field tells about every keystroke, and keeps the typed text until the person leaves it.</summary>
    [Test]
    public void LiveTextAreaTellsEveryKeystroke()
    {
        using var harness = new PreviewHarness();
        var told = new List<string?>();
        var cut = harness.Context.Render<LiveTextArea>(p => p.Add(c => c.Value, "a").Add(c => c.ValueChanged, (string? text) => told.Add(text)).AddUnmatched("id", "field"));

        cut.Find("#field").Input("a b ");
        cut.Render(p => p.Add(c => c.Value, "a b"));
        Assert.That(cut.Find("#field").GetAttribute("value"), Is.EqualTo("a b "), "A space at the end stays while typing.");

        cut.Find("#field").Change("a b ");
        cut.Render(p => p.Add(c => c.Value, "a b"));
        Assert.That(cut.Find("#field").GetAttribute("value"), Is.EqualTo("a b"));
        Assert.That(told, Is.EqualTo(new[] { "a b ", "a b " }));
    }
}
