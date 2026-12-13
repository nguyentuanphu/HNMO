// <copyright file="NoGitHubLinksGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// K5 guard: ensures no user-visible or shipped surface (web client, control page, tray, admin Razor/resx,
/// PlayerMessage resx, desktop UI strings, start-script messages, docs shipped in packages, player announcements)
/// contains GitHub links. Includes a narrow allow list where every entry must match, plus negative controls.
/// </summary>
[TestFixture]
public partial class NoGitHubLinksGuardTests
{
    private static readonly Regex ForbiddenHostRegex = CreateForbiddenHostRegex();

    private static readonly string[] ScannedExtensions =
    [
        ".bat", ".command", ".cpp", ".cs", ".cshtml", ".css", ".h", ".hpp",
        ".html", ".js", ".json", ".jsx", ".md", ".ps1", ".razor", ".rc",
        ".rcss", ".resx", ".rml", ".sh", ".ts", ".tsx", ".txt", ".vbs",
    ];

    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "dependencies", "ThirdParty",
    };

    private static readonly AllowEntry[] NarrowAllowList =
    [
        new("client/web/public/fonts/DejaVuSans-LICENSE", "https://dejavu-fonts.github.io/"),
        new("client/web/public/vendor/three/examples/jsm/loaders/KTX2Loader.js", "https://github.com/mrdoob/three.js/pull/22928"),
        new("client/web/public/vendor/three/examples/jsm/utils/WorkerPool.js", "https://github.com/deepkolos"),
        new("client/src/bin/fonts/DejaVuSans-LICENSE", "https://dejavu-fonts.github.io/"),
        new("client/src/bin/fonts/LiberationSans-LICENSE", "https://github.com/liberationfonts"),
        new("client/src/bin/fonts/NotoSansJP-NOTICE", "https://github.com/notofonts/noto-cjk/"),
        new("client/src/source/Core/Color/OklchMix.cpp", "https://bottosson.github.io/posts/oklab/"),
        new("server/src/Web/Map/wwwroot/js/Stats.js", "http://github.com/mrdoob/stats.js"),
        new("server/src/Web/Shared/wwwroot/css/bootstrap.min.css", "https://github.com/twbs/bootstrap/blob/main/LICENSE"),
    ];

    /// <summary>Scans every user-visible and shipped surface for GitHub links.</summary>
    [Test]
    public void NoGitHubLinksInUserVisibleOrShippedSurfaces()
    {
        var repoRoot = FindRepoRoot();
        var files = CollectSurfaceFiles(repoRoot);
        Assert.That(files, Is.Not.Empty, "Surface file collection must find files.");

        var matchCounts = new int[NarrowAllowList.Length];
        var violations = new List<string>();

        foreach (var fullPath in files)
        {
            var relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
            var lines = File.ReadAllLines(fullPath);
            violations.AddRange(ScanLines(relPath, lines, NarrowAllowList, matchCounts));
        }

        var unused = FindUnusedAllowEntries(NarrowAllowList, matchCounts);
        Assert.Multiple(() =>
        {
            Assert.That(violations, Is.Empty, "Unexpected GitHub links found:\n" + string.Join('\n', violations));
            Assert.That(unused, Is.Empty, "Allow-list entries matched nothing (remove stale entries):\n" + string.Join('\n', unused));
        });
    }

    /// <summary>Negative control: an unallowlisted GitHub link must be reported as a violation.</summary>
    [Test]
    public void ScanFailsOnUnexpectedGitHubLink_NegativeControl()
    {
        var counts = new int[NarrowAllowList.Length];
        var lines = new[]
        {
            "normal line",
            "visit https://github.com/example/repo for help",
            "docs at https://example.github.io/page",
            "raw at https://raw.githubusercontent.com/a/b/c",
        };

        var violations = ScanLines("client/web/src/fake.ts", lines, NarrowAllowList, counts);
        Assert.That(violations, Has.Count.EqualTo(3));
    }

    /// <summary>Negative control: an allow-list entry that matches nothing must be reported.</summary>
    [Test]
    public void ScanFailsWhenAllowListEntryMatchesNothing_NegativeControl()
    {
        var entries = new AllowEntry[] { new("client/web/src/nonexistent.ts", "https://github.com/missing") };
        var counts = new int[entries.Length];
        var unused = FindUnusedAllowEntries(entries, counts);
        Assert.That(unused, Has.Count.EqualTo(1));
    }

    /// <summary>Negative control: a missing surface folder must fail instead of being silently skipped.</summary>
    [Test]
    public void ScanFailsWhenSurfaceDirectoryIsMissing_NegativeControl()
    {
        var repoRoot = FindRepoRoot();
        Assert.Throws<DirectoryNotFoundException>(() => CollectDirectoryFiles(Path.Combine(repoRoot, "does-not-exist-k5-surface"), includeLicenseAndNoticeFiles: false));
    }

    private static List<string> ScanLines(string relPath, IReadOnlyList<string> lines, IReadOnlyList<AllowEntry> allowList, int[] matchCounts)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!ForbiddenHostRegex.IsMatch(line))
            {
                continue;
            }

            var allowed = false;
            for (var j = 0; j < allowList.Count; j++)
            {
                var entry = allowList[j];
                if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && line.Contains(entry.RequiredSubstring, StringComparison.OrdinalIgnoreCase))
                {
                    matchCounts[j]++;
                    allowed = true;
                    break;
                }
            }

            if (!allowed)
            {
                violations.Add($"{relPath}:{i + 1}: {line.Trim()}");
            }
        }

        return violations;
    }

    private static List<string> FindUnusedAllowEntries(IReadOnlyList<AllowEntry> allowList, IReadOnlyList<int> matchCounts)
    {
        var unused = new List<string>();
        for (var i = 0; i < allowList.Count; i++)
        {
            if (matchCounts[i] == 0)
            {
                unused.Add($"{allowList[i].RelativePath} ({allowList[i].RequiredSubstring})");
            }
        }

        return unused;
    }

    private static List<string> CollectSurfaceFiles(string repoRoot)
    {
        var results = new List<string>();

        void AddFileIfExists(string relPath)
        {
            var full = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                throw new FileNotFoundException($"Expected K5 surface file is missing: {relPath}", full);
            }

            results.Add(full);
        }

        void AddDirectory(string relDir, bool includeLicenseAndNoticeFiles = false)
        {
            var root = Path.Combine(repoRoot, relDir.Replace('/', Path.DirectorySeparatorChar));
            results.AddRange(CollectDirectoryFiles(root, includeLicenseAndNoticeFiles));
        }

        // Web client, control page, tray, start scripts, docs shipped in packages & docs site config
        AddDirectory("client/web/src");
        AddDirectory("client/web/public", includeLicenseAndNoticeFiles: true);
        AddDirectory("client/web/bridge");
        AddDirectory("client/web/tray");
        AddDirectory("client/web/tools/hnmo");
        AddFileIfExists("server/docs-website/docusaurus.config.js");

        // Admin Razor/resx, PlayerMessage resx, player announcements
        AddDirectory("server/src/Web/AdminPanel");
        AddDirectory("server/src/Web/Shared");
        AddDirectory("server/src/Web/Map");
        AddDirectory("server/src/Web/ItemEditor");
        AddDirectory("server/src/GameLogic");
        AddDirectory("server/src/PlugIns");
        AddDirectory("server/src/Startup");

        // Desktop UI strings and shipped font notices
        AddDirectory("client/src/source");
        AddDirectory("client/src/bin", includeLicenseAndNoticeFiles: true);

        return results;
    }

    private static List<string> CollectDirectoryFiles(string root, bool includeLicenseAndNoticeFiles)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Expected K5 surface folder is missing: {root}");
        }

        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (!ExcludedDirectoryNames.Contains(name))
                {
                    stack.Push(sub);
                }
            }

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(fileName);
                var isScannedExt = ScannedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
                var isLicenseOrNotice = includeLicenseAndNoticeFiles
                    && (fileName.Contains("LICENSE", StringComparison.OrdinalIgnoreCase)
                        || fileName.Contains("NOTICE", StringComparison.OrdinalIgnoreCase));
                if (isScannedExt || isLicenseOrNotice)
                {
                    results.Add(file);
                }
            }
        }

        return results;
    }

    private static string FindRepoRoot()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "HNMO.sln")))
        {
            folder = folder.Parent;
        }

        return folder?.Parent?.FullName ?? throw new InvalidOperationException("The repository root wasn't found.");
    }

    [GeneratedRegex(@"github\.com|github\.io|githubusercontent\.com", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateForbiddenHostRegex();

    private sealed record AllowEntry(string RelativePath, string RequiredSubstring);
}
