// <copyright file="AdminPanelHardcodedTextGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.IO;

/// <summary>
/// The admin panel is in English and Vietnamese: no page or component may show English text which is written straight
/// into its Razor file or given straight to a toast or a status field (1.0.6). Text comes from the resources (with a
/// Vietnamese entry) or from a bilingual helper like <c>L("English", "Tiếng Việt")</c>.
/// </summary>
[TestFixture]
public class AdminPanelHardcodedTextGuardTests
{
    /// <summary>The folders whose Razor files make the admin panel.</summary>
    private static readonly string[] RazorFolders =
    [
        "server/src/Web/AdminPanel",
        "server/src/Web/Map/Components",
        "server/src/Web/Shared/Components",
    ];

    /// <summary>C# files outside the Razor files whose texts go straight to the admin panel's toasts.</summary>
    private static readonly string[] ServiceFolders =
    [
        "server/src/Web/AdminPanel/Services",
    ];

    /// <summary>No Razor file of the admin panel has hardcoded English text.</summary>
    [Test]
    public void AdminPanelRazorFilesHaveNoHardcodedEnglish()
    {
        var problems = new List<string>();
        var files = 0;
        foreach (var folder in RazorFolders)
        {
            foreach (var file in Directory.EnumerateFiles(FindRepositoryDirectory(folder), "*.razor", SearchOption.AllDirectories))
            {
                files++;
                problems.AddRange(HardcodedUiTextScanner.ScanRazor(File.ReadAllText(file)).Select(f => $"{Relative(file)}:{f}"));
                var codeBehind = file + ".cs";
                if (File.Exists(codeBehind))
                {
                    problems.AddRange(HardcodedUiTextScanner.ScanCSharp(File.ReadAllText(codeBehind)).Select(f => $"{Relative(codeBehind)}:{f}"));
                }
            }
        }

        foreach (var folder in ServiceFolders)
        {
            foreach (var file in Directory.EnumerateFiles(FindRepositoryDirectory(folder), "*.cs", SearchOption.AllDirectories))
            {
                problems.AddRange(HardcodedUiTextScanner.ScanCSharp(File.ReadAllText(file)).Select(f => $"{Relative(file)}:{f}"));
            }
        }

        Assert.That(files, Is.GreaterThan(150), "the admin panel's Razor files were not found");
        Assert.That(
            problems,
            Is.Empty,
            "English text written straight into the admin panel. Put it into Properties/Resources.resx with a Vietnamese entry in "
            + "Resources.vi.resx (or use the page's L(\"English\", \"Tiếng Việt\") helper). Technical words go into "
            + "HardcodedUiTextScanner.AllowedWords, sample values into AllowedTexts:\n" + string.Join('\n', problems));
    }

    /// <summary>Negative control: the guard finds English added to a real page, in text, attributes and code.</summary>
    [Test]
    public void GuardFindsAddedHardcodedEnglish()
    {
        var page = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/HostSettingsPage.razor"));
        Assert.That(HardcodedUiTextScanner.ScanRazor(page), Is.Empty, "the page itself is clean");

        var changed = page.Replace(
            "<div class=\"alert alert-warning\" id=\"host-settings-host-only\" role=\"alert\">@Resources.HostSettingsHostOnly</div>",
            "<div class=\"alert alert-warning\" id=\"host-settings-host-only\" role=\"alert\">@Resources.HostSettingsHostOnly</div>\n"
            + "<label class=\"form-label\" title=\"Brand new hint\">Brand new label</label>\n"
            + "<input placeholder=\"Type a name\" aria-label=\"@L(\"Name\", \"Tên\")\" />\n"
            + "@if (this._settings is null)\n{\n    <p>Nothing loaded yet.</p>\n}\n"
            + "<p>@(this._busy ? \"Saving all rows\" : \"Not saved\")</p>\n"
            + "<p>@(this._busy ? \"Đang lưu\" : \"Saving all rows\")</p>\n"
            + "<span>@L(\"Save all\", \"Save all\")</span>\n",
            StringComparison.Ordinal);
        Assert.That(changed, Is.Not.EqualTo(page));
        var findings = HardcodedUiTextScanner.ScanRazor(changed);
        Assert.That(
            findings.Select(f => f.Text),
            Is.EquivalentTo(new[] { "Brand new hint", "Brand new label", "Type a name", "Nothing loaded yet.", "Saving all rows", "Not saved", "Save all" }));
        Assert.That(
            findings.Select(f => f.Kind),
            Is.EquivalentTo(new[] { "attr:title", "text", "attr:placeholder", "text", "ternary", "ternary", "same-pair" }));

        var code = "class X { void A() { this.ToastService.ShowError(\"Something broke.\"); this._statusMessage = $\"Saved {n} rows.\"; "
            + "this._errors.Add(\"Bad port.\"); this._statusMessage = L(\"Saved.\", \"Đã lưu.\"); this.ToastService.ShowSuccess(Resources.Saved); "
            + "var label = T(\"Saved all rows.\", \"Saved all rows.\"); var same = T(\"OK\", \"OK\"); "
            + "if (status == \"open\") { } } }";
        Assert.That(
            HardcodedUiTextScanner.ScanCSharp(code).Select(f => f.Text),
            Is.EquivalentTo(new[] { "Something broke.", "Saved {n} rows.", "Bad port.", "Saved all rows." }));
    }

    /// <summary>Texts from resources, bilingual helpers, technical words and Vietnamese are not reported.</summary>
    [Test]
    public void GuardAcceptsLocalizedAndTechnicalText()
    {
        const string razor = """
            @page "/x"
            @using HNMO.Web.AdminPanel.Properties
            <PageTitle>HNMO: @Resources.HostSettingsPage</PageTitle>
            <h1 title="@L("Ports", "Cổng")">@Resources.HostSettingsPortsSection</h1>
            <label>STR</label><label>+Lv</label><span>VND</span><span>(Sydney)</span>
            <button title="English">EN</button><button title="Tiếng Việt">VI</button>
            <input placeholder="hnmo_world_2" />
            <span class="@(on ? "badge bg-success" : "badge bg-secondary")">@(on ? L("Turned on", "Đang bật") : "-")</span>
            <td>@(count > 0 ? $"{key} × {count}" : "-")</td>
            <span>@(ok ? "Đã lưu xong" : "Saved just now")</span>
            <span>@L("Web Push", "Thông báo đẩy (Web Push)") @L("OK", "OK")</span>
            @* A comment with English words. *@
            <!-- Another comment. -->
            @{ var text = "Not shown"; }
            @code {
                // The page doesn't say "Hello" here.
                private string _note = "internal";
            }
            """;
        Assert.That(HardcodedUiTextScanner.ScanRazor(razor), Is.Empty);
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(FindRepositoryDirectory("server"), path).Replace('\\', '/');

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    private static string FindRepositoryDirectory(string relativePath)
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "server", "src", "HNMO.sln")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(relativePath);
    }
}
