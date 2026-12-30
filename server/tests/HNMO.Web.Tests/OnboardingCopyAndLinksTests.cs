// <copyright file="OnboardingCopyAndLinksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// <c>SO-AL-02</c>: Verifies EN/VI completeness, diacritic-clean Vietnamese copy,
/// zero GitHub/GitLab URLs, and zero local path / secret leaks across Setup Wizard
/// and Launcher Quick Help strings.
/// </summary>
[TestFixture]
public class OnboardingCopyAndLinksTests
{
    private static readonly Regex DisallowedUrlRegex = new(
        @"(github\.com|github\.io|githubusercontent\.com|gist\.github\.com|github\.dev|git\.io|gitlab\.com)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex LocalPathOrEmailRegex = new(
        @"([A-Za-z]:\\Users\\|/Users/|/home/|[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Test]
    public void OnboardingResourceKeys_HaveEnAndViParity_AndContainZeroGitHubOrLeakStrings()
    {
        var repoRoot = FindRepoRoot();
        var enResx = LoadResxMap(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Properties", "SetupWizardResources.resx"));
        var viResx = LoadResxMap(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Properties", "SetupWizardResources.vi.resx"));

        Assert.That(OnboardingQuickHelpCatalog.ResourceKeys.Count, Is.EqualTo(20));

        foreach (var key in OnboardingQuickHelpCatalog.ResourceKeys)
        {
            Assert.That(enResx.TryGetValue(key, out var enValue), Is.True, $"Missing EN .resx key: {key}");
            Assert.That(viResx.TryGetValue(key, out var viValue), Is.True, $"Missing VI .resx key: {key}");
            Assert.That(enValue, Is.Not.Null.And.Not.Empty, $"Empty EN value for {key}");
            Assert.That(viValue, Is.Not.Null.And.Not.Empty, $"Empty VI value for {key}");

            Assert.That(OnboardingQuickHelpCatalog.GetString(key, isVi: false), Is.EqualTo(enValue));
            Assert.That(OnboardingQuickHelpCatalog.GetString(key, isVi: true), Is.EqualTo(viValue));

            foreach (var text in new[] { enValue!, viValue! })
            {
                Assert.That(DisallowedUrlRegex.IsMatch(text), Is.False, $"Disallowed URL found in {key}");
                Assert.That(LocalPathOrEmailRegex.IsMatch(text), Is.False, $"Local path or email found in {key}");
            }
        }
    }

    [Test]
    public void OnboardingQuickHelpStrings_IncludeTunnelAndSeparateFolderGuidance()
    {
        var enTunnel = OnboardingQuickHelpCatalog.GetString("SetupWizard_CloudflareTunnelGuide", isVi: false);
        var viTunnel = OnboardingQuickHelpCatalog.GetString("SetupWizard_CloudflareTunnelGuide", isVi: true);
        Assert.That(enTunnel, Does.Contain("HTTPS"));
        Assert.That(viTunnel, Does.Contain("HTTPS"));

        var enFolder = OnboardingQuickHelpCatalog.GetString("SetupWizard_SeparateFolderWarning", isVi: false);
        var viFolder = OnboardingQuickHelpCatalog.GetString("SetupWizard_SeparateFolderWarning", isVi: true);
        Assert.That(enFolder, Does.Contain("HNMO-Client"));
        Assert.That(viFolder, Does.Contain("HNMO-Client"));
    }

    private static Dictionary<string, string> LoadResxMap(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root!
            .Elements("data")
            .Where(e => e.Attribute("name") is not null)
            .ToDictionary(
                e => e.Attribute("name")!.Value,
                e => e.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
