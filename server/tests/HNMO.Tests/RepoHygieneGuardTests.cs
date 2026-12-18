// <copyright file="RepoHygieneGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

/// <summary>
/// Part B repository hygiene guard: prevents legacy third-party vendor sequence regressions
/// and developer-local filesystem paths or personal handles from entering tracked source or docs.
/// Scans tracked files via <c>git ls-files</c> (skipping binary media/libraries and NUL blobs)
/// while freezing historical local-path exemptions under <c>docs/reference/qa-logs/</c> to a pinned list.
/// </summary>
[TestFixture]
public partial class RepoHygieneGuardTests
{
    private const string FrozenArchivePrefix = "docs/reference/qa-logs/";
    private const string BannedVendorSequenceSha256Hex = "b7b147d5ee37576596219f9b3ae33bb92cff7062881e594ba69accac68def322";

    private static readonly byte[] BannedVendorSequenceSha256Bytes = Convert.FromHexString(BannedVendorSequenceSha256Hex);
    private static readonly byte[] BannedTrigramCache = new byte[26 * 26 * 26];

    private static readonly string HandleName = string.Concat("nguyen", "tuanphu");
    private static readonly string WorkspaceWord = string.Concat("Work", "Space");
    private static readonly string QaI135Marker = string.Concat("qa-", "i135");
    private static readonly string QaI129Marker = string.Concat("qa-", "i129");
    private static readonly string DemoWorktreeMarker = string.Concat("HNMO-", "c508");
    private static readonly string WinWorktreeMarker = string.Concat("HNMO-", "win");
    private static readonly string DesktopWorktreeMarker = string.Concat("HNMO-", "desktop");
    private static readonly string FreshWorktreeMarker = string.Concat("HNMO-", "fresh");
    private static readonly string S9ArtWorktreeMarker = string.Concat("HNMO-", "s9art");
    private static readonly string S9ScreensWorktreeMarker = string.Concat("HNMO-", "s9screens");
    private static readonly string S9ItemsWorktreeMarker = string.Concat("HNMO-", "s9-items");
    private static readonly string BenchAWorktreeMarker = string.Concat("HNMO-", "benchA");
    private static readonly string BalloonWorktreeMarker = string.Concat("HNMO-", "509balloon");
    private static readonly string BuildWorktreeMarker = string.Concat("HNMO-", "build");
    private static readonly string ClaudeDesktopWorktreeMarker = string.Concat("HNMO-", "claude-desktop");
    private static readonly string ClipWorktreeMarker = string.Concat("HNMO-", "clip");
    private static readonly string DataWorktreeMarker = string.Concat("HNMO-", "data");
    private static readonly string Fix3bWorktreeMarker = string.Concat("HNMO-", "fix3b");
    private static readonly string SweepWorktreeMarker = string.Concat("HNMO-", "sweep");
    private static readonly string Job9WorktreeMarker = string.Concat("HNMO-", "job9");
    private static readonly string AgWorktreeMarker = string.Concat("HNMO-", "ag");
    private static readonly string RefWorktreeMarker = string.Concat("hnmo-", "reference");
    private static readonly string ReleaseWorktreeMarkerPattern = string.Concat(
        "HNMO-",
        @"10[0-9]-[A-Za-z][A-Za-z0-9_-]*(?![A-Za-z0-9_.-]*\.patch)");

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
        $@"(?<![A-Za-z0-9])(?:{WorkspaceWord}|{QaI135Marker}|{QaI129Marker}|{DemoWorktreeMarker}|{WinWorktreeMarker}(?!-(?:x64|arm64))|{DesktopWorktreeMarker}|{FreshWorktreeMarker}|{S9ArtWorktreeMarker}|{S9ScreensWorktreeMarker}|{S9ItemsWorktreeMarker}|{BenchAWorktreeMarker}|{BalloonWorktreeMarker}|{BuildWorktreeMarker}|{ClaudeDesktopWorktreeMarker}|{ClipWorktreeMarker}|{DataWorktreeMarker}|{Fix3bWorktreeMarker}|{SweepWorktreeMarker}|{Job9WorktreeMarker}|{AgWorktreeMarker}|{RefWorktreeMarker}|{ReleaseWorktreeMarkerPattern})(?![A-Za-z0-9])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WorktreeMentionRegex = new(
        string.Concat(
            @"(?:\bworktree\s+[`'""]?(?:HN",
            @"MO|hnmo)-[A-Za-z0-9_.-]+|\b(?:HN",
            @"MO|hnmo)-[A-Za-z0-9_.-]+[`'""]?\s+worktree\b)"),
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WorktreePathTraversalRegex = new(
        string.Concat(
            @"(?:(?:\.\.[\\/])+(?:HN",
            @"MO|hnmo)-[A-Za-z0-9_.-]+[\\/]|(?<![A-Za-z0-9._-])(?:HN",
            @"MO|hnmo)-[A-Za-z0-9_.-]+[\\/](?:client|server|docs|mobile|tools|web|save)\b)"),
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BundledModuleAncestorTraversalRegex = new(
        @"^//\s*(?:\.\.[\\/])+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AtHandleRegex = new(
        $@"@{HandleName}(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BareHandleRegex = new(
        $@"(?<![A-Za-z0-9]){HandleName}(?![A-Za-z0-9])",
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
        "mobile/android/build",
        "mobile/android/app/build",
        "server/docs-website/build",
        ".claude/worktrees",
    };

    private static readonly ConcurrentDictionary<string, IReadOnlyList<ScannedRepoFile>> RepoTextFilesCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PinnedQaLogLocalPathFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "docs/reference/qa-logs/MuError-dual-realm-evidence.log",
        "docs/reference/qa-logs/MuError-dual-realm.log",
        "docs/reference/qa-logs/MuError-stale-build.log",
        "docs/reference/qa-logs/README.md",
        "docs/reference/qa-logs/apt1.txt",
        "docs/reference/qa-logs/apt2.txt",
        "docs/reference/qa-logs/apt3.txt",
        "docs/reference/qa-logs/art/obj/HNMO.Client.Library/HNMO.Client.Library.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/HNMO.Client.Library/project.assets.json",
        "docs/reference/qa-logs/art/obj/HNMO.Client.Library/release/HNMO.Client.Library.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/HNMO.Client.Library/release/HNMO.Client.Library.sourcelink.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network.Packets/HNMO.Network.Packets.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network.Packets/project.assets.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network.Packets/release/HNMO.Network.Packets.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/HNMO.Network.Packets/release/HNMO.Network.Packets.sourcelink.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network/HNMO.Network.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network/project.assets.json",
        "docs/reference/qa-logs/art/obj/HNMO.Network/release/HNMO.Network.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/HNMO.Network/release/HNMO.Network.sourcelink.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns.Generators/HNMO.PlugIns.Generators.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns.Generators/project.assets.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns.Generators/release/HNMO.PlugIns.Generators.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns.Generators/release/HNMO.PlugIns.Generators.sourcelink.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns/HNMO.PlugIns.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns/project.assets.json",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns/release/HNMO.PlugIns.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/HNMO.PlugIns/release/HNMO.PlugIns.sourcelink.json",
        "docs/reference/qa-logs/art/obj/LoginWireSelfCheck/LoginWireSelfCheck.csproj.nuget.dgspec.json",
        "docs/reference/qa-logs/art/obj/LoginWireSelfCheck/project.assets.json",
        "docs/reference/qa-logs/art/obj/LoginWireSelfCheck/release/LoginWireSelfCheck.csproj.FileListAbsolute.txt",
        "docs/reference/qa-logs/art/obj/LoginWireSelfCheck/release/LoginWireSelfCheck.sourcelink.json",
        "docs/reference/qa-logs/art7/x/_temp/server.log",
        "docs/reference/qa-logs/art7/x/_temp/web.log",
        "docs/reference/qa-logs/b.txt",
        "docs/reference/qa-logs/balloon-509/controls/control-A.log",
        "docs/reference/qa-logs/balloon-509/controls/control-B.log",
        "docs/reference/qa-logs/balloon-509/controls/control-C.log",
        "docs/reference/qa-logs/balloon-509/realm-evidence.txt",
        "docs/reference/qa-logs/build-main3.log",
        "docs/reference/qa-logs/build-neg.log",
        "docs/reference/qa-logs/build-qa-main.log",
        "docs/reference/qa-logs/build-qa-main2.log",
        "docs/reference/qa-logs/build-qa-tests.log",
        "docs/reference/qa-logs/build-stale-main.log",
        "docs/reference/qa-logs/build-stale-main2.log",
        "docs/reference/qa-logs/build-stale.log",
        "docs/reference/qa-logs/build-stale2.log",
        "docs/reference/qa-logs/build-trace.log",
        "docs/reference/qa-logs/ci509-e2e/run47154350219/web-e2e-report-3/_temp/server.log",
        "docs/reference/qa-logs/ci509-e2e/run47154350219/web-e2e-report-3/_temp/web.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-10/_temp/server.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-10/_temp/web.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-2/_temp/server.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-2/_temp/web.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-3/_temp/server.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-3/_temp/web.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-7/_temp/server.log",
        "docs/reference/qa-logs/ci509-e2e/run47215796956/web-e2e-report-7/_temp/web.log",
        "docs/reference/qa-logs/ci509-e2e/up-47206255698.log",
        "docs/reference/qa-logs/ctest-stale.log",
        "docs/reference/qa-logs/e1.txt",
        "docs/reference/qa-logs/e2.txt",
        "docs/reference/qa-logs/e2e-fixes1.txt",
        "docs/reference/qa-logs/e2e-fixes2.txt",
        "docs/reference/qa-logs/e2e-smooth.txt",
        "docs/reference/qa-logs/e3.txt",
        "docs/reference/qa-logs/gpu-bench/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/logs/bench.out",
        "docs/reference/qa-logs/gpu-bench/logs/bridgeA.err",
        "docs/reference/qa-logs/gpu-bench/logs/bridgeA.out",
        "docs/reference/qa-logs/gpu-bench/logs/bridgeA2.out",
        "docs/reference/qa-logs/gpu-bench/trial/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial2/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial3/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial4/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial5/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial6/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial7/bench-log.txt",
        "docs/reference/qa-logs/gpu-bench/trial8/bench-log.txt",
        "docs/reference/qa-logs/logs/143783417538.log",
        "docs/reference/qa-logs/logs/143807709191.log",
        "docs/reference/qa-logs/logs/143957076050.log",
        "docs/reference/qa-logs/logs/144099709142.log",
        "docs/reference/qa-logs/logs/144152174651.log",
        "docs/reference/qa-logs/logs/144161161760.log",
        "docs/reference/qa-logs/matrix/full1/MuError.log",
        "docs/reference/qa-logs/matrix/neg1/MuError.log",
        "docs/reference/qa-logs/matrix/smoke1/MuError.log",
        "docs/reference/qa-logs/matrix/smoke2/02-A-S6-c1.log",
        "docs/reference/qa-logs/matrix/smoke2/MuError.log",
        "docs/reference/qa-logs/matrix/smoke3/MuError.log",
        "docs/reference/qa-logs/net-test.log",
        "docs/reference/qa-logs/qa-stack.out",
        "docs/reference/qa-logs/red508-local.txt",
        "docs/reference/qa-logs/red508-rerun.txt",
        "docs/reference/qa-logs/runs1/move6.txt",
        "docs/reference/qa-logs/runs1/move8.txt",
        "docs/reference/qa-logs/runs1/touch3.txt",
        "docs/reference/qa-logs/runs1/touch4.txt",
        "docs/reference/qa-logs/runs1/touch5.txt",
        "docs/reference/qa-logs/runs1/touch6.txt",
        "docs/reference/qa-logs/runs1/touch7.txt",
        "docs/reference/qa-logs/runs1/touch8.txt",
        "docs/reference/qa-logs/runs2/move2.txt",
        "docs/reference/qa-logs/runs4/move1.txt",
        "docs/reference/qa-logs/runs4/move2.txt",
        "docs/reference/qa-logs/runs4/move3.txt",
        "docs/reference/qa-logs/runs5/other.txt",
        "docs/reference/qa-logs/s9-art-509/A.MuError.log",
        "docs/reference/qa-logs/s9-art-509/B.MuError.log",
        "docs/reference/qa-logs/s9-art-509/C.MuError.log",
        "docs/reference/qa-logs/s9-art-509/D.MuError.log",
        "docs/reference/qa-logs/s9-art-509/E.MuError.log",
        "docs/reference/qa-logs/s9-art-509/auditC.txt",
        "docs/reference/qa-logs/s9-art-509/auditD.txt",
        "docs/reference/qa-logs/s9-art-509/b0.txt",
        "docs/reference/qa-logs/s9-art-509/b1.txt",
        "docs/reference/qa-logs/s9-art-509/c.txt",
        "docs/reference/qa-logs/s9-art-509/ch.txt",
        "docs/reference/qa-logs/s9-art-509/chat.txt",
        "docs/reference/qa-logs/s9-art-509/d0.txt",
        "docs/reference/qa-logs/s9-art-509/d1.txt",
        "docs/reference/qa-logs/s9-art-509/dbg.txt",
        "docs/reference/qa-logs/s9-art-509/e0.txt",
        "docs/reference/qa-logs/s9-art-509/e1.txt",
        "docs/reference/qa-logs/s9-art-509/o.txt",
        "docs/reference/qa-logs/s9-art-509/s.txt",
        "docs/reference/qa-logs/s9-art-509/sc.txt",
        "docs/reference/qa-logs/s9-art-509/sh.txt",
        "docs/reference/qa-logs/s9-art-509/shop.txt",
        "docs/reference/qa-logs/s9-art-509/shotsC.txt",
        "docs/reference/qa-logs/s9-art-509/shotsD.txt",
        "docs/reference/qa-logs/s9-art-509/shotsE.txt",
        "docs/reference/qa-logs/s9-art-509/shotsEW.txt",
        "docs/reference/qa-logs/s9-art-509/shotsG.txt",
        "docs/reference/qa-logs/s9-art-509/shotsH.txt",
        "docs/reference/qa-logs/s9-art-509/shotsHW.txt",
        "docs/reference/qa-logs/s9-art-509/shotsJ.txt",
        "docs/reference/qa-logs/s9-art-509/shotsJW.txt",
        "docs/reference/qa-logs/s9-art-509/shw.txt",
        "docs/reference/qa-logs/s9-art-509/sk.txt",
        "docs/reference/qa-logs/s9-art-509/st.txt",
        "docs/reference/qa-logs/s9-art-509/stor.txt",
        "docs/reference/qa-logs/s9-art-509/stor2.txt",
        "docs/reference/qa-logs/s9-art-509/stw.txt",
        "docs/reference/qa-logs/s9-data-509/e1.txt",
        "docs/reference/qa-logs/s9-data-509/e10.txt",
        "docs/reference/qa-logs/s9-data-509/e2.txt",
        "docs/reference/qa-logs/s9-data-509/e3.txt",
        "docs/reference/qa-logs/s9-data-509/e4.txt",
        "docs/reference/qa-logs/s9-data-509/e5.txt",
        "docs/reference/qa-logs/s9-data-509/e6.txt",
        "docs/reference/qa-logs/s9-data-509/e7.txt",
        "docs/reference/qa-logs/s9-data-509/e8.txt",
        "docs/reference/qa-logs/s9-data-509/e9.txt",
        "docs/reference/qa-logs/s9-data-509/m1.txt",
        "docs/reference/qa-logs/s9-data-509/n1.txt",
        "docs/reference/qa-logs/s9-data-509/n2.txt",
        "docs/reference/qa-logs/s9-data-509/n4.txt",
        "docs/reference/qa-logs/s9-data-509/n5.txt",
        "docs/reference/qa-logs/s9-data-509/n6.txt",
        "docs/reference/qa-logs/s9-data-509/n7.txt",
        "docs/reference/qa-logs/s9-data-509/n9.txt",
        "docs/reference/qa-logs/s9-data-509/p1.txt",
        "docs/reference/qa-logs/s9-data-509/p2.txt",
        "docs/reference/qa-logs/s9-data-509/p3.txt",
        "docs/reference/qa-logs/s9-data-509/p4.txt",
        "docs/reference/qa-logs/s9-data-509/p5.txt",
        "docs/reference/qa-logs/s9-data-509/p6.txt",
        "docs/reference/qa-logs/s9-data-509/p7.txt",
        "docs/reference/qa-logs/s9-data-509/rmus.txt",
        "docs/reference/qa-logs/s9-data-509/rsel.txt",
        "docs/reference/qa-logs/s9-data-509/rto9.txt",
        "docs/reference/qa-logs/s9-data-509/sel.txt",
        "docs/reference/qa-logs/s9-data-509/t.txt",
        "docs/reference/qa-logs/t0.txt",
        "docs/reference/qa-logs/trk/items/i138.json",
        "docs/reference/qa-logs/trk2/items/i129.json",
        "docs/reference/qa-logs/trk2/items/i135.json",
        "docs/reference/qa-logs/trk2/items/i138.json",
        "docs/reference/qa-logs/trk2/items/i140.json",
        "docs/reference/qa-logs/web-unit-509.txt",
        "docs/reference/qa-logs/wf/job-144156181723.log",
        "docs/reference/qa-logs/wf/job-144166627837.log",
        "docs/reference/qa-logs/wf/job-144171450791.log",
    };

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
            "var expected = Convert.FromBase64String(\"xBAgKYU7zdtM9gQ+FiM1xT9gyNZEAkY"),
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

    private static readonly ScopedTokenHashEntry[] RequiredScopedCoincidentalTokenHashes =
    [
        ScopedTokenHashEntry.FromSha256Hex(
            "mobile/android/app/src/main/AndroidManifest.xml",
            "2588f788f5e11078f4b8566cf1a79d44b27479fd06467c7944df9dcd62f14b45"),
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
        new("client/web/launcher-tests/PerOsUpgradeCompatibilityTests.cs", string.Concat("C:", "\\Games\\HNMO\\runtime\\win-x64\\dotnet.exe")),
        new("client/web/launcher-tests/SignedUpdateTests.cs", string.Concat("C:", "/Windows/win.ini")),
        new("client/web/launcher-tests/StartingPageTests.cs", string.Concat("C:", "\\secret\\initdb.exe")),
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("C:", "\\Games\\HNMO\\")),
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("c:", "\\games\\hnmo")),
        new("client/web/tests/auto-errors.test.mjs", string.Concat("/home/", "private-name.js")),
        new("client/web/tests/e2e/crash-watch.spec.ts", string.Concat("'C:", "\\\\'")),
        new("client/web/tests/launchers.test.mjs", string.Concat("C:", "\\\\Program Files\\\\Git\\\\bin\\\\bash.exe")),
        new("client/web/tests/r2-upload.test.mjs", string.Concat("C:", "\\\\Program Files\\\\Git\\\\bin\\\\bash.exe")),
        new("client/web/tools/hnmo/smoke-security-obfuscated.py", string.Concat("C:", "\\Program Files\\nodejs\\node.exe")),
        new("client/web/tools/test_update_manifest.py", string.Concat("C:", "\\\\Users\\\\x")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\Games\\HNMO\\game\\HNMO-game.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\Users\\player\\")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\\\Users\\\\player\\\\")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("C:", "\\Users\\<redacted>\\AppData\\Local\\HNMO\\client.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", string.Concat("file:///C:", "/secret.png")),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", string.Concat("C:", "\\games\\Main.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", string.Concat("C:", "/games/user/Main.exe")),
        new("server/tests/HNMO.ClientLauncher.Tests/ServerLogoLoaderTests.cs", string.Concat("file:///C:", "/secret.png")),
        new("server/tests/HNMO.Tests/AutoErrorHardeningTest.cs", string.Concat("/home/", "PrivateName")),
        new("server/tests/HNMO.Tests/AutoErrorReportsTest.cs", string.Concat("/home/", "PrivateName")),
        new("server/tests/HNMO.Tests/HostSettingsTests.cs", string.Concat("C:", "\\\\Windows")),
        new("server/tests/HNMO.Web.Tests/Localization/HardcodedUiTextScanner.cs", string.Concat("C:", "\\\\MuServer")),

        // (d) Windows system font fallback, third-party stb comment examples & vendored minified loader
        new("client/src/ThirdParty/stb/stb_truetype.h", string.Concat("c:", "/windows/fonts/times.ttf")),
        new("client/src/ThirdParty/stb/stb_truetype.h", string.Concat("c:", "/windows/fonts/arialbd.ttf")),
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

        // Removed on sibling docs/108-k5-strip-github-links (kept transitional until merged)
        new("docs/plans/developer-hub-2026-11-20.md", string.Concat(HandleName, "/hnmo-hosts")),
        new("docs/plans/developer-hub-2026-11-20.md", string.Concat(HandleName, "/hnmobug")),
        new("docs/reference/qa-reports/audit-bridge-readiness.md", string.Concat(HandleName, "/HNMO")),
        new("docs/reference/qa-reports/packaging-status.md", string.Concat(HandleName, "/HNMO")),
    ];

    private static readonly Regex[] PinnedQaLogAllowedLinePatterns =
    [
        new(string.Concat("/ho", "me/runner/"), RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"D:(?:\\|/)a(?:\\|/)HNMO(?:\\|/)", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"C:(?:\\\\|\\|/)Program Files", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"C:(?:\\\\|\\|/)Windows", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"C:(?:\\\\|\\|/)hnmo test \(1\)", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new($@"C:(?:\\\\|\\|/)Users(?:\\\\|\\|/)(?:{HandleName}|nguye)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(string.Concat("/Us", "ers/nguye/"), RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(
            $@"(?:[A-Za-z]:(?:\\\\|\\|/))?(?<![A-Za-z0-9]){WorkspaceWord}(?:\\\\|\\|/)(?:{string.Join('|', DesktopWorktreeMarker, S9ArtWorktreeMarker, QaI135Marker, QaI129Marker, BenchAWorktreeMarker, DemoWorktreeMarker, BalloonWorktreeMarker, WinWorktreeMarker, FreshWorktreeMarker, BuildWorktreeMarker, RefWorktreeMarker, ClaudeDesktopWorktreeMarker)})(?![A-Za-z0-9])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new($@"\.\.\\\.\.\\\.\.\\{QaI135Marker}\\", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"D:(?:\\\\|\\)MuOnline(?:\\\\|\\)(?:gonogo-508-509-2026-12-03|claude-takeover-2026-12-03)\.md", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new($@"(?<![A-Za-z0-9]){HandleName}/HNMO", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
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
        var requiredScopedTokenCounts = new int[RequiredScopedCoincidentalTokenHashes.Length];

        var pathViolations = new List<string>();
        var contentViolations = new List<string>();

        foreach (var file in files)
        {
            if (ContainsBannedSequence(file.RelativePath))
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

            if (file.HasTextContent)
            {
                contentViolations.AddRange(
                    ScanLinesForBannedSequence(
                        file.RelativePath,
                        file.Lines,
                        RequiredOpaquePayloadAllowList,
                        requiredOpaqueCounts,
                        requiredTokenCounts,
                        requiredScopedTokenCounts));
            }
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
        var unusedScopedTokens = RequiredScopedCoincidentalTokenHashes
            .Where((_, idx) => requiredScopedTokenCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} (sha256:{e.TokenSha256Hex.AsSpan(0, 12)})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(pathViolations, Is.Empty, "Banned vendor filenames found:\n" + string.Join('\n', pathViolations));
            Assert.That(contentViolations, Is.Empty, "Banned vendor content found:\n" + string.Join('\n', contentViolations));
            Assert.That(unusedPaths, Is.Empty, "Required vendor path allowlist matched nothing:\n" + string.Join('\n', unusedPaths));
            Assert.That(unusedOpaque, Is.Empty, "Required opaque payload allowlist matched nothing:\n" + string.Join('\n', unusedOpaque));
            Assert.That(unusedTokens, Is.Empty, "Required coincidental token allowlist matched nothing:\n" + string.Join('\n', unusedTokens));
            Assert.That(unusedScopedTokens, Is.Empty, "Required scoped coincidental token allowlist matched nothing:\n" + string.Join('\n', unusedScopedTokens));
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
        var pinnedQaLogCounts = PinnedQaLogLocalPathFiles.ToDictionary(p => p, _ => 0, StringComparer.OrdinalIgnoreCase);
        var qaRuleCounts = new int[PinnedQaLogAllowedLinePatterns.Length];
        var violations = new List<string>();

        foreach (var file in files)
        {
            if (CollectLocalPathMatchSpans(file.RelativePath).Count > 0)
            {
                violations.Add($"{file.RelativePath}: local path or personal handle in filename");
            }

            if (!file.HasTextContent)
            {
                continue;
            }

            violations.AddRange(
                ScanFileForLocalPaths(
                    file.RelativePath,
                    file.Lines,
                    RequiredLocalPathAllowEntries,
                    requiredCounts,
                    TransitionalLocalPathAllowEntries,
                    PinnedQaLogLocalPathFiles,
                    pinnedQaLogCounts,
                    qaRuleCounts));
        }

        var unusedRequired = RequiredLocalPathAllowEntries
            .Where((_, idx) => requiredCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} ({e.RequiredSubstring})")
            .ToList();
        var unusedPinned = pinnedQaLogCounts
            .Where(kvp => kvp.Value == 0)
            .Select(kvp => kvp.Key)
            .ToList();
        var unusedQaRules = PinnedQaLogAllowedLinePatterns
            .Where((_, idx) => qaRuleCounts[idx] == 0)
            .Select(r => r.ToString())
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(
                PinnedQaLogLocalPathFiles.All(p => p.StartsWith(FrozenArchivePrefix, StringComparison.Ordinal)),
                Is.True,
                "All pinned archive local-path entries must reside under docs/reference/qa-logs/.");
            Assert.That(violations, Is.Empty, "Unexpected local paths or handles found:\n" + string.Join('\n', violations));
            Assert.That(unusedRequired, Is.Empty, "Required local-path allowlist entries matched nothing:\n" + string.Join('\n', unusedRequired));
            Assert.That(unusedPinned, Is.Empty, "Pinned qa-logs local-path exemptions matched nothing (remove stale entries):\n" + string.Join('\n', unusedPinned));
            Assert.That(unusedQaRules, Is.Empty, "Pinned qa-logs historical line rules matched nothing (remove stale patterns):\n" + string.Join('\n', unusedQaRules));
        });
    }

    /// <summary>Ensures bundled world-editor outputs and build script do not retain ancestor traversals or worktree paths.</summary>
    [Test]
    public void BundledWorldEditorHasNoAncestorTraversalOrWorktreePaths()
    {
        var repoRoot = FindRepoRoot();
        var bundlePath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "wwwroot", "js", "world-editor.js");
        Assert.That(File.Exists(bundlePath), Is.True, $"Expected world-editor bundle at {bundlePath}");

        var bundleLines = File.ReadAllLines(bundlePath);
        var bannerViolations = new List<string>();
        for (var i = 0; i < bundleLines.Length; i++)
        {
            var line = bundleLines[i];
            if (!line.StartsWith("// ", StringComparison.Ordinal) || line.StartsWith("//# ", StringComparison.Ordinal))
            {
                continue;
            }

            if (BundledModuleAncestorTraversalRegex.IsMatch(line) || CollectLocalPathMatchSpans(line).Count > 0)
            {
                bannerViolations.Add($"world-editor.js:{i + 1}: {line.Trim()}");
            }
        }

        var mapPath = bundlePath + ".map";
        var mapViolations = new List<string>();
        if (File.Exists(mapPath))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(mapPath));
            if (doc.RootElement.TryGetProperty("sourceRoot", out var sourceRoot)
                && sourceRoot.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrEmpty(sourceRoot.GetString()))
            {
                mapViolations.Add($"world-editor.js.map sourceRoot must be empty, found: {sourceRoot.GetString()}");
            }

            if (doc.RootElement.TryGetProperty("sources", out var sources)
                && sources.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var srcElem in sources.EnumerateArray())
                {
                    var src = srcElem.GetString() ?? string.Empty;
                    if (src.Contains("../", StringComparison.Ordinal)
                        || src.Contains("..\\", StringComparison.Ordinal)
                        || CollectLocalPathMatchSpans(src).Count > 0)
                    {
                        mapViolations.Add($"world-editor.js.map source leaks traversal or local path: {src}");
                    }
                }
            }
        }

        var buildScriptPath = Path.Combine(repoRoot, "client", "web", "tools", "build-world-editor.mjs");
        Assert.That(File.Exists(buildScriptPath), Is.True, $"Expected build script at {buildScriptPath}");
        var buildScript = File.ReadAllText(buildScriptPath);

        Assert.Multiple(() =>
        {
            Assert.That(bannerViolations, Is.Empty, "Unexpected traversal or local path in world-editor.js banners:\n" + string.Join('\n', bannerViolations));
            Assert.That(mapViolations, Is.Empty, "Unexpected traversal or local path in world-editor.js.map:\n" + string.Join('\n', mapViolations));
            Assert.That(buildScript, Does.Contain("absWorkingDir"));
            Assert.That(buildScript, Does.Contain("preserveSymlinks"));
            Assert.That(buildScript, Does.Contain("normalizeBundleSourcePath"));
        });
    }

    /// <summary>Negative control: standalone and prefixed/suffixed vendor sequence must fail.</summary>
    [Test]
    public void ScanFailsOnStandaloneOrPrefixedBannedSequence_NegativeControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var seq = CreateSyntheticBannedTestSequence();
        var upperSeq = seq.ToUpperInvariant();
        var mixedSeq = $"{char.ToUpperInvariant(seq[0])}{seq[1..]}";

        var lines = new[]
        {
            $"/// <summary>Legacy {seq} helper</summary>",
            $"/// (<c>{upperSeq}_SkillList.xml</c>)",
            $"// foo_{mixedSeq}.ini",
        };

        var violations = ScanLinesForBannedSequence(
            "server/src/Example.cs",
            lines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);

        Assert.That(violations, Has.Count.EqualTo(3));
    }

    /// <summary>Control: SHA-256 banned sequence matcher detects any casing without matching non-contiguous letters.</summary>
    [Test]
    public void BannedSequenceSha256MatcherHandlesCaseAndBoundaries_Control()
    {
        var seq = CreateSyntheticBannedTestSequence();
        var upperSeq = seq.ToUpperInvariant();
        var mixedSeq = $"{char.ToUpperInvariant(seq[0])}{seq[1..]}";

        Assert.Multiple(() =>
        {
            Assert.That(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seq))), Is.EqualTo(BannedVendorSequenceSha256Hex));
            Assert.That(ContainsBannedSequence(seq), Is.True);
            Assert.That(ContainsBannedSequence(upperSeq), Is.True);
            Assert.That(ContainsBannedSequence(mixedSeq), Is.True);
            Assert.That(ContainsBannedSequence($"New{mixedSeq}Helper"), Is.True);
            Assert.That(ContainsBannedSequence($"{seq[0]}_{seq[1]}_{seq[2]}"), Is.False);
            Assert.That(ContainsBannedSequence(seq.AsSpan(0, 2)), Is.False);
            Assert.That(ContainsBannedSequence("clean_identifier"), Is.False);
        });
    }

    /// <summary>Negative control: unallowlisted identifiers containing the banned sequence must fail.</summary>
    [Test]
    public void ScanFailsOnUnallowlistedIdentifierContainingBannedSequence_NegativeControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var seq = CreateSyntheticBannedTestSequence();

        var lines = new[]
        {
            $"public class New{seq}Helper {{ }}",
            $"<fig_{seq}_caption>test</fig_{seq}_caption>",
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
        var seq = CreateSyntheticBannedTestSequence();
        var badPath = $"docs/example_{seq}.md";
        var isAllowed = RequiredAllowedVendorPaths.Any(
            p => string.Equals(p, badPath, StringComparison.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(ContainsBannedSequence(badPath), Is.True);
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
            string.Concat("// ../../../", FreshWorktreeMarker, "/client/web/node_modules/three/build/three.module.js"),
            string.Concat("worktree ", "HNMO-", "custom123"),
            string.Concat("HNMO-", "108-hygiene/server/src/App.cs"),
            // Appending an unallowlisted path onto an allowlisted line must still fail
            string.Concat("C:", "/vcpkg and ", "D:", "\\Users\\alice\\leak"),
        };

        var violations = ScanLinesForLocalPaths(
            "client/.github/workflows/ci.yml",
            lines,
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries);

        Assert.That(violations, Has.Count.EqualTo(11));
    }

    /// <summary>Positive control: explicitly allowlisted coincidental tokens and PII redaction regexes must pass.</summary>
    [Test]
    public void ScanAllowsExplicitlyAllowlistedTokens_PositiveControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var scopedCounts = new int[RequiredScopedCoincidentalTokenHashes.Length];
        var localCounts = new int[RequiredLocalPathAllowEntries.Length];
        var androidConfigAttr = CreateSyntheticAllowedAndroidAttributeToken();

        var vendorLines = new[]
        {
            string.Concat("<", "fi", "gcaption>preview</", "fi", "gcaption>"),
            string.Concat("var ctx = ", "confi", "gContext;"),
            string.Concat("const u = ", "ori", "gCreateUrl;"),
            string.Concat("struct ", "MuHelperConfi", "gChecks checks;"),
        };
        var manifestLines = new[]
        {
            $"android:{androidConfigAttr}=\"orientation|screenSize\"",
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
            tokenCounts,
            scopedCounts);
        var manifestViolations = ScanLinesForBannedSequence(
            "mobile/android/app/src/main/AndroidManifest.xml",
            manifestLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts,
            scopedCounts);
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
            Assert.That(scopedCounts[0], Is.EqualTo(1));
            Assert.That(localViolations, Is.Empty);
        });
    }

    /// <summary>Control: exact Android manifest attribute is allowed only in AndroidManifest.xml and rejected in any other file or mutated form.</summary>
    [Test]
    public void ScanAllowsExactAndroidManifestAttributeAndRejectsMisuse_Control()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var scopedCounts = new int[RequiredScopedCoincidentalTokenHashes.Length];
        var androidConfigAttr = CreateSyntheticAllowedAndroidAttributeToken();
        var seq = CreateSyntheticBannedTestSequence();

        var allowedManifestLines = new[]
        {
            $"android:{androidConfigAttr}=\"orientation|keyboardHidden|screenSize\"",
        };
        var wrongFileLines = new[]
        {
            $"android:{androidConfigAttr}=\"orientation\"",
        };
        var mutatedTokenInManifestLines = new[]
        {
            $"android:custom_{androidConfigAttr}=\"orientation\"",
            $"android:{androidConfigAttr}Extra=\"orientation\"",
            $"android:{androidConfigAttr.ToUpperInvariant()}=\"orientation\"",
            $"android:{androidConfigAttr}=\"{seq}\"",
        };

        var allowedViolations = ScanLinesForBannedSequence(
            "mobile/android/app/src/main/AndroidManifest.xml",
            allowedManifestLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts,
            scopedCounts);
        var wrongFileViolations = ScanLinesForBannedSequence(
            "server/src/Example.cs",
            wrongFileLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts,
            scopedCounts);
        var mutatedViolations = ScanLinesForBannedSequence(
            "mobile/android/app/src/main/AndroidManifest.xml",
            mutatedTokenInManifestLines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts,
            scopedCounts);

        Assert.Multiple(() =>
        {
            Assert.That(allowedViolations, Is.Empty);
            Assert.That(scopedCounts[0], Is.EqualTo(2));
            Assert.That(wrongFileViolations, Has.Count.EqualTo(1));
            Assert.That(mutatedViolations, Has.Count.EqualTo(4));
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

    /// <summary>Control: git ls-files ignores untracked local files and scans tracked out/dist/bin/dependencies/ThirdParty files.</summary>
    [Test]
    public void CollectTextFilesViaGitLsFilesIgnoresUntrackedFilesAndScansSubfolders_Control()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo-hygiene-git-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            RunGit(tmpDir, ["init", "-q"]);
            RunGit(tmpDir, ["config", "user.name", "Hygiene Test"]);
            RunGit(tmpDir, ["config", "user.email", "hygiene@example.invalid"]);

            var seq = CreateSyntheticBannedTestSequence();
            WriteTestFile(tmpDir, "docs/clean.md", "# Clean\n");
            WriteTestFile(tmpDir, "server/src/Clean.cs", "namespace Clean;\n");
            WriteTestFile(tmpDir, "server/src/out/TrackedOut.cs", $"// {seq}_SkillList.xml\n");
            WriteTestFile(tmpDir, "client/web/dist/TrackedDist.ts", string.Concat("// D:", "\\", WorkspaceWord, "\\leak\n"));
            WriteTestFile(tmpDir, "server/src/bin/TrackedBin.cs", "// clean bin\n");
            WriteTestFile(tmpDir, "client/src/dependencies/TrackedDep.h", "// clean dep\n");
            WriteTestFile(tmpDir, "client/src/ThirdParty/TrackedTp.h", "// clean third party\n");

            RunGit(tmpDir, ["add", "."]);

            // Untracked local temp files with leaks must not appear in CollectTextFiles.
            WriteTestFile(tmpDir, "docs/untracked_local.md", string.Concat("D:", "\\", WorkspaceWord, "\\untracked\n"));
            WriteTestFile(tmpDir, $"server/src/untracked_{seq}.cs", $"// {seq}_SkillList.xml\n");

            var collected = CollectTextFiles(tmpDir);
            var paths = collected.Select(f => f.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
            var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
            var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
            var pinnedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var vendorHits = collected.SelectMany(
                f => ScanLinesForBannedSequence(f.RelativePath, f.Lines, RequiredOpaquePayloadAllowList, opaqueCounts, tokenCounts)).ToList();
            var localHits = collected.SelectMany(
                f => ScanFileForLocalPaths(f.RelativePath, f.Lines, RequiredLocalPathAllowEntries, requiredCounts, TransitionalLocalPathAllowEntries, new HashSet<string>(), pinnedCounts)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(paths, Does.Contain("docs/clean.md"));
                Assert.That(paths, Does.Contain("server/src/out/TrackedOut.cs"));
                Assert.That(paths, Does.Contain("client/web/dist/TrackedDist.ts"));
                Assert.That(paths, Does.Contain("server/src/bin/TrackedBin.cs"));
                Assert.That(paths, Does.Contain("client/src/dependencies/TrackedDep.h"));
                Assert.That(paths, Does.Contain("client/src/ThirdParty/TrackedTp.h"));
                Assert.That(paths, Does.Not.Contain("docs/untracked_local.md"));
                Assert.That(paths, Does.Not.Contain($"server/src/untracked_{seq}.cs"));
                Assert.That(vendorHits, Has.Count.EqualTo(1));
                Assert.That(vendorHits[0], Does.StartWith("server/src/out/TrackedOut.cs:1:"));
                Assert.That(localHits, Has.Count.EqualTo(1));
                Assert.That(localHits[0], Does.StartWith("client/web/dist/TrackedDist.ts:1:"));
            });
        }
        finally
        {
            DeleteDirectoryForce(tmpDir);
        }
    }

    /// <summary>Negative control: unpinned files added under docs/reference/qa-logs/ must fail local-path checks, while stale pinned entries must be caught.</summary>
    [Test]
    public void ScanFailsOnUnpinnedQaLogLocalPath_NegativeControl()
    {
        var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
        var pinnedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "docs/reference/qa-logs/pinned-legacy.log",
            "docs/reference/qa-logs/pinned-clean-stale.log",
        };
        var pinnedCounts = pinnedSet.ToDictionary(p => p, _ => 0, StringComparer.OrdinalIgnoreCase);

        var unpinnedViolations = ScanFileForLocalPaths(
            "docs/reference/qa-logs/new-pr-check.log",
            [string.Concat("D:", "\\", WorkspaceWord, "\\new-leak.log")],
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries,
            pinnedSet,
            pinnedCounts);
        var pinnedWithLeakViolations = ScanFileForLocalPaths(
            "docs/reference/qa-logs/pinned-legacy.log",
            [string.Concat("D:", "\\", WorkspaceWord, "\\", DesktopWorktreeMarker, "\\old.log")],
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries,
            pinnedSet,
            pinnedCounts);
        var pinnedCleanViolations = ScanFileForLocalPaths(
            "docs/reference/qa-logs/pinned-clean-stale.log",
            ["all clean now"],
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries,
            pinnedSet,
            pinnedCounts);

        Assert.Multiple(() =>
        {
            Assert.That(unpinnedViolations, Has.Count.EqualTo(1));
            Assert.That(pinnedWithLeakViolations, Is.Empty);
            Assert.That(pinnedCleanViolations, Is.Empty);
            Assert.That(pinnedCounts["docs/reference/qa-logs/pinned-legacy.log"], Is.EqualTo(1));
            Assert.That(pinnedCounts["docs/reference/qa-logs/pinned-clean-stale.log"], Is.EqualTo(0));
        });
    }

    /// <summary>Negative control: docs/reference/qa-logs/ files are never exempted from banned vendor sequence scans.</summary>
    [Test]
    public void ScanFailsOnBannedVendorSequenceInsideQaLogs_NegativeControl()
    {
        var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
        var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        var seq = CreateSyntheticBannedTestSequence();
        var lines = new[] { $"// legacy {seq}_SkillList.xml output" };

        var violations = ScanLinesForBannedSequence(
            "docs/reference/qa-logs/pinned-legacy.log",
            lines,
            RequiredOpaquePayloadAllowList,
            opaqueCounts,
            tokenCounts);

        Assert.That(violations, Has.Count.EqualTo(1));
    }

    /// <summary>Negative control: appending a new unpinned local path or handle onto an existing pinned qa-log file must still fail.</summary>
    [Test]
    public void ScanFailsWhenNewLeakAppendedToPinnedQaLog_NegativeControl()
    {
        var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
        var pinnedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "docs/reference/qa-logs/README.md",
        };
        var pinnedCounts = pinnedSet.ToDictionary(p => p, _ => 0, StringComparer.OrdinalIgnoreCase);

        var violations = ScanFileForLocalPaths(
            "docs/reference/qa-logs/README.md",
            [
                string.Concat("D:", "\\", WorkspaceWord, "\\", DesktopWorktreeMarker, "\\logs\\run.log"),
                string.Concat("C:", "\\Users\\alice\\new-appended-secret.txt"),
                string.Concat("ping @", HandleName),
            ],
            RequiredLocalPathAllowEntries,
            requiredCounts,
            TransitionalLocalPathAllowEntries,
            pinnedSet,
            pinnedCounts);

        Assert.That(violations, Has.Count.EqualTo(2));
    }

    /// <summary>Control: binary-extension and NUL-byte files still have their filenames checked while skipping binary payload content.</summary>
    [Test]
    public void CollectTextFilesChecksBinaryAndNulFilenamesWhileSkippingBinaryPayloads_Control()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo-hygiene-bin-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            RunGit(tmpDir, ["init", "-q"]);
            RunGit(tmpDir, ["config", "user.name", "Hygiene Test"]);
            RunGit(tmpDir, ["config", "user.email", "hygiene@example.invalid"]);

            WriteTestFile(tmpDir, "docs/clean.md", "# clean\n");
            WriteTestFile(tmpDir, "server/src/Clean.cs", "namespace Clean;\n");

            var seq = CreateSyntheticBannedTestSequence();
            var cleanPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }
                .Concat(Encoding.UTF8.GetBytes(string.Concat("// ", seq, "_payload D:", "\\", WorkspaceWord, "\\bin")))
                .ToArray();
            var badVendorPngPath = Path.Combine(tmpDir, "client", "web", "public", $"bad_{seq}_icon.png");
            Directory.CreateDirectory(Path.GetDirectoryName(badVendorPngPath)!);
            File.WriteAllBytes(badVendorPngPath, cleanPng);

            var cleanBinPngPath = Path.Combine(tmpDir, "client", "web", "public", "icon.png");
            File.WriteAllBytes(cleanBinPngPath, cleanPng);

            var badLocalPngPath = Path.Combine(tmpDir, "docs", $"{WorkspaceWord}_shot.png");
            File.WriteAllBytes(badLocalPngPath, cleanPng);

            var badNulDatPath = Path.Combine(tmpDir, "docs", $"nul_{seq}_blob.dat");
            File.WriteAllBytes(badNulDatPath, cleanPng);

            RunGit(tmpDir, ["add", "."]);

            var collected = CollectTextFiles(tmpDir);
            var byPath = collected.ToDictionary(f => f.RelativePath, StringComparer.OrdinalIgnoreCase);

            var vendorPathHits = collected
                .Where(f => ContainsBannedSequence(f.RelativePath))
                .Select(f => f.RelativePath)
                .ToList();
            var localPathHits = collected
                .Where(f => CollectLocalPathMatchSpans(f.RelativePath).Count > 0)
                .Select(f => f.RelativePath)
                .ToList();

            var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
            var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
            var vendorContentHits = collected
                .Where(f => f.HasTextContent)
                .SelectMany(f => ScanLinesForBannedSequence(f.RelativePath, f.Lines, RequiredOpaquePayloadAllowList, opaqueCounts, tokenCounts))
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(byPath.ContainsKey("client/web/public/icon.png"), Is.True);
                Assert.That(byPath["client/web/public/icon.png"].HasTextContent, Is.False);
                Assert.That(byPath[$"client/web/public/bad_{seq}_icon.png"].HasTextContent, Is.False);
                Assert.That(byPath[$"docs/{WorkspaceWord}_shot.png"].HasTextContent, Is.False);
                Assert.That(byPath[$"docs/nul_{seq}_blob.dat"].HasTextContent, Is.False);
                Assert.That(vendorPathHits, Is.EquivalentTo(new[]
                {
                    $"client/web/public/bad_{seq}_icon.png",
                    $"docs/nul_{seq}_blob.dat",
                }));
                Assert.That(localPathHits, Is.EquivalentTo(new[]
                {
                    $"docs/{WorkspaceWord}_shot.png",
                }));
                Assert.That(vendorContentHits, Is.Empty);
            });
        }
        finally
        {
            DeleteDirectoryForce(tmpDir);
        }
    }

    private static List<string> ScanLinesForBannedSequence(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> requiredOpaqueAllowList,
        int[] requiredOpaqueCounts,
        IDictionary<string, int> requiredTokenCounts,
        int[]? requiredScopedTokenCounts = null)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!ContainsBannedSequence(line))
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
                if (!ContainsBannedSequence(token))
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

                if (IsScopedTokenAllowed(relPath, token, requiredScopedTokenCounts))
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

    private static bool IsScopedTokenAllowed(string relPath, string token, int[]? requiredScopedTokenCounts)
    {
        if (RequiredScopedCoincidentalTokenHashes.Length == 0)
        {
            return false;
        }

        var byteCount = Encoding.UTF8.GetByteCount(token);
        Span<byte> tokenBytes = byteCount <= 256 ? stackalloc byte[byteCount] : new byte[byteCount];
        Encoding.UTF8.GetBytes(token, tokenBytes);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(tokenBytes, digest);

        for (var i = 0; i < RequiredScopedCoincidentalTokenHashes.Length; i++)
        {
            var entry = RequiredScopedCoincidentalTokenHashes[i];
            if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                && digest.SequenceEqual(entry.TokenSha256Bytes))
            {
                if (requiredScopedTokenCounts is not null)
                {
                    requiredScopedTokenCounts[i]++;
                }

                return true;
            }
        }

        return false;
    }

    private static bool ContainsBannedSequence(ReadOnlySpan<char> text)
    {
        if (text.Length < 3)
        {
            return false;
        }

        Span<byte> window = stackalloc byte[3];
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        for (var i = 0; i <= text.Length - 3; i++)
        {
            var l0 = ToLowerAsciiLetter(text[i]);
            if (l0 < 0)
            {
                continue;
            }

            var l1 = ToLowerAsciiLetter(text[i + 1]);
            if (l1 < 0)
            {
                i += 1;
                continue;
            }

            var l2 = ToLowerAsciiLetter(text[i + 2]);
            if (l2 < 0)
            {
                i += 2;
                continue;
            }

            var cacheIndex = ((l0 - 'a') * 26 + (l1 - 'a')) * 26 + (l2 - 'a');
            var cached = Volatile.Read(ref BannedTrigramCache[cacheIndex]);
            if (cached == 0)
            {
                window[0] = (byte)l0;
                window[1] = (byte)l1;
                window[2] = (byte)l2;
                SHA256.HashData(window, digest);
                cached = digest.SequenceEqual(BannedVendorSequenceSha256Bytes) ? (byte)2 : (byte)1;
                Volatile.Write(ref BannedTrigramCache[cacheIndex], cached);
            }

            if (cached == 2)
            {
                return true;
            }
        }

        return false;
    }

    private static int ToLowerAsciiLetter(char ch)
    {
        if (ch >= 'A' && ch <= 'Z')
        {
            return ch + ('a' - 'A');
        }

        if (ch >= 'a' && ch <= 'z')
        {
            return ch;
        }

        return -1;
    }

    // Synthesized via XOR purely for negative-control test fixtures; guard scanning uses only BannedVendorSequenceSha256Hex.
    private static string CreateSyntheticBannedTestSequence() =>
        Encoding.ASCII.GetString(Array.ConvertAll(new byte[] { 0x33, 0x3D, 0x39 }, static b => (byte)(b ^ 0x5A)));

    // Synthesized via XOR purely for scoped Android manifest test fixtures; guard allowlist uses only RequiredScopedCoincidentalTokenHashes.
    private static string CreateSyntheticAllowedAndroidAttributeToken() =>
        Encoding.ASCII.GetString(Array.ConvertAll(
            new byte[] { 0x39, 0x35, 0x34, 0x3C, 0x33, 0x3D, 0x19, 0x32, 0x3B, 0x34, 0x3D, 0x3F, 0x29 },
            static b => (byte)(b ^ 0x5A)));

    private static IReadOnlyList<string> ScanFileForLocalPaths(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> requiredAllowEntries,
        int[] requiredCounts,
        IReadOnlyList<AllowEntry> transitionalAllowEntries,
        ISet<string> pinnedQaLogFiles,
        IDictionary<string, int> pinnedQaLogCounts,
        int[]? qaRuleCounts = null)
    {
        if (pinnedQaLogFiles.Contains(relPath))
        {
            var qaViolations = new List<string>();
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var matchSpans = CollectLocalPathMatchSpans(line);
                if (matchSpans.Count == 0)
                {
                    continue;
                }

                var allowedSpans = new List<(int Start, int End)>();
                for (var j = 0; j < PinnedQaLogAllowedLinePatterns.Length; j++)
                {
                    var pattern = PinnedQaLogAllowedLinePatterns[j];
                    var matchedRule = false;
                    foreach (Match m in pattern.Matches(line))
                    {
                        matchedRule = true;
                        allowedSpans.Add((m.Index, m.Index + m.Length));
                    }

                    if (matchedRule && qaRuleCounts is not null)
                    {
                        qaRuleCounts[j]++;
                    }
                }

                var allCovered = matchSpans.All(
                    span => allowedSpans.Any(allowed => span.Start >= allowed.Start && span.Start < allowed.End));
                if (allCovered)
                {
                    pinnedQaLogCounts[relPath] = pinnedQaLogCounts.TryGetValue(relPath, out var existing) ? existing + 1 : 1;
                }
                else
                {
                    qaViolations.Add($"{relPath}:{i + 1}: {line.Trim()}");
                }
            }

            return qaViolations;
        }

        return ScanLinesForLocalPaths(relPath, lines, requiredAllowEntries, requiredCounts, transitionalAllowEntries);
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

        foreach (Match m in WorktreeMentionRegex.Matches(line))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in WorktreePathTraversalRegex.Matches(line))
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

    private static List<ScannedRepoFile> CollectTextFiles(string repoRoot)
    {
        ValidateRequiredRoots(repoRoot, ["docs", "server/src"]);

        var gitMarkerPath = Path.Combine(repoRoot, ".git");
        if (Directory.Exists(gitMarkerPath) || File.Exists(gitMarkerPath))
        {
            return CollectTrackedTextFilesViaGit(repoRoot);
        }

        return CollectTextFilesFromDiskFallback(repoRoot);
    }

    private static List<ScannedRepoFile> CollectTrackedTextFilesViaGit(string repoRoot)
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
            ?? throw new InvalidOperationException("Failed to start git process for ls-files.");
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var stderr = stderrTask.GetAwaiter().GetResult();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git ls-files -z failed (exit {process.ExitCode}): {stderr.Trim()}");
        }

        var trackedPaths = stdout.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var slots = new ScannedRepoFile?[trackedPaths.Length];
        Parallel.For(
            0,
            trackedPaths.Length,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) },
            i =>
            {
                var relPath = trackedPaths[i].Replace('\\', '/');
                var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullPath) || Directory.Exists(fullPath))
                {
                    return;
                }

                if (BinaryExtensions.Contains(Path.GetExtension(fullPath)) || !TryReadTextLines(fullPath, out var lines))
                {
                    slots[i] = new ScannedRepoFile(relPath, [], HasTextContent: false);
                    return;
                }

                slots[i] = new ScannedRepoFile(relPath, lines, HasTextContent: true);
            });

        var results = new List<ScannedRepoFile>(trackedPaths.Length);
        foreach (var item in slots)
        {
            if (item is not null)
            {
                results.Add(item);
            }
        }

        return results;
    }

    private static List<ScannedRepoFile> CollectTextFilesFromDiskFallback(string repoRoot)
    {
        var results = new List<ScannedRepoFile>();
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
                if (string.Equals(relPath, ".git", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(file);
                if (BinaryExtensions.Contains(ext) || !TryReadTextLines(file, out var lines))
                {
                    results.Add(new ScannedRepoFile(relPath, [], HasTextContent: false));
                    continue;
                }

                results.Add(new ScannedRepoFile(relPath, lines, HasTextContent: true));
            }
        }

        return results;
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

    private sealed record ScopedTokenHashEntry(string RelativePath, string TokenSha256Hex, byte[] TokenSha256Bytes)
    {
        public static ScopedTokenHashEntry FromSha256Hex(string relativePath, string tokenSha256Hex) =>
            new(relativePath, tokenSha256Hex, Convert.FromHexString(tokenSha256Hex));
    }

    private sealed record ScannedRepoFile(string RelativePath, string[] Lines, bool HasTextContent);
}
