// <copyright file="SingleLanguageSwitchGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// Guard test ensuring there is only a single global EN/VI language switch (<c>LanguageSwitch.razor</c>)
/// across all Razor pages and components under <c>server/src/Web</c> (i334).
/// </summary>
[TestFixture]
public sealed class SingleLanguageSwitchGuardTests
{
    private static readonly HashSet<string> AllowedGlobalSwitchFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "server/src/Web/AdminPanel/Components/Layout/LanguageSwitch.razor",
    };

    private static readonly Regex SetLanguageRegex = new(
        @"\bSetLanguage\s*\(",
        RegexOptions.Compiled);

    private static readonly Regex CachedLanguageFieldRegex = new(
        @"\bprivate\s+(?:readonly\s+)?(?:bool\s+_isVi|string\s+_lang)\b",
        RegexOptions.Compiled);

    private static readonly Regex LanguageGroupRegex = new(
        @"<div\b[^>]*role\s*=\s*""group""[^>]*aria-label\s*=\s*""(?:Language|Ngôn ngữ|@L\(""Language""|@this\.L\(""Language"")[^""]*""[^>]*>[\s\S]*?</div>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PairedLanguageButtonsRegex = new(
        @"<div\b[^>]*role\s*=\s*""group""[^>]*>[\s\S]*?(?:>\s*English\s*</button>[\s\S]*?>\s*Tiếng Việt\s*</button>|>\s*EN\s*</button>[\s\S]*?>\s*VI\s*</button>)[\s\S]*?</div>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Verifies no Razor page or component outside <c>LanguageSwitch.razor</c> defines its own language switch or cached culture field.</summary>
    [Test]
    public void OnlyGlobalLanguageSwitchExistsInWebRazorFiles()
    {
        var root = FindWebDirectory();
        var repoRoot = Directory.GetParent(Directory.GetParent(Directory.GetParent(root)!.FullName)!.FullName)!.FullName;
        var findings = new List<string>();
        var scanned = 0;

        foreach (var file in Directory.EnumerateFiles(root, "*.razor", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.razor.cs", SearchOption.AllDirectories)))
        {
            scanned++;
            var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (AllowedGlobalSwitchFiles.Contains(rel))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            findings.AddRange(Scan(rel, content));
        }

        Assert.That(scanned, Is.GreaterThan(150), "expected to scan all Razor files and code-behinds under server/src/Web");
        Assert.That(findings, Is.Empty, "Found forbidden page-level language switch or cached language field:\n" + string.Join('\n', findings));
    }

    /// <summary>Negative control: the guard catches SetLanguage, cached _isVi/_lang fields, and paired EN/VI button groups.</summary>
    [Test]
    public void GuardDetectsForbiddenLanguageSwitchPatterns()
    {
        const string badRazor = """
            <div class="btn-group btn-group-sm" role="group" aria-label="@L("Language", "Ngôn ngữ")">
                <button type="button" @onclick="() => this.SetLanguage(false)">English</button>
                <button type="button" @onclick="() => this.SetLanguage(true)">Tiếng Việt</button>
            </div>
            """;
        const string badCodeBehind = """
            public partial class SamplePage
            {
                private bool _isVi;
                private string _lang = "en";
                private void SetLanguage(bool vi) => this._isVi = vi;
            }
            """;

        var razorFindings = Scan("Sample.razor", badRazor);
        Assert.That(razorFindings, Has.Some.Contains("SetLanguage("));
        Assert.That(razorFindings, Has.Some.Contains("language button group"));

        var csFindings = Scan("Sample.razor.cs", badCodeBehind);
        Assert.That(csFindings, Has.Some.Contains("SetLanguage("));
        Assert.That(csFindings, Has.Some.Contains("cached language field"));
    }

    /// <summary>Positive control: bilingual player-content data fields and live CurrentUICulture helpers are allowed.</summary>
    [Test]
    public void GuardAllowsBilingualDataFieldsAndLiveCultureHelper()
    {
        const string goodRazor = """
            <label>Name (Vietnamese)</label>
            <input placeholder="Tiếng Việt" />
            <div class="btn-group" role="group" aria-label="Actions">
                <button type="button">Save</button>
                <button type="button">Cancel</button>
            </div>
            """;
        const string goodCodeBehind = """
            public partial class SamplePage
            {
                private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
                private string L(string en, string vi) => IsVi ? vi : en;
            }
            """;

        Assert.That(Scan("Sample.razor", goodRazor), Is.Empty);
        Assert.That(Scan("Sample.razor.cs", goodCodeBehind), Is.Empty);
    }

    private static List<string> Scan(string relativePath, string content)
    {
        var findings = new List<string>();
        if (SetLanguageRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: defines or calls SetLanguage(");
        }

        if (CachedLanguageFieldRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: caches a mutable or readonly cached language field (_isVi / _lang)");
        }

        if (LanguageGroupRegex.IsMatch(content) || PairedLanguageButtonsRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: renders a page-level language button group");
        }

        return findings;
    }

    private static string FindWebDirectory()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "Web");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(dir.FullName, "server", "src", "HNMO.sln")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("server/src/Web");
    }
}
