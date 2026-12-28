// <copyright file="LocaleKeyCoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

/// <summary>
/// Guards against adding new English localization keys in the desktop game, launcher, or AdminPanel
/// without adding them to the other language files (baseline-guarded for pre-existing legacy gaps).
/// </summary>
[TestFixture]
public sealed class LocaleKeyCoverageTests
{
    private static readonly IReadOnlyDictionary<string, int> DesktopMissingBaselines = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Game.de.resx"] = 214,
        ["Game.es.resx"] = 258,
        ["Game.id.resx"] = 259,
        ["Game.ja.resx"] = 716,
        ["Game.pl.resx"] = 127,
        ["Game.pt.resx"] = 258,
        ["Game.ru.resx"] = 259,
        ["Game.tl.resx"] = 259,
        ["Game.uk.resx"] = 259,
        ["Game.vi.resx"] = 1142,
        ["Game.zh-CN.resx"] = 2890,
        ["Game.zh-TW.resx"] = 259,
        ["Dialog.de.resx"] = 0,
        ["Dialog.es.resx"] = 1,
        ["Dialog.pl.resx"] = 0,
        ["Dialog.pt.resx"] = 1,
        ["Dialog.vi.resx"] = 0,
        ["Editor.de.resx"] = 212,
        ["Editor.es.resx"] = 1821,
        ["Editor.id.resx"] = 1821,
        ["Editor.pl.resx"] = 574,
        ["Editor.pt.resx"] = 1821,
        ["Editor.ru.resx"] = 1821,
        ["Editor.tl.resx"] = 1821,
        ["Editor.uk.resx"] = 1821,
        ["Editor.vi.resx"] = 0,
        ["Editor.zh-TW.resx"] = 1821,
        ["Metadata.de.resx"] = 0,
        ["Metadata.es.resx"] = 0,
        ["Metadata.id.resx"] = 0,
        ["Metadata.pl.resx"] = 0,
        ["Metadata.pt.resx"] = 0,
        ["Metadata.ru.resx"] = 0,
        ["Metadata.tl.resx"] = 0,
        ["Metadata.uk.resx"] = 0,
        ["Metadata.vi.resx"] = 0,
        ["Metadata.zh-TW.resx"] = 0,
    };

    private static readonly IReadOnlyDictionary<string, int> AdminPanelMissingBaselines = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Resources.de.resx"] = 1263,
        ["Resources.pt-BR.resx"] = 1292,
        ["Resources.vi.resx"] = 0,
        ["Resources.zh-CN.resx"] = 1227,
    };

    /// <summary>
    /// Verifies that no new English keys in <c>client/src/Localization/*.en.resx</c> are missing from other languages.
    /// </summary>
    [Test]
    public void DesktopLocalization_NoNewMissingKeysComparedToEnglish()
    {
        var root = FindRepoRoot();
        var dir = Path.Combine(root, "client", "src", "Localization");
        var failures = new List<string>();

        foreach (var group in new[] { "Game", "Dialog", "Editor", "Metadata" })
        {
            var enPath = Path.Combine(dir, $"{group}.en.resx");
            var enKeys = ReadResxKeys(enPath);
            foreach (var file in Directory.GetFiles(dir, $"{group}.*.resx"))
            {
                var name = Path.GetFileName(file);
                if (name.Equals($"{group}.en.resx", StringComparison.Ordinal))
                {
                    continue;
                }

                var keys = ReadResxKeys(file);
                var missingCount = enKeys.Count(k => !keys.Contains(k));
                var baseline = DesktopMissingBaselines.TryGetValue(name, out var b) ? b : 0;
                if (missingCount > baseline)
                {
                    failures.Add($"{name}: {missingCount} missing keys (baseline {baseline})");
                }
            }
        }

        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Verifies that no new English keys in <c>AdminPanel/Properties/Resources.resx</c> are missing from other languages.
    /// </summary>
    [Test]
    public void AdminPanelLocalization_NoNewMissingKeysComparedToEnglish()
    {
        var root = FindRepoRoot();
        var dir = Path.Combine(root, "server", "src", "Web", "AdminPanel", "Properties");
        var enKeys = ReadResxKeys(Path.Combine(dir, "Resources.resx"));
        var failures = new List<string>();

        foreach (var file in Directory.GetFiles(dir, "Resources.*.resx"))
        {
            var name = Path.GetFileName(file);
            var keys = ReadResxKeys(file);
            var missingCount = enKeys.Count(k => !keys.Contains(k));
            var baseline = AdminPanelMissingBaselines.TryGetValue(name, out var b) ? b : 0;
            if (missingCount > baseline)
            {
                failures.Add($"{name}: {missingCount} missing keys (baseline {baseline})");
            }
        }

        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Verifies that every entry in the Windows and macOS launcher <c>LauncherLocalization.cs</c> tables has both EN and VI text.
    /// </summary>
    [Test]
    public void LauncherLocalization_AllEntriesHaveEnglishAndVietnamese()
    {
        var root = FindRepoRoot();
        var files = new[]
        {
            Path.Combine(root, "server", "src", "ClientLauncher", "LauncherLocalization.cs"),
            Path.Combine(root, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"),
        };

        var entryRegex = new Regex(@"\[\s*""([^""]+)""\s*\]\s*=\s*\(\s*""([^""]*)""\s*,\s*""([^""]*)""\s*\)", RegexOptions.Compiled);
        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            var matches = entryRegex.Matches(content);
            Assert.That(matches.Count, Is.GreaterThan(10), $"Expected localization entries in {Path.GetFileName(file)}");
            foreach (Match m in matches)
            {
                Assert.That(m.Groups[2].Value, Is.Not.Empty, $"{Path.GetFileName(file)} key '{m.Groups[1].Value}' has empty EN");
                Assert.That(m.Groups[3].Value, Is.Not.Empty, $"{Path.GetFileName(file)} key '{m.Groups[1].Value}' has empty VI");
            }
        }
    }

    private static HashSet<string> ReadResxKeys(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root?
            .Elements("data")
            .Select(e => (string?)e.Attribute("name"))
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal) ?? [];
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "client")) && Directory.Exists(Path.Combine(dir.FullName, "server")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repository root.");
    }
}
