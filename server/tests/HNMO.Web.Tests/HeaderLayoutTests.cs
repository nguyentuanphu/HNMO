// <copyright file="HeaderLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// The header and the breadcrumb fit every width (review of #506 Phase 2): below 1440 px the search box takes its own
/// row, it can shrink to nothing instead of pushing over the EN/VI buttons, its Ctrl+K hint is hidden on phones, and on
/// phones the breadcrumb takes a full row instead of a one-word column. The browser check is in the e2e test and the
/// screenshots; these keep the rules from being lost.
/// </summary>
[TestFixture]
public sealed class HeaderLayoutTests
{
    private const string LayoutFolder = "server/src/Web/AdminPanel/Components/Layout/";

    /// <summary>The search may shrink, and below 1440 px it moves to its own header row.</summary>
    [Test]
    public void SearchShrinksAndWrapsBelow1440()
    {
        var layout = Read("MainLayout.razor.css");
        Assert.That(Block(layout, ".header-search {"), Does.Contain("min-width: 0;"));
        var narrow = Media(layout, "@media (min-width: 768px) and (max-width: 1439.98px)");
        Assert.That(narrow, Does.Contain("flex-wrap: wrap;"));
        Assert.That(narrow, Does.Contain("flex-basis: 100%;"));

        var search = Read("ConfigurationSearch.razor.css");
        Assert.That(Block(search, ".configuration-search {"), Does.Contain("min-width: 0;").And.Not.Contain("16rem"));
    }

    /// <summary>The Ctrl+K hint is hidden by default and shown from 768 px up only.</summary>
    [Test]
    public void CtrlKHintIsHiddenOnPhones()
    {
        var markup = Read("ConfigurationSearch.razor");
        Assert.That(markup, Does.Match(@"class=""[^""]*d-none[^""]*configuration-search__hint""[^>]*>Ctrl\+K<"));
        Assert.That(Media(Read("ConfigurationSearch.razor.css"), "@media (min-width: 768px)"), Does.Contain(".configuration-search__hint"));
    }

    /// <summary>On phones the breadcrumb takes its own full row.</summary>
    [Test]
    public void PhoneBreadcrumbTakesAFullRow()
    {
        Assert.That(Read("MainLayout.razor"), Does.Contain("class=\"breadcrumb-main "));
        var phone = Media(Read("MainLayout.razor.css"), "@media (max-width: 767.98px)");
        Assert.That(Block(phone, ".breadcrumb-bar ::deep .breadcrumb-nav {"), Does.Contain("flex: 1 1 100%;"));
        Assert.That(Block(phone, ".breadcrumb-main {"), Does.Contain("min-width: 0;"));
    }

    private static string Read(string name) => File.ReadAllText(FindRepositoryFile(LayoutFolder + name)).ReplaceLineEndings("\n");

    /// <summary>The text of a rule from its selector line to its closing brace.</summary>
    private static string Block(string css, string start)
    {
        var at = css.IndexOf(start, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), start);
        return css[at..css.IndexOf('}', at)];
    }

    /// <summary>The text of a media block (balanced braces).</summary>
    private static string Media(string css, string start)
    {
        var at = css.IndexOf(start + " {", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), start);
        var depth = 0;
        for (var i = css.IndexOf('{', at); i < css.Length; i++)
        {
            depth += css[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return css[at..i];
            }
        }

        return css[at..];
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }
}
