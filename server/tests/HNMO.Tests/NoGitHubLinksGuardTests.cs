// <copyright file="NoGitHubLinksGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;

/// <summary>
/// K5 guard: ensures no user-visible or shipped surface (web client, control page, tray, desktop launcher,
/// docs website, admin Razor/resx, PlayerMessage resx, desktop UI strings, start-script messages, shipped docs/assets)
/// contains GitHub links. Uses <c>git ls-files</c> to scan all tracked text files (no fixed folder or extension list),
/// with narrow documented exceptions for structural XML/JSON schema URIs, non-shipped dev/log folders, and transitional links.
/// </summary>
[TestFixture]
public partial class NoGitHubLinksGuardTests
{
    private const string GitHubHostCom = "github" + ".com";
    private const string GitHubHostIo = "github" + ".io";
    private const string GitHubHostUserContent = "githubusercontent" + ".com";
    private const string ForbiddenHostPattern = "github" + @"\.com|" + "github" + @"\.io|" + "githubusercontent" + @"\.com";
    private static readonly string RepoSlug = string.Concat("nguyen", "tuan", "phu/HNMO");
    private static readonly Regex CandidateUrlRegex = new(
        $@"https?://(?:<user>\.{Regex.Escape(GitHubHostIo)}(?:/HNMO/)?|(?:[\w.-]+\.)?(?:{ForbiddenHostPattern})(?:/[^\s<>)\]" + @"""'`]*)?)|(?:[\w.-]+\.)?(?:{ForbiddenHostPattern})(?:/[^\s<>)\]" + @"""'`]*)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly HashSet<string> TextLikeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".sln", ".slnx", ".props", ".targets", ".config", ".json", ".jsonc",
        ".js", ".mjs", ".cjs", ".ts", ".mts", ".cts", ".jsx", ".tsx", ".css", ".scss", ".html", ".htm",
        ".xml", ".xaml", ".axaml", ".resx", ".razor", ".md", ".mdx", ".txt", ".log", ".yml", ".yaml",
        ".ps1", ".psm1", ".sh", ".bash", ".cmd", ".bat", ".py", ".cpp", ".c", ".cc", ".h", ".hpp",
        ".kt", ".kts", ".java", ".gradle", ".gitignore", ".gitattributes", ".editorconfig", ".manifest",
        ".svg", ".csv", ".ini", ".toml", ".rml", ".rcss", ".cmake", ".sql", ".env",
    };

    private static readonly Regex ForbiddenHostRegex = CreateForbiddenHostRegex();
    private static readonly Regex AvaloniaXmlNamespaceRegex = new(
        @"xmlns(?::[A-Za-z0-9_-]+)?\s*=\s*""https://" + GitHubHostCom + @"/avaloniaui[^""]*""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ConnectionSettingsNamespaceRegex = new(
        $@"xmlns\s*=\s*""https://{Regex.Escape(GitHubHostCom)}/{Regex.Escape(RepoSlug)}/ConnectionSettings""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex JsonSchemaUriRegex = new(
        $@"""\$schema""\s*:\s*""https://raw\.{Regex.Escape(GitHubHostUserContent)}/[^""]+""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".bmp", ".tga",
        ".ozj", ".ozt", ".ozb", ".ozg", ".ozd", ".bmd", ".att",
        ".obj", ".mp3", ".wav", ".ogg", ".opus", ".otf", ".ttf", ".swf",
        ".psd", ".lib", ".dll", ".exe", ".pdb", ".pak", ".hpk", ".zip",
        ".tar", ".gz", ".pdf", ".woff2", ".ktx2", ".csr", ".tsbuildinfo",
        ".wasm", ".node", ".so", ".dylib", ".a", ".o", ".class", ".jar",
        ".dex", ".apk", ".aab",
    };

    private static readonly HashSet<string> ExcludedDirectoryNamesFallback = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "dependencies", "ThirdParty",
    };

    private static readonly HashSet<string> StructuralFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".gitignore", ".gitmodules", "package-lock.json",
    };

    private static readonly string[] NonShippedDevPrefixes =
    [
        ".agents/",
        ".github/",
        "client/.github/",
        "client/docs/",
        "client/scripts/",
        "client/tests/",
        "docs/audit/",
        "docs/reference/qa-logs/",
        "docs/reference/qa-reports/",
        "server/docs/",
        "server/deploy/",
        "server/tests/HNMO.Measurements/",
    ];

    private static readonly HashSet<string> NonShippedDevExactFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "client/CMakeLists.txt",
        "client/src/CMakeLists.txt",
        "client/CHANGELOG.md",
        "client/README.md",
        "client/tools/build-macos-x64-libs.sh",
        "docs/feature-audit-2026-11-20.md",
        "docs/feature-audit-shops-events-2026-11-20.md",
    };

    private static readonly AllowEntry[] NarrowAllowList =
    [
        new("client/web/public/fonts/DejaVuSans-LICENSE", $"https://dejavu-fonts.{GitHubHostIo}/"),
        new("client/web/public/fonts/NotoSerif-LICENSE", $"https://{GitHubHostCom}/notofonts/latin-greek-cyrillic"),
        new("client/web/public/fonts/BeVietnamPro-LICENSE", $"https://{GitHubHostCom}/bettergui/BeVietnamPro"),
        new("client/web/public/vendor/three/examples/jsm/loaders/KTX2Loader.js", $"https://{GitHubHostCom}/mrdoob/three.js/pull/22928"),
        new("client/web/public/vendor/three/examples/jsm/utils/WorkerPool.js", $"https://{GitHubHostCom}/deepkolos"),
        new("client/src/bin/fonts/DejaVuSans-LICENSE", $"https://dejavu-fonts.{GitHubHostIo}/"),
        new("client/web/public/fonts/LiberationSans-LICENSE", $"https://{GitHubHostCom}/liberationfonts"),
        new("client/src/bin/fonts/LiberationSans-LICENSE", $"https://{GitHubHostCom}/liberationfonts"),
        new("client/src/bin/fonts/NotoSansJP-NOTICE", $"https://{GitHubHostCom}/notofonts/noto-cjk/blob/523d033d6cb47f4a80c58a35753646f5c3608a78/Sans/SubsetOTF/JP/NotoSansJP-Regular.otf"),
        new("client/src/source/Core/Color/OklchMix.cpp", $"https://bottosson.{GitHubHostIo}/posts/oklab/"),
        new("client/src/ThirdParty/cgltf/README.md", $"https://{GitHubHostCom}/jkuhlmann/cgltf"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/jkuhlmann/cgltf"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/KhronosGroup/glTF/tree/master/specification/2.0"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/zserge/jsmn"),
        new("client/src/ThirdParty/json.hpp", $"https://cplusplus.{GitHubHostIo}/LWG/lwg-defects.html#2367"),
        new("client/src/ThirdParty/json.hpp", $"https://nemequ.{GitHubHostIo}/hedley"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/NeuroJSON/jdata"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/abseil/abseil-cpp"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/abseil/abseil-cpp/blob/10cb35e459f5ecca5b2ff107635da0bfa41011b4/absl/utility/utility.h"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json#supported-compilers"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/593"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/958"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/971#issuecomment-413678360"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/1286"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/1341"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/1401"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/1530"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/1608"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/2175"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/2838"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/2865"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/2893#issuecomment-889152324"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/2962"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/3081"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/issues/4087"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/105"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/679"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/1134"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/1257"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/1391"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/2203"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann/json/pull/3073"),
        new("client/ConstantsReplacer/FileEncoding.cs", $"https://{GitHubHostCom}/khalidsalomao/SimpleHelpers.Net"),
        new("server/src/Web/Map/wwwroot/js/Stats.js", $"http://{GitHubHostCom}/mrdoob/stats.js"),
        new("server/src/Web/Shared/wwwroot/css/bootstrap.min.css", $"https://{GitHubHostCom}/twbs/bootstrap/blob/main/LICENSE"),
        new("server/src/DataModel/Configuration/GameVersion.cs", $"https://{GitHubHostCom}/Khdoop/mu-online-history"),
        new("server/src/Persistence/Initialization/IntroducedGameVersions.cs", $"https://{GitHubHostCom}/Khdoop/mu-online-history"),
        new("server/src/Persistence/EntityFramework/ConnectionConfigurator.cs", $"https://{GitHubHostCom}/dotnet/efcore/issues/34431"),
        new("server/docs-website/README.md", $"https://<user>.{GitHubHostIo}"),
        new("server/docs-website/README.md", $"https://<user>.{GitHubHostIo}/HNMO/"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-5c6j-r48x-rmvq"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-qj8w-gfj5-8c6v"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-w5hq-g745-h8pq"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-w3rx-r6r6-pgpr"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-5p2g-fcmc-qvqq"),
    ];

    // Stripped on origin/main (d2162855c); transitional matching is exact-URL only (no prefix matching).
    private static readonly AllowEntry[] TransitionalAllowList = [];

    /// <summary>Scans tracked user-visible and shipped surfaces via git ls-files for GitHub links.</summary>
    [Test]
    public void NoGitHubLinksInUserVisibleOrShippedSurfaces()
    {
        var repoRoot = FindRepoRoot();
        var files = CollectSurfaceFiles(repoRoot);
        Assert.That(files, Is.Not.Empty, "Surface file collection must find files.");

        var matchCounts = new int[NarrowAllowList.Length];
        var violations = new List<string>();

        foreach (var file in files)
        {
            violations.AddRange(ScanLines(file.RelativePath, file.Lines, NarrowAllowList, matchCounts, TransitionalAllowList));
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
            $"visit https://{GitHubHostCom}/example/repo for help",
            $"docs at https://example.{GitHubHostIo}/page",
            $"raw at https://raw.{GitHubHostUserContent}/a/b/c",
        };

        var violations = ScanLines("client/web/src/fake.ts", lines, NarrowAllowList, counts, TransitionalAllowList);
        Assert.That(violations, Has.Count.EqualTo(3));
    }

    /// <summary>Negative control: an allow-list entry that matches nothing must be reported.</summary>
    [Test]
    public void ScanFailsWhenAllowListEntryMatchesNothing_NegativeControl()
    {
        var entries = new AllowEntry[] { new("client/web/src/nonexistent.ts", $"https://{GitHubHostCom}/missing") };
        var counts = new int[entries.Length];
        var unused = FindUnusedAllowEntries(entries, counts);
        Assert.That(unused, Has.Count.EqualTo(1));
    }

    /// <summary>Positive control: structural Avalonia XAML xmlns and JSON $schema URIs pass without obscuring real inline links.</summary>
    [Test]
    public void ScanAllowsAvaloniaXmlNamespaceAndJsonSchema_PositiveControl()
    {
        var counts = new int[NarrowAllowList.Length];
        var axamlClean = new[]
        {
            $"<Application xmlns=\"https://{GitHubHostCom}/avaloniaui\">",
            "</Application>",
        };
        var schemaClean = new[]
        {
            $"\"$schema\": \"https://raw.{GitHubHostUserContent}/microsoft/vcpkg-tool/main/docs/vcpkg.schema.json\"",
        };
        var axamlMixed = new[]
        {
            $"<Window xmlns=\"https://{GitHubHostCom}/avaloniaui\"><TextBlock Text=\"https://{GitHubHostCom}/example/mixed\"/></Window>",
        };

        Assert.Multiple(() =>
        {
            Assert.That(ScanLines("client/tools/InGameTests/Gui/App.axaml", axamlClean, NarrowAllowList, counts, TransitionalAllowList), Is.Empty);
            Assert.That(ScanLines("client/vcpkg.json", schemaClean, NarrowAllowList, counts, TransitionalAllowList), Is.Empty);
            Assert.That(ScanLines("client/tools/InGameTests/Gui/Sample.axaml", axamlMixed, NarrowAllowList, counts, TransitionalAllowList), Has.Count.EqualTo(1));
        });
    }

    /// <summary>Negative control: a missing surface folder must fail instead of being silently skipped.</summary>
    [Test]
    public void ScanFailsWhenSurfaceDirectoryIsMissing_NegativeControl()
    {
        var repoRoot = FindRepoRoot();
        Assert.Throws<DirectoryNotFoundException>(() => ValidateRequiredDirectories(repoRoot, ["client/web/src", "does-not-exist-k5-surface"]));
    }

    /// <summary>Negative control: git ls-files covers server/docs-website/**, ClientLauncher/**, .mjs, .mdx, .yml, .svg, and .axaml while ignoring untracked files.</summary>
    [Test]
    public void CollectFilesViaGitLsFilesScansDocsWebsiteClientLauncherAndNewExtensions_Control()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo-k5-git-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            RunGit(tmpDir, ["init", "-q"]);
            RunGit(tmpDir, ["config", "user.name", "K5 Test"]);
            RunGit(tmpDir, ["config", "user.email", "k5@example.invalid"]);

            WriteTestFile(tmpDir, "client/web/src/ok.ts", "export const ok = 1;\n");
            WriteTestFile(tmpDir, "server/src/HNMO.sln", "");
            WriteTestFile(tmpDir, "server/docs-website/docs/new-guide.md", $"See https://{GitHubHostCom}/example/md-leak\n");
            WriteTestFile(tmpDir, "server/docs-website/docs/new-guide.mdx", $"See https://{GitHubHostCom}/example/mdx-leak\n");
            WriteTestFile(tmpDir, "server/src/ClientLauncher/AboutForm.cs", $"const string Url = \"https://{GitHubHostCom}/example/launcher\";\n");
            WriteTestFile(tmpDir, "client/web/src/helper.mjs", $"export const u = 'https://{GitHubHostCom}/example/mjs';\n");
            WriteTestFile(tmpDir, "client/web/public/logo.svg", $"<svg><a href=\"https://{GitHubHostCom}/example/svg\">link</a></svg>\n");
            WriteTestFile(tmpDir, "server/docs-website/config.yml", $"repo: https://{GitHubHostCom}/example/yml\n");
            WriteTestFile(tmpDir, "client/tools/InGameTests/Gui/Sample.axaml", $"<Window xmlns=\"https://{GitHubHostCom}/avaloniaui\"><TextBlock Text=\"https://{GitHubHostCom}/example/axaml\"/></Window>\n");

            RunGit(tmpDir, ["add", "."]);
            WriteTestFile(tmpDir, "server/docs-website/untracked.mdx", $"https://{GitHubHostCom}/example/untracked\n");

            var files = CollectSurfaceFiles(tmpDir);
            var counts = new int[NarrowAllowList.Length];
            var violations = files.SelectMany(f => ScanLines(f.RelativePath, f.Lines, NarrowAllowList, counts, TransitionalAllowList)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(files.Select(f => f.RelativePath), Does.Not.Contain("server/docs-website/untracked.mdx"));
                Assert.That(violations, Has.Count.EqualTo(7));
                Assert.That(violations.Any(v => v.StartsWith("server/docs-website/docs/new-guide.md:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("server/docs-website/docs/new-guide.mdx:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("server/src/ClientLauncher/AboutForm.cs:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/src/helper.mjs:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/public/logo.svg:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("server/docs-website/config.yml:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/tools/InGameTests/Gui/Sample.axaml:", StringComparison.Ordinal)), Is.True);
            });
        }
        finally
        {
            DeleteDirectoryForce(tmpDir);
        }
    }

    /// <summary>Negative control: TransitionalAllowList matches exact URLs only (longer or sibling URLs under a prefix are rejected) and redacts diagnostics.</summary>
    [Test]
    public void ScanRejectsPrefixSiblingUrlsAndRedactsDiagnostics_NegativeControl()
    {
        var counts = new int[NarrowAllowList.Length];
        var exactUrl = $"https://{GitHubHostCom}/example-org/exact-repo";
        var transitional = new AllowEntry[]
        {
            new("docs/sample.md", exactUrl),
        };
        var lines = new[]
        {
            $"allowed {exactUrl}",
            $"longer-path {exactUrl}/extra/page",
            $"sibling-suffix {exactUrl}-other",
            $"query-suffix {exactUrl}?tab=readme",
            $"mixed {exactUrl} and https://{GitHubHostCom}/example-org/second-leak surrounding secret comment",
        };

        var violations = ScanLines("docs/sample.md", lines, NarrowAllowList, counts, transitional);

        Assert.Multiple(() =>
        {
            Assert.That(violations, Has.Count.EqualTo(4));
            Assert.That(violations[0], Does.Contain("[github-link] sha256:"));
            Assert.That(violations[0], Does.StartWith("docs/sample.md:2:"));
            Assert.That(violations.Any(v => v.Contains("example-org", StringComparison.Ordinal)), Is.False);
            Assert.That(violations.Any(v => v.Contains("surrounding secret comment", StringComparison.Ordinal)), Is.False);
            Assert.That(violations.Any(v => v.Contains("second-leak", StringComparison.Ordinal)), Is.False);
            Assert.That(violations.Any(v => v.Contains(GitHubHostCom, StringComparison.OrdinalIgnoreCase)), Is.False);
        });
    }

    /// <summary>Negative control: embedded NUL bytes in text files, .map source maps, and printable binary runs must still be scanned.</summary>
    [Test]
    public void CollectFilesScansNulTextFilesSourceMapsAndBinaryPrintableRuns_Control()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo-k5-bypass-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            RunGit(tmpDir, ["init", "-q"]);
            RunGit(tmpDir, ["config", "user.name", "K5 Test"]);
            RunGit(tmpDir, ["config", "user.email", "k5@example.invalid"]);

            WriteTestFile(tmpDir, "client/web/src/ok.ts", "export const ok = 1;\n");
            WriteTestFile(tmpDir, "server/src/HNMO.sln", "");
            var nulPath = Path.Combine(tmpDir, "client", "web", "src", "nul-bypass.ts");
            Directory.CreateDirectory(Path.GetDirectoryName(nulPath)!);
            File.WriteAllBytes(
                nulPath,
                Encoding.UTF8.GetBytes("const a = 1;\0\nconst url = \"")
                    .Concat(Encoding.UTF8.GetBytes($"https://{GitHubHostCom}/example/nul-leak"))
                    .Concat(Encoding.UTF8.GetBytes("\";\n"))
                    .ToArray());

            WriteTestFile(
                tmpDir,
                "client/web/public/bundle.js.map",
                $"{{\"version\":3,\"sources\":[\"https://{GitHubHostCom}/example/sourcemap-js\"],\"sourcesContent\":[\"const u = \\\"https:\\\\u002f\\\\u002fgit\\\\u0068ub.com\\\\u002fK5ESCAPED_HEAD\\\\u002fK5ESCAPED_TAIL\\\";\"]}}\n");
            WriteTestFile(
                tmpDir,
                "client/web/public/bundle.map",
                $"{{\"version\":3,\"sources\":[\"https://{GitHubHostCom}/example/sourcemap-json\"]}}\n");

            var binPath = Path.Combine(tmpDir, "client", "web", "public", "asset.bin");
            File.WriteAllBytes(
                binPath,
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02, 0x00 }
                    .Concat(Encoding.UTF8.GetBytes($"https://{GitHubHostCom}/example/binary-leak"))
                    .Concat(new byte[] { 0x00, 0xFF })
                    .ToArray());

            RunGit(tmpDir, ["add", "."]);

            var files = CollectSurfaceFiles(tmpDir);
            var counts = new int[NarrowAllowList.Length];
            var violations = files.SelectMany(f => ScanLines(f.RelativePath, f.Lines, NarrowAllowList, counts, TransitionalAllowList)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(violations.Any(v => v.StartsWith("client/web/src/nul-bypass.ts:2:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/public/bundle.js.map:1:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/public/bundle.js.map:3:", StringComparison.Ordinal) || v.StartsWith("client/web/public/bundle.js.map:4:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/public/bundle.map:1:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.StartsWith("client/web/public/asset.bin:", StringComparison.Ordinal)), Is.True);
                Assert.That(violations.Any(v => v.Contains("K5ESCAPED_HEAD", StringComparison.Ordinal) || v.Contains("K5ESCAPED_TAIL", StringComparison.Ordinal) || v.Contains(GitHubHostCom, StringComparison.OrdinalIgnoreCase)), Is.False);
            });
        }
        finally
        {
            DeleteDirectoryForce(tmpDir);
        }
    }

    private static List<string> ScanLines(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> allowList,
        int[] matchCounts,
        IReadOnlyList<AllowEntry>? transitionalAllowList = null)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var rawLine = lines[i];
            if (!ForbiddenHostRegex.IsMatch(rawLine))
            {
                continue;
            }

            var line = StripStructuralUris(rawLine);
            if (!ForbiddenHostRegex.IsMatch(line))
            {
                continue;
            }

            var candidates = ExtractCandidateUrls(line);
            if (candidates.Count == 0)
            {
                violations.Add($"{relPath}:{i + 1}: [github-link] {RedactToken("github")}");
                continue;
            }

            foreach (var candidate in candidates)
            {
                var allowed = false;
                for (var j = 0; j < allowList.Count; j++)
                {
                    var entry = allowList[j];
                    if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(candidate, entry.RequiredSubstring, StringComparison.OrdinalIgnoreCase))
                    {
                        matchCounts[j]++;
                        allowed = true;
                        break;
                    }
                }

                if (!allowed && transitionalAllowList is not null)
                {
                    foreach (var entry in transitionalAllowList)
                    {
                        if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(candidate, entry.RequiredSubstring, StringComparison.OrdinalIgnoreCase))
                        {
                            allowed = true;
                            break;
                        }
                    }
                }

                if (!allowed)
                {
                    violations.Add($"{relPath}:{i + 1}: [github-link] {RedactToken(candidate)}");
                }
            }
        }

        return violations;
    }

    private static List<string> ExtractCandidateUrls(string line)
    {
        var results = new List<string>();
        foreach (Match m in CandidateUrlRegex.Matches(line))
        {
            var clean = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '\'', '"', '`');
            if (!string.IsNullOrEmpty(clean) && ForbiddenHostRegex.IsMatch(clean))
            {
                results.Add(clean);
            }
        }

        return results;
    }

    private static string RedactToken(string? token)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat("hnmo-hygiene-v1:", token ?? string.Empty)));
        return $"sha256:{Convert.ToHexStringLower(digest).AsSpan(0, 12)}";
    }

    private static string StripStructuralUris(string line)
    {
        var stripped = AvaloniaXmlNamespaceRegex.Replace(line, string.Empty);
        stripped = ConnectionSettingsNamespaceRegex.Replace(stripped, string.Empty);
        return JsonSchemaUriRegex.Replace(stripped, string.Empty);
    }

    private static bool ShouldSkipNonShippedPath(string relPath)
    {
        if (relPath.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase)
            || StructuralFileNames.Contains(Path.GetFileName(relPath))
            || NonShippedDevExactFiles.Contains(relPath))
        {
            return true;
        }

        foreach (var prefix in NonShippedDevPrefixes)
        {
            if (relPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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

    private static List<SurfaceTextFile> CollectSurfaceFiles(string repoRoot)
    {
        ValidateRequiredDirectories(repoRoot, ["client/web/src", "server/src"]);

        var gitMarker = Path.Combine(repoRoot, ".git");
        if (Directory.Exists(gitMarker) || File.Exists(gitMarker))
        {
            var psi = new ProcessStartInfo("git", ["-C", repoRoot, "ls-files", "-z"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start git process for K5 ls-files.");
            var stderrTask = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            var stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"git ls-files -z failed (exit {process.ExitCode}): {stderr.Trim()}");
            }

            var tracked = stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            var slots = new SurfaceTextFile?[tracked.Length];
            Parallel.For(
                0,
                tracked.Length,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) },
                i =>
                {
                    var relPath = tracked[i].Replace('\\', '/');
                    if (ShouldSkipNonShippedPath(relPath))
                    {
                        return;
                    }

                    var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fullPath) || Directory.Exists(fullPath))
                    {
                        return;
                    }

                    if (!TryReadSurfaceLines(fullPath, BinaryExtensions.Contains(Path.GetExtension(fullPath)), out var lines))
                    {
                        return;
                    }

                    slots[i] = new SurfaceTextFile(relPath, lines);
                });

            var results = new List<SurfaceTextFile>(tracked.Length);
            foreach (var item in slots)
            {
                if (item is not null)
                {
                    results.Add(item);
                }
            }

            return results;
        }

        return CollectDirectoryFallback(repoRoot);
    }

    private static List<SurfaceTextFile> CollectDirectoryFallback(string repoRoot)
    {
        var results = new List<SurfaceTextFile>();
        var stack = new Stack<string>();
        stack.Push(repoRoot);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (!ExcludedDirectoryNamesFallback.Contains(name))
                {
                    stack.Push(sub);
                }
            }

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var relPath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                if (ShouldSkipNonShippedPath(relPath))
                {
                    continue;
                }

                if (TryReadSurfaceLines(file, BinaryExtensions.Contains(Path.GetExtension(relPath)), out var lines))
                {
                    results.Add(new SurfaceTextFile(relPath, lines));
                }
            }
        }

        return results;
    }

    private static bool TryReadSurfaceLines(string fullPath, bool knownBinaryExtension, out string[] lines)
    {
        var bytes = File.ReadAllBytes(fullPath);
        if (knownBinaryExtension)
        {
            lines = ExtractGitHubRelevantBinaryRuns(bytes);
            return lines.Length > 0;
        }

        string text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).Replace('\0', ' ');
            lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
            return true;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2).Replace('\0', ' ');
            lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
            return true;
        }

        if (Array.IndexOf(bytes, (byte)0) < 0 && !IsBinaryTerrainMap(fullPath, bytes))
        {
            text = Encoding.UTF8.GetString(bytes);
            lines = AppendDecodedSourceMapLines(fullPath, text);
            return true;
        }

        if (IsTextLikePath(fullPath, bytes))
        {
            text = Encoding.UTF8.GetString(bytes).Replace('\0', ' ');
            lines = AppendDecodedSourceMapLines(fullPath, text);
            return true;
        }

        lines = ExtractGitHubRelevantBinaryRuns(bytes);
        return lines.Length > 0;
    }

    private static string[] AppendDecodedSourceMapLines(string fullPath, string text)
    {
        var rawLines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        if (!fullPath.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return rawLines;
        }

        try
        {
            var json = text.TrimStart('\uFEFF');
            using var doc = JsonDocument.Parse(json);
            var combined = new List<string>(rawLines);
            CollectSourceMapJsonStrings(doc.RootElement, combined);
            return combined.ToArray();
        }
        catch (JsonException)
        {
            return rawLines;
        }
    }

    private static void CollectSourceMapJsonStrings(JsonElement elem, List<string> target)
    {
        if (elem.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var propName in new[] { "file", "sourceRoot" })
        {
            if (elem.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                target.AddRange((prop.GetString() ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.None));
            }
        }

        foreach (var arrName in new[] { "sources", "names", "sourcesContent" })
        {
            if (elem.TryGetProperty(arrName, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        target.AddRange((item.GetString() ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.None));
                    }
                }
            }
        }

        if (elem.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
        {
            foreach (var sec in sections.EnumerateArray())
            {
                if (sec.ValueKind == JsonValueKind.Object && sec.TryGetProperty("map", out var nested))
                {
                    CollectSourceMapJsonStrings(nested, target);
                }
            }
        }
    }

    private static bool IsTextLikePath(string fullPath, byte[] bytes)
    {
        var lower = fullPath.ToLowerInvariant();
        if (lower.EndsWith(".js.map", StringComparison.Ordinal)
            || lower.EndsWith(".mjs.map", StringComparison.Ordinal)
            || lower.EndsWith(".cjs.map", StringComparison.Ordinal)
            || lower.EndsWith(".css.map", StringComparison.Ordinal))
        {
            return true;
        }

        var ext = Path.GetExtension(lower);
        if (TextLikeExtensions.Contains(ext))
        {
            return true;
        }

        if (ext == ".map")
        {
            var probeLen = Math.Min(bytes.Length, 256);
            var idx = 0;
            while (idx < probeLen && (bytes[idx] == 0x20 || bytes[idx] == 0x09 || bytes[idx] == 0x0D || bytes[idx] == 0x0A || bytes[idx] == 0x00))
            {
                idx++;
            }

            return idx < probeLen && bytes[idx] == (byte)'{';
        }

        return false;
    }

    private static bool IsBinaryTerrainMap(string fullPath, byte[] bytes)
    {
        if (!fullPath.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (fullPath.EndsWith(".js.map", StringComparison.OrdinalIgnoreCase)
            || fullPath.EndsWith(".mjs.map", StringComparison.OrdinalIgnoreCase)
            || fullPath.EndsWith(".cjs.map", StringComparison.OrdinalIgnoreCase)
            || fullPath.EndsWith(".css.map", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            _ = strictUtf8.GetString(bytes);
            return false;
        }
        catch (DecoderFallbackException)
        {
            return true;
        }
    }

    private static string[] ExtractGitHubRelevantBinaryRuns(byte[] bytes)
    {
        // Only runs >= 9 printable bytes containing '.' and 'g'/'G' can form forbidden host domains;
        // scanning raw bytes first avoids allocating millions of temporary strings over game assets.
        var runs = new List<string>();
        var start = -1;
        for (var i = 0; i <= bytes.Length; i++)
        {
            var b = i < bytes.Length ? bytes[i] : (byte)0;
            if ((b >= 0x20 && b <= 0x7E) || b == 0x09)
            {
                if (start < 0)
                {
                    start = i;
                }
            }
            else if (start >= 0)
            {
                var len = i - start;
                if (len >= 9)
                {
                    var span = bytes.AsSpan(start, len);
                    if (span.Contains((byte)'.') && (span.Contains((byte)'g') || span.Contains((byte)'G')))
                    {
                        runs.Add(Encoding.ASCII.GetString(span));
                    }
                }

                start = -1;
            }
        }

        return runs.ToArray();
    }

    private static void ValidateRequiredDirectories(string repoRoot, IReadOnlyList<string> relDirs)
    {
        foreach (var rel in relDirs)
        {
            var full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(full))
            {
                throw new DirectoryNotFoundException($"Expected K5 surface folder is missing: {rel}");
            }
        }
    }

    private static void RunGit(string workingDirectory, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo("git", args)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start git.");
        var stderrTask = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed (exit {process.ExitCode}): {stderr.Trim()}");
        }
    }

    private static void WriteTestFile(string root, string relPath, string content)
    {
        var full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static void DeleteDirectoryForce(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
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

    [GeneratedRegex(ForbiddenHostPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateForbiddenHostRegex();

    private sealed record AllowEntry(string RelativePath, string RequiredSubstring);

    private sealed record SurfaceTextFile(string RelativePath, string[] Lines);
}
