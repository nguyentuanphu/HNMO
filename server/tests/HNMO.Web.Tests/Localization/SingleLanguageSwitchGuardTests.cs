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

    /// <summary>
    /// <c>MapCards.razor</c> captures <see cref="System.Globalization.CultureInfo"/> solely to restore circuit culture
    /// during background <c>IObservableGameServer.PropertyChanged</c> callbacks; it is NOT a language switch.
    /// All other forbidden patterns remain enforced on it.
    /// </summary>
    private static readonly HashSet<string> AllowedCultureCallbackCaptureFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "server/src/Web/Map/Components/MapCards.razor",
    };

    private static readonly Regex SetLanguageRegex = new(
        @"\b(?:Set|Switch|Change|Select|Toggle)(?:Lang(?:uage)?|Culture|Locale)\s*\(",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CachedLanguageFieldRegex = new(
        @"\b(?:(?:private|internal|protected)\s+)?(?:readonly\s+)?(?:bool\??\s+_(?:is|use|show)?(?:vi|vietnamese|en|english)(?:mode|lang(?:uage)?)?|string\??\s+_(?:current|selected|active|ui)?(?:lang(?:uage)?|locale|culture)(?:code|name)?)\b\s*(?:=|;)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CachedCultureFieldRegex = new(
        @"\b(?:(?:private|internal|protected)\s+)?(?:readonly\s+)?CultureInfo\s+(?:_culture|_uiCulture)\b\s*(?:=|;)",
        RegexOptions.Compiled);

    private static readonly Regex LanguageGroupRegex = new(
        @"<(div|span|nav)\b[^>]*\baria-label\s*=\s*""(?:Language|Ngôn ngữ|Page language|@(?:this\.)?[LT]\(""Language""|@Resources\.Language)[^""]*""[^>]*>(?:(?!<\1\b|</\1>)[\s\S])*?</\1>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PairedLanguageButtonsRegex = new(
        @"<(div|span|nav)\b[^>]*>(?:(?!<\1\b|</\1>)[\s\S])*?(?:<(?:button|a)\b[^>]*>\s*(?:English|EN)\s*</(?:button|a)>(?:(?!<\1\b|</\1>)[\s\S])*?<(?:button|a)\b[^>]*>\s*(?:Tiếng Việt|VI|VN)\s*</(?:button|a)>|<(?:button|a)\b[^>]*>\s*(?:Tiếng Việt|VI|VN)\s*</(?:button|a)>(?:(?!<\1\b|</\1>)[\s\S])*?<(?:button|a)\b[^>]*>\s*(?:English|EN)\s*</(?:button|a)>)(?:(?!<\1\b|</\1>)[\s\S])*?</\1>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LanguageSelectRegex = new(
        @"<select\b[^>]*\baria-label\s*=\s*""[^""]*(?:Language|Ngôn ngữ)[^""]*""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CultureSelectorUsageRegex = new(
        @"<CultureSelector\b",
        RegexOptions.Compiled);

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

    /// <summary>Negative control: the guard catches setter variants, cached fields, button groups, reversed/VN/anchor pickers, selects, and CultureSelector usage.</summary>
    [Test]
    public void GuardDetectsForbiddenLanguageSwitchPatterns()
    {
        const string badRazor = """
            <div class="btn-group btn-group-sm" role="group" aria-label="@L("Language", "Ngôn ngữ")">
                <button type="button" @onclick="() => this.SetLanguage(false)">English</button>
                <button type="button" @onclick="() => this.SetLanguage(true)">Tiếng Việt</button>
            </div>
            """;
        Assert.That(Scan("Sample.razor", badRazor), Has.Some.Contains("language setter").And.Some.Contains("language button group"));

        const string badVariantsRazor = """
            <span aria-label="Page language"><a href="?lang=vi">VN</a><a href="?lang=en">EN</a></span>
            <nav><button>VI</button><button>EN</button></nav>
            <div class="btn-group"><button>English</button><button>Tiếng Việt</button></div>
            <div aria-label="@T("Language", "Ngôn ngữ")"></div>
            <div aria-label="@Resources.Language"></div>
            <select aria-label="Language"><option>EN</option></select>
            <CultureSelector />
            """;
        Assert.That(Scan("Variants.razor", badVariantsRazor), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<span aria-label=\"Page language\">x</span>"), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<div aria-label=\"@T(\"Language\", \"Ngôn ngữ\")\">x</div>"), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<div aria-label=\"@Resources.Language\">x</div>"), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<nav><button>VI</button><button>EN</button></nav>"), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<span><a href=\"#\">EN</a><a href=\"#\">VN</a></span>"), Has.Some.Contains("language button group"));
        Assert.That(Scan("Variants.razor", "<select aria-label=\"Language\"><option>EN</option></select>"), Has.Some.Contains("language select"));
        Assert.That(Scan("Variants.razor", "<CultureSelector />"), Has.Some.Contains("CultureSelector"));

        foreach (var badCode in new[]
        {
            "class X { private bool _isVi; }",
            "class X { internal bool _isVietnamese = false; }",
            "class X { protected bool _vi; }",
            "class X { string _lang = \"en\"; }",
            "class X { private readonly string _language = \"en\"; }",
            "class X { private string _locale = \"vi\"; }",
            "class X { private CultureInfo _culture = CultureInfo.InvariantCulture; }",
            "class X { private bool _isEnglish; }",
            "class X { private bool _isEn = true; }",
            "class X { private bool _useVi; }",
            "class X { private bool? _useVietnamese; }",
            "class X { private bool _viMode; }",
            "class X { private string _currentLang = \"en\"; }",
            "class X { private string? _selectedLanguage; }",
            "class X { private string _langCode = \"vi\"; }",
            "class X { private void SetCulture(string l) {} }",
            "class X { private void ToggleLanguage() {} }",
            "class X { private void SwitchLanguage(string l) {} }",
            "class X { private void ChangeLanguage(bool vi) {} }",
            "class X { private void SelectLanguage(string l) {} }",
            "class X { private void SetLang(string l) {} }",
        })
        {
            Assert.That(Scan("Sample.razor.cs", badCode), Is.Not.Empty, $"Expected guard to catch: {badCode}");
        }
    }

    /// <summary>Positive control: bilingual player-content data fields, nested unrelated controls, and live CurrentUICulture helpers are allowed.</summary>
    [Test]
    public void GuardAllowsBilingualDataFieldsAndLiveCultureHelper()
    {
        const string goodRazor = """
            <div>
                <label>Name (Vietnamese)</label>
                <input placeholder="Tiếng Việt" />
                <div class="btn-group" role="group" aria-label="Actions">
                    <button type="button">Save</button>
                    <button type="button">Cancel</button>
                </div>
                <select aria-label="Alert delivery">
                    <option value="both">English + Vietnamese</option>
                    <option value="en">English</option>
                    <option value="vi">Tiếng Việt</option>
                </select>
            </div>
            <div><button type="button">EN</button></div>
            <div><button type="button">VI</button></div>
            """;
        const string goodCodeBehind = """
            public partial class SamplePage
            {
                private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
                private bool _enabled;
                private bool _visible = true;
                private string _languageFilterText = string.Empty;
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
            findings.Add($"{relativePath}: defines or calls a language setter (Set/Switch/Change/Select/Toggle + Lang/Language/Culture/Locale)");
        }

        if (CachedLanguageFieldRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: caches a language field (like _isVi, _isEnglish, _useVi, _viMode, _lang, _currentLang, _selectedLanguage or _locale)");
        }

        if (!AllowedCultureCallbackCaptureFiles.Contains(relativePath) && CachedCultureFieldRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: caches a CultureInfo field (_culture / _uiCulture)");
        }

        if (LanguageGroupRegex.IsMatch(content) || PairedLanguageButtonsRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: renders a page-level language button group");
        }

        if (LanguageSelectRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: renders a page-level language select");
        }

        if (CultureSelectorUsageRegex.IsMatch(content))
        {
            findings.Add($"{relativePath}: renders legacy CultureSelector component");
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
