// <copyright file="RepoHygieneGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Part B repository hygiene guard: prevents legacy third-party vendor sequence regressions
/// and developer-local filesystem paths or personal handles from entering tracked source or docs.
/// Scans text filenames and UTF-8 / UTF-16 BOM text files while skipping binary media/libraries
/// and the frozen historical log archive (<c>docs/reference/qa-logs/</c>).
/// </summary>
[TestFixture]
public partial class RepoHygieneGuardTests
{
    private const string FrozenArchivePrefix = "docs/reference/qa-logs/";

    private static readonly string BannedVendorSequence = string.Concat("i", "g", "c");
    private static readonly string HandleName = string.Concat("nguyen", "tuanphu");
    private static readonly string WorkspaceWord = string.Concat("Work", "Space");
    private static readonly string QaI135Marker = string.Concat("qa-", "i135");
    private static readonly string QaI129Marker = string.Concat("qa-", "i129");
    private static readonly string DemoWorktreeMarker = string.Concat("HNMO-", "c508");
    private static readonly string WinWorktreeMarker = string.Concat("HNMO-", "win");
    private static readonly string DesktopWorktreeMarker = string.Concat("HNMO-", "desktop");

    private static readonly Regex BannedSequenceRegex = new(
        Regex.Escape(BannedVendorSequence),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex IdentifierTokenRegex = new(
        @"[A-Za-z0-9_]+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WindowsDrivePathRegex = new(
        @"(?<![\p{L}\p{N}_:\\.%])[A-Za-z]:(?:\\\\|\\|/)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex MsysDrivePathRegex = new(
        $"/(?:c|d)/(?:Users|{WorkspaceWord}|MuOnline|hnmo)/",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UnixHomePathRegex = new(
        @"/(?:Users|home)/[A-Za-z0-9._-]+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WorkspaceMarkerRegex = new(
        $@"\b(?:{WorkspaceWord}|{QaI135Marker}|{QaI129Marker}|{DemoWorktreeMarker}|{WinWorktreeMarker}(?!-(?:x64|arm64))|{DesktopWorktreeMarker})\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AtHandleRegex = new(
        $@"@{HandleName}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BareHandleRegex = new(
        $@"\b{HandleName}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex GitHubRepoUrlRegex = new(
        @"https?://(?:[\w.-]+\.)?github\.(?:com|io|usercontent\.com)/[^\s)>\]""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "obj",
        "out",
        "dist",
        "node_modules",
        "ThirdParty",
        "dependencies",
        ".vs",
        "TestResults",
        "playwright-report",
        "test-results",
        ".docusaurus",
        ".gradle",
        "Pods",
        ".vite",
    };

    private static readonly HashSet<string> ExcludedRelativeDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "client/web/public/js",
        "client/web/save",
        "client/build",
        "docs/reference/qa-logs",
        "mobile/android/build",
        "mobile/android/app/build",
        "server/docs-website/build",
        ".claude/worktrees",
    };

    private static readonly ConcurrentDictionary<string, IReadOnlyList<ScannedTextFile>> RepoTextFilesCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".bmp", ".tga",
        ".ozj", ".ozt", ".ozb", ".ozg", ".ozd", ".bmd", ".map", ".att",
        ".obj", ".mp3", ".wav", ".ogg", ".opus", ".otf", ".ttf", ".swf",
        ".psd", ".lib", ".dll", ".exe", ".pdb", ".pak", ".hpk", ".zip",
        ".tar", ".gz", ".pdf", ".woff2", ".ktx2", ".csr", ".tsbuildinfo",
        ".wasm", ".node", ".so", ".dylib", ".a", ".o", ".class", ".jar",
        ".dex", ".apk", ".aab",
    };

    private static readonly string[] RequiredAllowedVendorPaths =
    [
        string.Concat("client/src/source/Data/GameConfig/GameConfi", "gConstants.h"),
    ];

    private static readonly AllowEntry[] RequiredOpaquePayloadAllowList =
    [
        new(
            "client/web/public/vendor/three/examples/jsm/libs/zstddec.module.js",
            "let A,I,B;const g={env:{emscripten_notify_memory_growth:"),
        new("server/docs-website/package-lock.json", "\"sha512-"),
        new(
            "server/tests/HNMO.Network.Tests/PipelinedEncryptorTests.cs",
            string.Concat("RJuJQkMca16v5yM3nL5kXDKZrIM", "i", "GC7B7AHE4L")),
    ];

    private static readonly string[] RequiredAllowedCoincidentalTokens =
    [
        string.Concat("fi", "gcaption"),
        string.Concat("GameConfi", "gConstants"),
        string.Concat("m_bRmlConfi", "gClicked"),
        string.Concat("Confi", "gChecks"),
        string.Concat("confi", "gContext"),
        string.Concat("reloadedConfi", "gContext"),
        string.Concat("confi", "gCtx"),
        string.Concat("publishConfi", "gChanges"),
        string.Concat("RegisterForConfi", "gChanges"),
        string.Concat("_confi", "gChangeHandlerRegistration"),
        string.Concat("Confi", "gCreateAsync"),
        string.Concat("ori", "gCreate"),
        string.Concat("__ori", "gCreate"),
    ];

    private static readonly string[] TransitionalAllowedCoincidentalTokens =
    [
        string.Concat("MuHelperConfi", "gChecks"),
        string.Concat("ori", "gCreateUrl"),
        string.Concat("confi", "gClassic"),
    ];

    private static readonly AllowEntry[] TransitionalScopedCoincidentalTokens =
    [
        new("mobile/android/app/src/main/AndroidManifest.xml", string.Concat("confi", "gChanges")),
    ];

    private static readonly AllowEntry[] RequiredLocalPathAllowEntries =
    [
        // (a) CI workflows, actor check & CI runner documentation
        new(".github/workflows/desktop-client.yml", string.Concat("C:", "\\Program Files\\Microsoft Visual Studio\\")),
        new(".github/workflows/hnmo-package.yml", string.Concat("on C:", "\\")),
        new(".github/workflows/hnmo-package.yml", string.Concat("C:", "\\Program Files\\Microsoft Visual Studio\\")),
        new(".github/workflows/hnmo-package.yml", string.Concat("C:", "\\hnmo test (1)")),
        new(".github/workflows/hnmo-package.yml", string.Concat("C:", "/hnmo per-os (1)")),
        new(".github/workflows/hnmo-package.yml", string.Concat("C:", "\\hnmo per-os (1)")),
        new(".github/workflows/hnmo-package.yml", string.Concat("/home/", "hnmo/")),
        new("client/.github/workflows/ci.yml", string.Concat("C:", "/vcpkg")),
        new("client/.github/workflows/fork-ci.yml", string.Concat("C:", "/vcpkg")),
        new("server/.github/workflows/claude.yml", string.Concat("github.actor == '", HandleName, "'")),
        new("docs/reference/NOTES.md", string.Concat("C:", "\\hnmo per-os (1)")),

        // (b) Build/ops docs, local check scripts & reconnect-real harness
        new(".claude/skills/hnmo/SKILL.md", string.Concat("/home/", "hnmo")),
        new("client/docs/build/windows/clion.md", string.Concat("D:", "\\repos\\MuMain")),
        new("client/docs/build/windows/clion.md", string.Concat("D:", "/repos/MuMain")),
        new("client/docs/build/windows/clion.md", string.Concat("Z:", "\\home\\")),
        new("client/docs/build/windows/clion.md", string.Concat("Z:", "/home/")),
        new("client/docs/build/windows/clion.md", string.Concat("Z:", "/...")),
        new("client/docs/build/windows/clion.md", string.Concat("C:", "\\build\\MuMain")),
        new("client/docs/build/windows/clion.md", string.Concat("C:", "/.mu-nuget")),
        new("client/docs/build/windows/console.md", string.Concat("C:", "\\vcpkg")),
        new("client/scripts/build-and-run.ps1", string.Concat("C:", "\\tmp\\vcpkg")),
        new("client/scripts/build-and-run.ps1", string.Concat("C:", "\\vcpkg")),
        new("client/scripts/ci_vcpkg_cache_key.ps1", string.Concat("C:", "/vcpkg")),
        new("tools/local-checks/README.md", string.Concat("C:", "/hnmo-work")),
        new("tools/local-checks/fxprobe.mjs", string.Concat("C:", "/hnmo-work")),
        new("tools/local-checks/s9world.mjs", string.Concat("C:", "/hnmo-work")),
        new("tools/local-checks/skillsweep.mjs", string.Concat("C:", "/hnmo-work")),
        new("client/web/tests/reconnect-real/.env.example", string.Concat("/home/", "hnmo/rc")),
        new("client/web/tests/reconnect-real/README.md", string.Concat("/home/", "hnmo/rc-publish")),
        new("client/web/tests/reconnect-real/reconnect-real-ticket.spec.ts", string.Concat("/home/", "hnmo/rc")),
        new("client/web/tests/reconnect-real/run-audit.sh", string.Concat("/home/", "hnmo/rc")),
        new("client/web/tests/reconnect-real/stack.sh", string.Concat("/home/", "hnmo/rc")),
        new("client/web/tests/reconnect-real/support.ts", string.Concat("/home/", "hnmo/rc")),

        // (c) Synthetic test fixtures
        new("client/tests/data/test_item_model_json.cpp", string.Concat("C:", "/Mu/Data/Item/")),
        new("client/tests/data/test_map_object_sounds.cpp", string.Concat("C:", "/a.wav")),
        new("client/tests/data/test_metadata_endpoint.cpp", string.Concat("C:", "/nowhere/dev-ca.pem")),
        new("client/tests/data/test_model_files.cpp", string.Concat("C:", "/x.glb")),
        new("client/tests/test_ci_warning_scripts.py", string.Concat("D:", "\\\\a\\\\MuMain")),
        new("client/tests/test_ci_warning_scripts.py", string.Concat("C:", "\\\\x\\\\ClientLibrary.csproj")),
        new("client/tests/test_ci_warning_scripts.py", string.Concat("D:", "/a/MuMain")),
        new("client/tests/test_ci_warning_scripts.py", string.Concat("D:", "\\\\a:")),
        new("client/tests/test_windows_workflow_contract.py", string.Concat("C:", "/vcpkg/installed")),
        new("client/web/launcher-tests/SignedUpdateTests.cs", string.Concat("C:", "/Windows/win.ini")),
        new("client/web/launcher-tests/StartingPageTests.cs", string.Concat("C:", "\\secret\\initdb.exe")),
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("C:", "\\Games\\HNMO\\")),
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("c:", "\\games\\hnmo")),
        new("client/web/tests/auto-errors.test.mjs", string.Concat("/home/", "private-name.js")),
        new("client/web/tests/e2e/crash-watch.spec.ts", string.Concat("'C:", "\\\\'")),
        new("client/web/tests/launchers.test.mjs", string.Concat("C:", "\\\\Program Files\\\\Git\\\\bin\\\\bash.exe")),
        new("client/web/tests/r2-upload.test.mjs", string.Concat("C:", "\\\\Program Files\\\\Git\\\\bin\\\\bash.exe")),
        new("client/web/tools/test_update_manifest.py", string.Concat("C:", "\\\\Users\\\\x")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\Games\\HNMO\\game\\HNMO-game.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\Users\\player\\")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\\\Users\\\\player\\\\")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("file:///C:", "/secret.png")),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", string.Concat("C:", "\\games\\Main.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", string.Concat("C:", "/games/user/Main.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/ServerLogoLoaderTests.cs", string.Concat("file:///C:", "/secret.png")),
        new("server/tests/HNMO.Tests/AutoErrorHardeningTest.cs", string.Concat("/home/", "PrivateName")),
        new("server/tests/HNMO.Tests/AutoErrorReportsTest.cs", string.Concat("/home/", "PrivateName")),
        new("server/tests/HNMO.Tests/HostSettingsTests.cs", string.Concat("C:", "\\\\Windows")),
        new("server/tests/HNMO.Web.Tests/Localization/HardcodedUiTextScanner.cs", string.Concat("C:", "\\\\MuServer")),

        // (d) Windows system font fallback & vendored minified loader
        new("client/src/source/Render/Text/SdlTtfFontSet.cpp", string.Concat("C:", "\\\\Windows\\\\Fonts\\\\")),
        new("server/src/Web/Map/wwwroot/js/system-production.js", string.Concat("/g:", "/file:")),

        // (e) Generic UI/doc placeholders
        new("server/src/Web/AdminPanel/Pages/ImportServer.razor", string.Concat("placeholder=\"C:", "\\MuServer\"")),
        new("server/src/ClientErrorLogDecryptor/Readme.md", string.Concat("C:", "\\MU-Season 6E3\\MuError.log")),
        new("server/src/Interfaces/HostSettingsValidator.cs", string.Concat("\"C:", "\\x\"")),
        new("client/src/source/Core/Utilities/PlatformInfo.h", string.Concat("\"D:", "/MuMain/Main.exe\"")),
    ];

    private static readonly AllowEntry[] TransitionalLocalPathAllowEntries =
    [
        // Batch 1..4 1.0.8 additions (redaction regexes & synthetic tests)
        new("server/src/ClientLauncher/ProblemReporter.cs", string.Concat("(/Us", "ers/)")),
        new("server/src/ClientLauncher/ProblemReporter.cs", string.Concat("(/ho", "me/)")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\\\Users\\\\alice\\\\")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("/Users/", "bob/")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("/home/", "charlie/")),
        new("server/tests/HNMO.ClientLauncher.Tests/ClientLauncherFixHardeningTests.cs", string.Concat("C:", "\\Games\\HNMO")),
        new("client/web/launcher-tests/BridgeAuditFixesTests.cs", string.Concat("C:", "\\Windows\\Microsoft.NET\\")),
        new("client/web/launcher-tests/RestartRealmAuditTests.cs", string.Concat("C:", "\\Windows\\Microsoft.NET\\")),
        new("client/web/launcher-tests/PerOsUpgradeCompatibilityTests.cs", string.Concat("C:", "\\Games\\HNMO\\web")),
        new("client/web/launcher-tests/ObfuscatedSignedSmokeTests.cs", string.Concat("C:", "\\Program Files\\Git\\")),
        new("client/web/tools/hnmo/smoke-security-obfuscated.py", string.Concat("C:", "\\Program Files\\Git\\")),
        new("client/web/tools/hnmo/verify-linux-container.sh", string.Concat("/home/", "hnmo")),
        new("client/tests/core/test_winmain_hardening.cpp", string.Concat("C:", "\\\\Program Files\\\\HNMO\\\\Main.exe")),

        // Removed on feat/108-data-dedup-zstd (kept transitional to avoid merge conflicts)
        new("server/src/Dapr/AdminPanel.Host/HNMO.AdminPanel.Host.csproj", string.Concat("C:", "\\Users\\[user]\\.nuget\\")),
        new("server/src/Dapr/GameServer.Host/HNMO.GameServer.Host.csproj", string.Concat("C:", "\\Users\\[user]\\.nuget\\")),
        new("server/src/Startup/HNMO.Startup.csproj", string.Concat("C:", "\\Users\\[user]\\.nuget\\")),
        new("server/src/Web/AdminPanel/HNMO.Web.AdminPanel.csproj", string.Concat("C:", "\\Users\\[user]\\.nuget\\")),
        new("docs/plans/developer-hub-2026-11-20.md", string.Concat(HandleName, "/hnmo-hosts")),
        new("docs/plans/developer-hub-2026-11-20.md", string.Concat(HandleName, "/hnmobug")),
        new("docs/reference/qa-reports/audit-bridge-readiness.md", string.Concat(HandleName, "/HNMO")),
        new("docs/reference/qa-reports/packaging-status.md", string.Concat(HandleName, "/HNMO")),
    ];

    /// <summary>Scans all tracked/repo non-binary text files and filenames for banned vendor sequence regressions.</summary>
    [Test]
    public void NoBannedVendorSequenceInTextFilesOrPaths()
    {
        var repoRoot = FindRepoRoot();
        var files = RepoTextFilesCache.GetOrAdd(repoRoot, CollectTextFiles);
        Assert.That(files, Is.Not.Empty, "Repository text file collection must find files.");

        var requiredPathCounts = new int[RequiredAllowedVendorPaths.Length];
        var requiredOpaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var requiredTokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);

        var pathViolations = new List<string>();
        var contentViolations = new List<string>();

        foreach (var file in files)
        {
            if (BannedSequenceRegex.IsMatch(file.RelativePath))
            {
                var pathAllowed = false;
                for (var i = 0; i < RequiredAllowedVendorPaths.Length; i++)
                {
                    if (string.Equals(file.RelativePath, RequiredAllowedVendorPaths[i], StringComparison.OrdinalIgnoreCase))
                    {
                        requiredPathCounts[i]++;
                        pathAllowed = true;
                        break;
                    }
                }

                if (!pathAllowed)
                {
                    pathViolations.Add(file.RelativePath);
                }
            }

            contentViolations.AddRange(
                ScanLinesForBannedSequence(
                    file.RelativePath,
                    file.Lines,
                    RequiredOpaquePayloadAllowList,
                    requiredOpaqueCounts,
                    requiredTokenCounts));
        }

        var unusedPaths = RequiredAllowedVendorPaths
            .Where((_, idx) => requiredPathCounts[idx] == 0)
            .ToList();
        var unusedOpaque = RequiredOpaquePayloadAllowList
            .Where((_, idx) => requiredOpaqueCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} ({e.RequiredSubstring})")
            .ToList();
        var unusedTokens = requiredTokenCounts
            .Where(kvp => kvp.Value == 0)
            .Select(kvp => kvp.Key)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(pathViolations, Is.Empty, "Banned vendor filenames found:\n" + string.Join('\n', pathViolations));
            Assert.That(contentViolations, Is.Empty, "Banned vendor content found:\n" + string.Join('\n', contentViolations));
            Assert.That(unusedPaths, Is.Empty, "Required vendor path allowlist matched nothing:\n" + string.Join('\n', unusedPaths));
            Assert.That(unusedOpaque, Is.Empty, "Required opaque payload allowlist matched nothing:\n" + string.Join('\n', unusedOpaque));
            Assert.That(unusedTokens, Is.Empty, "Required coincidental token allowlist matched nothing:\n" + string.Join('\n', unusedTokens));
        });
    }

    /// <summary>Scans all non-excluded text files for developer-local workstation paths or personal handles.</summary>
    [Test]
    public void NoLocalMachinePathsOrDeveloperHandlesInRepository()
    {
        var repoRoot = FindRepoRoot();
        var files = RepoTextFilesCache.GetOrAdd(repoRoot, CollectTextFiles);
        Assert.That(files, Is.Not.Empty, "Repository text file collection must find files.");

        var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
        var violations = new List<string>();

        foreach (var file in files)
        {
            violations.AddRange(
                ScanLinesForLocalPaths(
                    file.RelativePath,
                    file.Lines,
                    RequiredLocalPathAllowEntries,
                    requiredCounts,
                    TransitionalLocalPathAllowEntries));
        }

        var unusedRequired = RequiredLocalPathAllowEntries
            .Where((_, idx) => requiredCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} ({e.RequiredSubstring})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(violations, Is.Empty, "Unexpected local paths or handles found:\n" + string.Join('\n', violations));
            Assert.That(unusedRequired, Is.Empty, "Required local-path allowlist entries matched nothing:\n" + string.Join('\n', unusedRequired));
        });
    }

    /// <summary>Negative control: standalone and prefixed/suffixed vendor sequence must fail.</summary>
    [Test]
    public void ScanFailsOnStandaloneOrPrefixedBannedSequence_NegativeControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);

        var lines = new[]
        {
            $"/// <summary>Legacy {BannedVendorSequence} helper</summary>",
            $"/// (<c>{BannedVendorSequence}_SkillList.xml</c>)",
            $"// foo_{BannedVendorSequence}.ini",
        };

        var violations = ScanLinesForBannedSequence(
            "server/src/Example.cs",
            lines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);

        Assert.That(violations, Has.Count.EqualTo(3));
    }

    /// <summary>Negative control: unallowlisted identifiers containing the banned sequence must fail.</summary>
    [Test]
    public void ScanFailsOnUnallowlistedIdentifierContainingBannedSequence_NegativeControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);

        var lines = new[]
        {
            $"public class New{BannedVendorSequence}Helper {{ }}",
            $"<fig_{BannedVendorSequence}_caption>test</fig_{BannedVendorSequence}_caption>",
        };

        var violations = ScanLinesForBannedSequence(
            "server/src/Fake.cs",
            lines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);

        Assert.That(violations, Has.Count.EqualTo(2));
    }

    /// <summary>Negative control: non-allowlisted filename containing the banned sequence must fail.</summary>
    [Test]
    public void ScanFailsOnBannedFilename_NegativeControl()
    {
        var badPath = $"docs/example_{BannedVendorSequence}.md";
        var isAllowed = RequiredAllowedVendorPaths.Any(
            p => string.Equals(p, badPath, StringComparison.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(BannedSequenceRegex.IsMatch(badPath), Is.True);
            Assert.That(isAllowed, Is.False);
        });
    }

    /// <summary>Negative control: local workstation paths and personal handles must fail.</summary>
    [Test]
    public void ScanFailsOnLocalMachinePathAndUserHandle_NegativeControl()
    {
        var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
        var lines = new[]
        {
            string.Concat("D:", "\\", WorkspaceWord, "\\project"),
            string.Concat("C:", "\\Users\\alice\\dev\\notes.md"),
            string.Concat("/Users/", "bob/dev/repo"),
            string.Concat("/home/", "alice/dev/repo"),
            string.Concat("/c/", "Users/bob/dev/repo"),
            string.Concat("ping @", HandleName),
            string.Concat("check ", QaI135Marker, " results"),
            // Appending an unallowlisted path onto an allowlisted line must still fail
            string.Concat("C:", "/vcpkg and ", "D:", "\\Users\\alice\\leak"),
        };

        var violations = ScanLinesForLocalPaths(
            "client/.github/workflows/ci.yml",
            lines,
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries);

        Assert.That(violations, Has.Count.EqualTo(8));
    }

    /// <summary>Positive control: explicitly allowlisted coincidental tokens and PII redaction regexes must pass.</summary>
    [Test]
    public void ScanAllowsExplicitlyAllowlistedTokens_PositiveControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var localCounts = new int[RequiredLocalPathAllowEntries.Length];

        var vendorLines = new[]
        {
            string.Concat("<", "fi", "gcaption>preview</", "fi", "gcaption>"),
            string.Concat("var ctx = ", "confi", "gContext;"),
            string.Concat("const u = ", "ori", "gCreateUrl;"),
            string.Concat("struct ", "MuHelperConfi", "gChecks checks;"),
        };
        var manifestLines = new[]
        {
            string.Concat("android:", "confi", "gChanges=\"orientation|screenSize\""),
        };
        var piiRegexLines = new[]
        {
            string.Concat("private static readonly Regex UnixUsersPathRegex = new(@\"(/Us", "ers/)([^/]+)\");"),
            string.Concat("private static readonly Regex LinuxHomePathRegex = new(@\"(/ho", "me/)([^/]+)\");"),
        };

        var vendorViolations = ScanLinesForBannedSequence(
            "client/web/src/fake.ts",
            vendorLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);
        var manifestViolations = ScanLinesForBannedSequence(
            "mobile/android/app/src/main/AndroidManifest.xml",
            manifestLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);
        var localViolations = ScanLinesForLocalPaths(
            "server/src/ClientLauncher/ProblemReporter.cs",
            piiRegexLines,
            RequiredLocalPathAllowEntries,
            localCounts,
            TransitionalLocalPathAllowEntries);

        var vendorPathOk = RequiredAllowedVendorPaths.Any(
            p => string.Equals(p, string.Concat("client/src/source/Data/GameConfig/GameConfi", "gConstants.h"), StringComparison.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(vendorPathOk, Is.True);
            Assert.That(vendorViolations, Is.Empty);
            Assert.That(manifestViolations, Is.Empty);
            Assert.That(localViolations, Is.Empty);
        });
    }

    /// <summary>Negative control: unused required allowlist entries must be flagged to prevent rule rot.</summary>
    [Test]
    public void ScanFailsWhenRequiredAllowListEntryMatchesNothing_NegativeControl()
    {
        var entries = new AllowEntry[] { new("docs/does-not-exist.md", "unused") };
        var counts = new int[entries.Length];
        var violations = ScanLinesForLocalPaths("docs/other.md", ["clean line"], entries, counts, []);

        Assert.Multiple(() =>
        {
            Assert.That(violations, Is.Empty);
            Assert.That(counts[0], Is.EqualTo(0));
        });
    }

    /// <summary>Negative control: missing expected repository surface folders must throw loudly.</summary>
    [Test]
    public void ScanFailsWhenSurfaceDirectoryIsMissing_NegativeControl()
    {
        var repoRoot = FindRepoRoot();
        var missingRoot = Path.Combine(repoRoot, "missing-hygiene-surface-root");
        Assert.Throws<DirectoryNotFoundException>(() => ValidateRequiredRoots(repoRoot, ["docs", "server/src", Path.GetFileName(missingRoot)]));
    }

    private static List<string> ScanLinesForBannedSequence(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> requiredOpaqueAllowList,
        int[] requiredOpaqueCounts,
        IDictionary<string, int> requiredTokenCounts)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!BannedSequenceRegex.IsMatch(line))
            {
                continue;
            }

            var opaqueAllowed = false;
            for (var j = 0; j < requiredOpaqueAllowList.Count; j++)
            {
                var entry = requiredOpaqueAllowList[j];
                if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && line.Contains(entry.RequiredSubstring, StringComparison.Ordinal))
                {
                    requiredOpaqueCounts[j]++;
                    opaqueAllowed = true;
                    break;
                }
            }

            if (opaqueAllowed)
            {
                continue;
            }

            var lineHasUnallowedToken = false;
            foreach (Match tokenMatch in IdentifierTokenRegex.Matches(line))
            {
                var token = tokenMatch.Value;
                if (!BannedSequenceRegex.IsMatch(token))
                {
                    continue;
                }

                if (requiredTokenCounts.TryGetValue(token, out var existingCount))
                {
                    requiredTokenCounts[token] = existingCount + 1;
                    continue;
                }

                if (TransitionalAllowedCoincidentalTokens.Contains(token, StringComparer.Ordinal))
                {
                    continue;
                }

                var scopedAllowed = TransitionalScopedCoincidentalTokens.Any(
                    entry => string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(token, entry.RequiredSubstring, StringComparison.Ordinal));
                if (scopedAllowed)
                {
                    continue;
                }

                lineHasUnallowedToken = true;
                break;
            }

            if (lineHasUnallowedToken)
            {
                violations.Add($"{relPath}:{i + 1}: {line.Trim()}");
            }
        }

        return violations;
    }

    private static List<string> ScanLinesForLocalPaths(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> requiredAllowEntries,
        int[] requiredCounts,
        IReadOnlyList<AllowEntry> transitionalAllowEntries)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var matchSpans = CollectLocalPathMatchSpans(line);
            if (matchSpans.Count == 0)
            {
                continue;
            }

            var allowedSpans = new List<(int Start, int End)>();
            for (var j = 0; j < requiredAllowEntries.Count; j++)
            {
                var entry = requiredAllowEntries[j];
                if (!string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var foundAny = false;
                var searchStart = 0;
                while (true)
                {
                    var idx = line.IndexOf(entry.RequiredSubstring, searchStart, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        break;
                    }

                    foundAny = true;
                    allowedSpans.Add((idx, idx + entry.RequiredSubstring.Length));
                    searchStart = idx + entry.RequiredSubstring.Length;
                }

                if (foundAny)
                {
                    requiredCounts[j]++;
                }
            }

            foreach (var entry in transitionalAllowEntries)
            {
                if (!string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var searchStart = 0;
                while (true)
                {
                    var idx = line.IndexOf(entry.RequiredSubstring, searchStart, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        break;
                    }

                    allowedSpans.Add((idx, idx + entry.RequiredSubstring.Length));
                    searchStart = idx + entry.RequiredSubstring.Length;
                }
            }

            var allCovered = matchSpans.All(
                span => allowedSpans.Any(allowed => span.Start >= allowed.Start && span.Start < allowed.End));
            if (!allCovered)
            {
                violations.Add($"{relPath}:{i + 1}: {line.Trim()}");
            }
        }

        return violations;
    }

    private static List<(int Start, int End)> CollectLocalPathMatchSpans(string line)
    {
        var spans = new List<(int Start, int End)>();
        foreach (Match m in WindowsDrivePathRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in MsysDrivePathRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in UnixHomePathRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in WorkspaceMarkerRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in AtHandleRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        var lineWithoutGitHubUrls = GitHubRepoUrlRegex.Replace(
            line,
            match => new string(' ', match.Length));
        foreach (Match m in BareHandleRegex.Matches(lineWithoutGitHubUrls))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        return spans;
    }

    private static List<ScannedTextFile> CollectTextFiles(string repoRoot)
    {
        ValidateRequiredRoots(repoRoot, ["docs", "server/src"]);

        var results = new List<ScannedTextFile>();
        var stack = new Stack<string>();
        stack.Push(repoRoot);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                var relDir = Path.GetRelativePath(repoRoot, sub).Replace('\\', '/');
                if (ExcludedDirectoryNames.Contains(name)
                    || ExcludedRelativeDirectories.Contains(relDir)
                    || (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(relDir, "client/src/bin", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                stack.Push(sub);
            }

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var relPath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                if (string.Equals(relPath, ".git", StringComparison.OrdinalIgnoreCase)
                    || relPath.StartsWith(FrozenArchivePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(file);
                if (BinaryExtensions.Contains(ext))
                {
                    continue;
                }

                if (!TryReadTextLines(file, out var lines))
                {
                    continue;
                }

                results.Add(new ScannedTextFile(relPath, lines));
            }
        }

        return results;
    }

    private static bool TryReadTextLines(string fullPath, out string[] lines)
    {
        var bytes = File.ReadAllBytes(fullPath);
        string text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else
        {
            if (Array.IndexOf(bytes, (byte)0) >= 0)
            {
                lines = [];
                return false;
            }

            text = Encoding.UTF8.GetString(bytes);
        }

        lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        return true;
    }

    private static void ValidateRequiredRoots(string repoRoot, IReadOnlyList<string> requiredRoots)
    {
        foreach (var rel in requiredRoots)
        {
            var full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(full))
            {
                throw new DirectoryNotFoundException($"Expected repository root folder is missing: {rel}");
            }
        }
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

    private sealed record AllowEntry(string RelativePath, string RequiredSubstring);

    private sealed record ScannedTextFile(string RelativePath, string[] Lines);
}
