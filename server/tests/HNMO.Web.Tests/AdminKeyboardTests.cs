// <copyright file="AdminKeyboardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Runtime.CompilerServices;
using Bunit;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Verifies keyboard focus ring and modal Escape/focus-return behavior in the Admin Panel.</summary>
[TestFixture]
public class AdminKeyboardTests
{
    [Test]
    public void CommonCss_DefinesVisibleFocusRingForButtonsInputsAndLinks()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var css = File.ReadAllText(Path.Combine(serverRoot, "src", "Web", "Shared", "wwwroot", "css", "common.css"));
        Assert.That(css, Does.Contain(":is(a, button, .btn, input, select, textarea, summary, [tabindex]):focus-visible"));
        Assert.That(css, Does.Contain("outline: 2px solid"));
    }

    [Test]
    public async Task ModalStack_ClosesOnEscapeAndSavesAndRestoresOpenerFocus()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var modalService = new ModalService();
        ctx.Services.AddSingleton(modalService);

        var cut = ctx.Render<ModalStack>();
        modalService.Show<ModalMessage>("Test");
        cut.WaitForState(() => cut.FindAll(".modal[role='dialog']").Count == 1);

        var dialog = cut.Find(".modal[role='dialog']");
        await dialog.KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        cut.WaitForState(() => cut.FindAll(".modal[role='dialog']").Count == 0);

        Assert.That(ctx.JSInterop.Invocations.Any(i => i.Identifier == "saveOpener"), Is.True);
        Assert.That(ctx.JSInterop.Invocations.Any(i => i.Identifier == "restoreOpener"), Is.True);
    }

    [Test]
    public async Task TypeaheadInsideModal_EscapeClosesOnlyOpenList_NotDialog()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var modalService = new ModalService();
        ctx.Services.AddSingleton(modalService);

        var cut = ctx.Render<ModalStack>();
        var parameters = new ModalParameters();
        parameters.Add(nameof(Typeahead<string, string>.SearchMethod), (Func<string, System.Threading.CancellationToken, Task<IEnumerable<string>>>)((_, _) => Task.FromResult<IEnumerable<string>>(new[] { "Sword", "Shield" })));
        modalService.Show<Typeahead<string, string>>("Search", parameters);
        cut.WaitForState(() => cut.FindAll("input[type='search']").Count == 1);

        var searchInput = cut.Find("input[type='search']");
        await searchInput.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });
        cut.WaitForState(() => cut.FindAll(".typeahead-results").Count == 1);

        await searchInput.KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        cut.WaitForState(() => cut.FindAll(".typeahead-results").Count == 0);
        Assert.That(cut.FindAll(".modal[role='dialog']").Count, Is.EqualTo(1));

        await searchInput.KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        cut.WaitForState(() => cut.FindAll(".modal[role='dialog']").Count == 0);
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
