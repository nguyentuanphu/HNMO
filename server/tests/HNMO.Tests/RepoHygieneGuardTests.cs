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

    private static readonly string HandleName = string.Concat("nguyen", "tuan", "phu");
    private static readonly string SecondNameHandle = string.Concat("tuan", "phu");
    private static readonly string AltHandleName = string.Concat("H", "Nguyen");
    private static readonly string LocalUserAlias = string.Concat("ng", "uye");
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
        string.Concat(@"(?<![A-Za-z0-9])(?:", HandleName, @"|nguyen[._-]", SecondNameHandle, @"(?:@[A-Za-z0-9.-]+)?|", SecondNameHandle, @"|", AltHandleName, @")(?![A-Za-z0-9])"),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string GfxEmbeddedVersion = string.Concat("1.1.", "0.52");
    private static readonly string QaLogClientBuildVersion = Ip4(1, 3, 34, 0);

    private static string Ip4(object a, int b, int c, int d) => string.Concat(a, ".", b, ".", c, ".", d);

    private static readonly Regex BinaryWindowsDrivePathRegex = new(
        string.Concat(@"(?<![A-Za-z0-9_:\\.%~$?^`|{}<>])[A-Za-z]:(?:\\\\|\\|/)(?:[A-Za-z0-9_ .@-]{1,}(?:\\\\|\\|/)[A-Za-z0-9_ .@-]+|(?:Users|", WorkspaceWord, @"|MuOnline|hnmo|Games|repos|home|tmp|build|Program Files|Windows|Documents and Settings)(?![A-Za-z0-9]))"),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex PrivateKeyPemRegex = new(
        @"-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY(?:\s+BLOCK)?-----",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex TokenPrefixSecretRegex = new(
        @"\b(?:gh[pousr]_[A-Za-z0-9_]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{20,}|xox[bpas]-[A-Za-z0-9-]{10,}|[rs]k_live_[A-Za-z0-9]{16,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35})\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex KeyValueSecretRegex = new(
        @"(?<![A-Za-z0-9_.-])[""']?([A-Za-z0-9_.-]{0,64}(?:secret|token|password|passwd|pwd|api_?key|private_?key|access_?key|signing_?key|client_?secret|auth_?key)[A-Za-z0-9_.-]{0,64})[""']?\s*[:=]\s*[""']?([A-Za-z0-9+/=_-]{24,})[""']?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex IgnoredSecretIdentifierSuffixRegex = new(
        @"(?:sha256|hash|digest|path|url|uri|route|prefix|pattern|regex|message|title|label|placeholder|description|error|exception|status|count|limit|size|length|max|min|timeout|ttl|ms|seconds|minutes|hours|days)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex GuidLiteralRegex = new(
        @"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Ipv4QuadRegex = new(
        @"(?<![0-9.])(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)){3}(?![0-9.])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex VersionOrOidPrefixRegex = new(
        @"(?:Version=|version\s*=\s*""|""(?:version|assemblyVersion|fileVersion)""\s*:\s*""|GeneratedCodeAttribute\(""[^""]*"",\s*""|Chrome/|Linux\s+|\bOID\s+|\bOID\.Value\s*(?:-eq|==|=)\s*['""])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ParenthesizedVersionOrOidPrefixRegex = new(
        @"(?:\b(?:Assembly(?:File)?Version|Version|OID)\s*\()$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UbuntuRevisionSuffixRegex = new(
        @"^-1ubuntu\d+(?:\.\d+)*(?![A-Za-z0-9.])",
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
        ".ozj", ".ozt", ".ozb", ".ozg", ".ozd", ".bmd", ".att",
        ".obj", ".mp3", ".wav", ".ogg", ".opus", ".otf", ".ttf", ".swf",
        ".psd", ".lib", ".dll", ".exe", ".pdb", ".pak", ".hpk", ".zip",
        ".tar", ".gz", ".pdf", ".woff", ".woff2", ".ktx2", ".csr", ".tsbuildinfo",
        ".wasm", ".node", ".so", ".dylib", ".a", ".o", ".class", ".jar",
        ".dex", ".apk", ".aab",
    };

    private static readonly HashSet<string> MediaAssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".bmp", ".tga",
        ".ozj", ".ozt", ".ozb", ".ozg", ".ozd", ".bmd", ".att", ".map",
        ".obj", ".mp3", ".wav", ".ogg", ".opus", ".otf", ".ttf", ".swf",
        ".psd", ".gfx", ".woff", ".woff2",
    };

    private static readonly HashSet<string> TextLikeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".sln", ".slnx", ".props", ".targets", ".config", ".json", ".jsonc",
        ".js", ".mjs", ".cjs", ".ts", ".mts", ".cts", ".jsx", ".tsx", ".css", ".scss", ".html", ".htm",
        ".xml", ".xaml", ".axaml", ".resx", ".razor", ".md", ".mdx", ".txt", ".log", ".yml", ".yaml",
        ".ps1", ".psm1", ".sh", ".bash", ".cmd", ".bat", ".py", ".cpp", ".c", ".cc", ".h", ".hpp",
        ".kt", ".kts", ".java", ".gradle", ".gitignore", ".gitattributes", ".editorconfig", ".manifest",
        ".svg", ".csv", ".ini", ".toml", ".rml", ".rcss", ".cmake", ".sql", ".env",
    };

    private static readonly FileSha256Entry[] RequiredSecretFileAllowEntries =
    [
        new("server/tests/HNMO.ClientLauncher.Tests/C4LauncherTests.cs", "868d3c6f924e70f05292e5c17859ec5aed82fdd21d309abc909981bdd81f62ec"),
        new("client/web/launcher-tests/ControlEndpointsTests.cs", "827d967846a8cdd7423337e463b4fd166f88570e5f7bf5d3c3a5b86c1b312df5"),
        new("client/web/launcher-tests/HostAccountSetupMarkerTests.cs", "3a4e47549bd3bf990021eb791f4d74ffb79786a41b45e13a7c93533f5fb1fbe8"),
        new("client/web/launcher-tests/WebsiteKeyFileTests.cs", "823e34fba105075032b3ccd734613f092412fed6ba6c95bbbf5c236c4ebce9b2"),
        new("client/web/launcher-tests/HostTokenProxyTests.cs", "753b664475195794082dbf62ba6a6d2892878020b996f70362d1b0c4173a337d"),
    ];

    private static readonly FileSha256Entry[] RequiredLegacyBinaryAllowEntries =
    [
        new("client/src/bin/Data/Item/Bow19.bmd", "695a3f5634806fdda5b7c85d5c9b3abe6f5db5beed6fc8924c7286e0c0f36791"),
        new("client/src/bin/Data/Item/CrossBow20.bmd", "96f7f6b62a7a4f3d781566f364db8a1a9fa7be56c60f06f8c32bba9f1da37dbc"),
        new("client/src/bin/Data/Item/Mace08.bmd", "53785384d5a415c83799bc0ebcce2002bbac371c53950af0ac8085af6ac8d920"),
        new("client/src/bin/Data/Item/QuestItem3rd01.bmd", "bacd891100cff9f3d4142d17d6e3c27b42cb4994c8267866dbd0033494a81adc"),
        new("client/src/bin/Data/Item/Staff09.bmd", "7c27bbf4f61f7c636c6ff02122674f656000ded43cb9e819d62b1f6e68d174a5"),
        new("client/src/bin/Data/Item/Staff10.bmd", "f32504e43100f4658084311845f5542ec0a9be7f4303eacf22bbe3dd101582c7"),
        new("client/src/bin/Data/Item/Staff11.bmd", "87ac4fd522fca99c5a2cf1259f42c5f2c74c9ee180581b80da49ac21ab1ce49a"),
        new("client/src/bin/Data/Item/Sword32.bmd", "a0e577755931d967db483a4994dc018de6207e4545f1c53ad8128f03403d20bb"),
        new("client/src/bin/Data/Item/Wing06.bmd", "8b9766eda50ff3786050eaa0770f341bbb258f7ba692d3d075b4d96b9d562c50"),
        new("client/src/bin/Data/Item/shield16.bmd", "3677eb0632143da15085d6b1b5302cdf006ae5e75811d2517f0140ef4324834d"),
        new("client/src/bin/Data/Item/shield17.bmd", "a654eae7286469b8bcf37799e094a8afa64264404246373bbd82b010aab6b365"),
        new("client/src/bin/Data/Item/spear11.bmd", "91f37fbd2d2188804bda750886fa7f32fc994faad8f7cf8667f0e977eb296078"),
        new("client/src/bin/Data/Player/ArmorMaleTest20.bmd", "165510689c4ee8f810e08116697403876b8033220488fa9a41971b65682e8532"),
        new("client/src/bin/Data/Player/BootMaleTest20.bmd", "17641db4742752318f2df4b444bb2037693d02566be3edf23ebc82102204210f"),
        new("client/src/bin/Data/Player/GloveMaleTest20.bmd", "d8074cf16c7cc239faa8dbfc932a46455ad16c4e58fd806b5272c2200dda98bc"),
        new("client/src/bin/Data/Player/HelmMaleTest20.bmd", "a08c450b0705d171bae67fb589f0204cb3f816b2313229ae101345ec13f4b438"),
        new("client/src/bin/Data/Skill/Carow.bmd", "845c5f63cdcc617c29d49a3d3eeb7e20c832c96aec2f701f85ef89c3cc8dc5ac"),
        new("client/src/bin/Data/Skill/WaveForce.bmd", "fa4cad131f09a28ddcd204f63727b8ab26cd44e7ed4bc73536c799d96ec9c9b7"),
        new("client/src/bin/Data/Skill/blizzard.bmd", "fbc276fff00784c8b310b0284d32ffb43192dcbc541e0a7343e58a73c64719f9"),
        new("client/src/bin/Data/Skill/combo.bmd", "b805437c2ba3d0d59f94c895b28aba49bba80b955453eda76b127db165ff04cf"),
        new("client/src/bin/Data/Skill/kcross.bmd", "6c30bae260728d6f8af52e4b9f748cfef146f9109824014cf8669b9c62207d70"),
        new("client/src/bin/Data/World34/world34\u72fc \u5b98\u80ba \u554a\u6241.lnk", "dd8ead3c11cfe3b9feaee8da772123ed9b18a32ef9a8fedcaabaaec4e1a939ea"),
        new("client/src/bin/Data_S9/Item/ArmorMaleTest20.bmd", "165510689c4ee8f810e08116697403876b8033220488fa9a41971b65682e8532"),
        new("client/src/bin/Data_S9/Item/BootMaleTest20.bmd", "17641db4742752318f2df4b444bb2037693d02566be3edf23ebc82102204210f"),
        new("client/src/bin/Data_S9/Item/GloveMaleTest20.bmd", "d8074cf16c7cc239faa8dbfc932a46455ad16c4e58fd806b5272c2200dda98bc"),
        new("client/src/bin/Data_S9/Item/HelmMaleTest20.bmd", "a08c450b0705d171bae67fb589f0204cb3f816b2313229ae101345ec13f4b438"),
        new("client/src/bin/glew32.dll", "a0822f6b1272689be78221a1b19054007c3f500dc584648a314301e8095d4284"),
        new("client/src/dependencies/lib/turbojpeg-static.lib", "c3512d24ef47af537e1a52dbb786770d984848af9ba244746f4de3aa5d86d1db"),
        new("client/src/dependencies/lib/x64/turbojpeg-static.lib", "ab4f8dce152598c08fadbbcd36d24179edc562bc8a631a4636d7d7dc1ff67f3b"),
        new("client/src/dependencies/lib/x86/turbojpeg-static.lib", "c3512d24ef47af537e1a52dbb786770d984848af9ba244746f4de3aa5d86d1db"),
        new("client/src/source/App/Platform/Windows/resource.aps", "8592c35f7e5d0c7f42688f64e2b23bf5e22571fc03ded92b347f6878c17525f8"),
    ];

    private static readonly AllowEntry[] RequiredPublicIpAllowEntries =
    [
        new("client/tests/data/test_metadata_endpoint.cpp", Ip4(1, 2, 3, 4)),
        new("client/tests/data/test_metadata_endpoint.cpp", Ip4("01", 2, 3, 4)),
        new("client/tests/data/test_metadata_endpoint.cpp", Ip4(126, 255, 255, 255)),
        new("client/tests/data/test_metadata_endpoint.cpp", Ip4(128, 0, 0, 1)),
        new("client/tests/network/test_endpoint_for_log.cpp", Ip4(172, 32, 0, 1)),
        new("client/tests/network/test_endpoint_for_log.cpp", Ip4(100, 128, 0, 1)),
        new("client/web/launcher-tests/RelayRoutingTests.cs", Ip4(93, 184, 216, 34)),
        new("client/web/launcher-tests/TailscaleTests.cs", Ip4(100, 63, 255, 254)),
        new("client/web/launcher-tests/TailscaleTests.cs", Ip4(100, 128, 0, 1)),
        new("client/web/launcher-tests/TailscaleTests.cs", Ip4(93, 184, 216, 34)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(172, 15, 255, 255)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(172, 32, 0, 1)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(100, 63, 255, 255)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(100, 63, 0, 1)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(100, 128, 0, 1)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4("012", 0, 0, 1)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(8, 8, 8, 8)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(11, 0, 0, 1)),
        new("client/web/tests/mobile-bridge.test.mjs", Ip4(192, 169, 1, 1)),
        new("docs/audit/findings/unit-server-src-GameLogic-PlugIns-Moderation.md", Ip4(1, 2, 3, 0)),
        new("docs/audit/findings/unit-server-src-GameLogic-PlugIns-Moderation.md", Ip4(1, 2, 3, 4)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(8, 8, 8, 8)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(172, 15, 255, 255)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(172, 32, 0, 1)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(100, 63, 255, 255)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(100, 128, 0, 1)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(11, 0, 0, 1)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4(192, 169, 1, 1)),
        new("mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt", Ip4("012", 0, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4("012", 0, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(172, 15, 255, 255)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(172, 15, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(172, 32, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(100, 63, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(100, 63, 255, 255)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(100, 128, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(8, 8, 8, 8)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(11, 0, 0, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(192, 167, 1, 1)),
        new("mobile/tests/mobile-launcher.test.mjs", Ip4(192, 169, 1, 1)),
        new("server/docs-website/docs/deployment/startup-parameters.md", Ip4(140, 82, 118, 4)),
        new("server/tests/HNMO.ClientLauncher.Tests/HostProfileTest.cs", Ip4(1, 2, 3, 4)),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", Ip4(1, 2, 3, 4)),
        new("server/tests/HNMO.ClientLauncher.Tests/LaunchArgumentsTest.cs", Ip4(5, 6, 7, 8)),
        new("server/tests/HNMO.Network.Tests/AdvertisedAddressPolicyTests.cs", Ip4(172, 32, 0, 1)),
        new("server/tests/HNMO.Network.Tests/AdvertisedAddressPolicyTests.cs", Ip4(172, 15, 0, 1)),
        new("server/tests/HNMO.Network.Tests/AdvertisedAddressPolicyTests.cs", Ip4(192, 169, 0, 1)),
        new("server/tests/HNMO.Network.Tests/AdvertisedAddressPolicyTests.cs", Ip4(8, 8, 8, 8)),
        new("server/tests/HNMO.Network.Tests/BridgeListenerTest.cs", Ip4(98, 51, 100, 9)),
        new("server/tests/HNMO.Network.Tests/BridgeListenerTest.cs", Ip4(7, 0, 0, 1)),
        new("server/tests/HNMO.Network.Tests/BridgeListenerTest.cs", Ip4(123, 123, 123, 123)),
        new("server/tests/HNMO.Network.Tests/IpAddressResolverFactoryTests.cs", Ip4(1, 2, 3, 4)),
        new("server/tests/HNMO.Tests/AccountSafetyTest.cs", Ip4(1, 2, 3, 4)),
        new("server/tests/HNMO.Web.Tests/TailscaleHelperTests.cs", Ip4(100, 63, 255, 255)),
        new("server/tests/HNMO.Web.Tests/TailscaleHelperTests.cs", Ip4(100, 128, 0, 0)),
        // Cloudflare published IPv4 proxy ranges for HNMO_TRUST_CLOUDFLARE forwarded headers
        new("client/web/bridge/Program.cs", Ip4(173, 245, 48, 0)),
        new("client/web/bridge/Program.cs", Ip4(103, 21, 244, 0)),
        new("client/web/bridge/Program.cs", Ip4(103, 22, 200, 0)),
        new("client/web/bridge/Program.cs", Ip4(103, 31, 4, 0)),
        new("client/web/bridge/Program.cs", Ip4(141, 101, 64, 0)),
        new("client/web/bridge/Program.cs", Ip4(108, 162, 192, 0)),
        new("client/web/bridge/Program.cs", Ip4(190, 93, 240, 0)),
        new("client/web/bridge/Program.cs", Ip4(188, 114, 96, 0)),
        new("client/web/bridge/Program.cs", Ip4(197, 234, 240, 0)),
        new("client/web/bridge/Program.cs", Ip4(198, 41, 128, 0)),
        new("client/web/bridge/Program.cs", Ip4(162, 158, 0, 0)),
        new("client/web/bridge/Program.cs", Ip4(104, 16, 0, 0)),
        new("client/web/bridge/Program.cs", Ip4(104, 24, 0, 0)),
        new("client/web/bridge/Program.cs", Ip4(172, 64, 0, 0)),
        new("client/web/bridge/Program.cs", Ip4(131, 0, 72, 0)),
    ];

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
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("C:", "\\Games\\HNMO\\")),
        new("client/web/launcher-tests/TrayStateTests.cs", string.Concat("c:", "\\games\\hnmo")),
        new("client/web/tests/auto-errors.test.mjs", string.Concat("/home/", "private-name.js")),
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
        new($@"C:(?:\\\\|\\|/)Users(?:\\\\|\\|/)(?:{HandleName}|{LocalUserAlias})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(string.Concat("/Us", "ers/", LocalUserAlias, "/"), RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(
            $@"(?:[A-Za-z]:(?:\\\\|\\|/))?(?<![A-Za-z0-9]){WorkspaceWord}(?:\\\\|\\|/)(?:{string.Join('|', DesktopWorktreeMarker, S9ArtWorktreeMarker, QaI135Marker, QaI129Marker, BenchAWorktreeMarker, DemoWorktreeMarker, BalloonWorktreeMarker, WinWorktreeMarker, FreshWorktreeMarker, BuildWorktreeMarker, RefWorktreeMarker, ClaudeDesktopWorktreeMarker)})(?![A-Za-z0-9])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new($@"\.\.\\\.\.\\\.\.\\{QaI135Marker}\\", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"D:(?:\\\\|\\)MuOnline(?:\\\\|\\)(?:gonogo-508-509-2026-12-03|claude-takeover-2026-12-03)\.md", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new($@"(?<![A-Za-z0-9]){HandleName}/HNMO", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
    ];

    /// <summary>
    /// The PostgreSQL job of the server tests takes the files which name the variable HNMO_TEST_POSTGRES, and runs the class
    /// of the file's name. A class which only derives from the base with a database would never run there.
    /// </summary>
    [Test]
    public void EveryPlayerDatabaseTestIsRunByThePostgreSqlJob()
    {
        const string Variable = "HNMO_TEST_POSTGRES";
        var tests = Path.Combine(FindRepoRoot(), "server", "tests");
        var classes = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(tests, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (File: file, Text: File.ReadAllText(file)))
            .SelectMany(entry => Regex.Matches(entry.Text, @"\bclass\s+(\w+)\s*:\s*PlayerPostgreSqlTestBase\b").Select(match => (entry.File, entry.Text, Class: match.Groups[1].Value)))
            .ToList();
        var missing = classes
            .Where(entry => !entry.Text.Contains(Variable, StringComparison.Ordinal) || Path.GetFileNameWithoutExtension(entry.File) != entry.Class)
            .Select(entry => entry.Class);

        Assert.That(classes, Is.Not.Empty);
        Assert.That(missing, Is.Empty, $"Name {Variable} in the comment of these classes, and give the file the name of the class; otherwise the PostgreSQL job skips them.");
    }

    /// <summary>
    /// Marks of an unfinished merge must not stay in a file. Inside a text (a style sheet in a script) no compiler sees them,
    /// and the browser silently leaves out the rules around them.
    /// </summary>
    [Test]
    public void NoMergeConflictMarksInTextFiles()
    {
        var files = RepoTextFilesCache.GetOrAdd(FindRepoRoot(), CollectTextFiles);
        var start = new string('<', 7) + " ";
        var end = new string('>', 7) + " ";
        var found = files
            .SelectMany(file => file.Lines.Select((line, index) => (file.RelativePath, line, Number: index + 1)))
            .Where(entry => entry.line.StartsWith(start, StringComparison.Ordinal) || entry.line.StartsWith(end, StringComparison.Ordinal))
            .Select(entry => $"{entry.RelativePath}:{entry.Number}")
            .ToList();

        Assert.That(files, Is.Not.Empty);
        Assert.That(found, Is.Empty, "Finish the merge in these files.");
    }

    /// <summary>Scans all tracked/repo non-binary text files, binary printable runs, and filenames for banned vendor sequence regressions.</summary>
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
        var allowedLegacyBinaryShas = RequiredLegacyBinaryAllowEntries
            .ToDictionary(e => e.RelativePath, e => e.FileSha256Hex, StringComparer.OrdinalIgnoreCase);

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
                    pathViolations.Add($"{file.RelativePath}:1: [banned-vendor-path] {RedactVendorToken(Path.GetFileName(file.RelativePath))}");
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
            else if (file.BinaryRuns.Length > 0)
            {
                if (file.FileSha256Hex is not null
                    && allowedLegacyBinaryShas.TryGetValue(file.RelativePath, out var expectedSha)
                    && string.Equals(file.FileSha256Hex, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                contentViolations.AddRange(
                    ScanLinesForBannedSequence(
                        file.RelativePath,
                        file.BinaryRuns,
                        RequiredOpaquePayloadAllowList,
                        requiredOpaqueCounts,
                        requiredTokenCounts,
                        requiredScopedTokenCounts,
                        isMediaAsset: MediaAssetExtensions.Contains(Path.GetExtension(file.RelativePath))));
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

    /// <summary>Scans all tracked/repo files and binary printable runs for developer-local workstation paths or personal handles.</summary>
    [Test]
    public void NoLocalMachinePathsOrDeveloperHandlesInRepository()
    {
        var repoRoot = FindRepoRoot();
        var files = RepoTextFilesCache.GetOrAdd(repoRoot, CollectTextFiles);
        Assert.That(files, Is.Not.Empty, "Repository text file collection must find files.");

        var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
        var pinnedQaLogCounts = PinnedQaLogLocalPathFiles.ToDictionary(p => p, _ => 0, StringComparer.OrdinalIgnoreCase);
        var qaRuleCounts = new int[PinnedQaLogAllowedLinePatterns.Length];
        var legacyBinaryCounts = new int[RequiredLegacyBinaryAllowEntries.Length];
        var legacyBinaryIndexByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < RequiredLegacyBinaryAllowEntries.Length; i++)
        {
            legacyBinaryIndexByPath[RequiredLegacyBinaryAllowEntries[i].RelativePath] = i;
        }

        var violations = new List<string>();

        foreach (var file in files)
        {
            var pathSpans = CollectLocalPathMatchSpans(file.RelativePath);
            if (pathSpans.Count > 0)
            {
                var first = pathSpans[0];
                var matchToken = file.RelativePath.Substring(first.Start, first.End - first.Start);
                violations.Add($"{file.RelativePath}:1: [local-path-or-handle-path] {RedactToken(matchToken)}");
            }

            if (file.HasTextContent)
            {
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
            else if (file.BinaryRuns.Length > 0)
            {
                if (file.FileSha256Hex is not null
                    && legacyBinaryIndexByPath.TryGetValue(file.RelativePath, out var legacyIdx)
                    && string.Equals(
                        file.FileSha256Hex,
                        RequiredLegacyBinaryAllowEntries[legacyIdx].FileSha256Hex,
                        StringComparison.OrdinalIgnoreCase))
                {
                    legacyBinaryCounts[legacyIdx]++;
                    continue;
                }

                violations.AddRange(ScanBinaryRunsForLocalPaths(
                    file.RelativePath,
                    file.BinaryRuns,
                    isMediaAsset: MediaAssetExtensions.Contains(Path.GetExtension(file.RelativePath))));
            }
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
        var unusedLegacyBinary = RequiredLegacyBinaryAllowEntries
            .Where((_, idx) => legacyBinaryCounts[idx] == 0)
            .Select(e => e.RelativePath)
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
            Assert.That(unusedLegacyBinary, Is.Empty, "Required legacy binary allowlist entries matched nothing:\n" + string.Join('\n', unusedLegacyBinary));
        });
    }

    /// <summary>Scans all tracked/repo text files and binary printable runs for private keys, token prefixes, and credential literals.</summary>
    [Test]
    public void NoSecretsInRepository()
    {
        var repoRoot = FindRepoRoot();
        var files = RepoTextFilesCache.GetOrAdd(repoRoot, CollectTextFiles);
        Assert.That(files, Is.Not.Empty, "Repository text file collection must find files.");

        var allowedCounts = new int[RequiredSecretFileAllowEntries.Length];
        var violations = new List<string>();

        foreach (var file in files)
        {
            if (file.HasMalformedSourceMap)
            {
                violations.Add($"{file.RelativePath}:1: [malformed-source-map] {RedactToken(file.RelativePath)}");
            }

            var linesToScan = file.HasTextContent ? file.Lines : file.BinaryRuns;
            if (linesToScan.Length == 0)
            {
                continue;
            }

            violations.AddRange(
                ScanLinesForSecrets(
                    file.RelativePath,
                    linesToScan,
                    file.FileSha256Hex,
                    RequiredSecretFileAllowEntries,
                    allowedCounts));
        }

        var unusedAllowed = RequiredSecretFileAllowEntries
            .Where((_, idx) => allowedCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} (sha256:{e.FileSha256Hex.AsSpan(0, 12)})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(violations, Is.Empty, "Unexpected secrets found:\n" + string.Join('\n', violations));
            Assert.That(unusedAllowed, Is.Empty, "Required secret fixture allowlist entries matched nothing:\n" + string.Join('\n', unusedAllowed));
        });
    }

    /// <summary>Scans all tracked/repo text files and binary printable runs for unallowlisted public IPv4 addresses.</summary>
    [Test]
    public void NoPublicIpv4AddressesInRepository()
    {
        var repoRoot = FindRepoRoot();
        var files = RepoTextFilesCache.GetOrAdd(repoRoot, CollectTextFiles);
        Assert.That(files, Is.Not.Empty, "Repository text file collection must find files.");

        var requiredCounts = new int[RequiredPublicIpAllowEntries.Length];
        var violations = new List<string>();

        foreach (var file in files)
        {
            var linesToScan = file.HasTextContent ? file.Lines : file.BinaryRuns;
            if (linesToScan.Length == 0)
            {
                continue;
            }

            violations.AddRange(
                ScanLinesForPublicIpv4(
                    file.RelativePath,
                    linesToScan,
                    RequiredPublicIpAllowEntries,
                    requiredCounts,
                    isBinaryPayload: !file.HasTextContent));
        }

        var unusedRequired = RequiredPublicIpAllowEntries
            .Where((_, idx) => requiredCounts[idx] == 0)
            .Select(e => $"{e.RelativePath} ({e.RequiredSubstring})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(violations, Is.Empty, "Unexpected public IPv4 addresses found:\n" + string.Join('\n', violations));
            Assert.That(unusedRequired, Is.Empty, "Required public-IP allowlist entries matched nothing:\n" + string.Join('\n', unusedRequired));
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
        var bannerViolations = ScanWorldEditorBannerLines(bundleLines);

        var mapPath = bundlePath + ".map";
        var mapViolations = File.Exists(mapPath)
            ? ScanWorldEditorSourceMap(File.ReadAllText(mapPath))
            : [];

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

    private static List<string> ScanWorldEditorBannerLines(IReadOnlyList<string> bundleLines)
    {
        var bannerViolations = new List<string>();
        for (var i = 0; i < bundleLines.Count; i++)
        {
            var line = bundleLines[i];
            if (!line.StartsWith("// ", StringComparison.Ordinal) || line.StartsWith("//# ", StringComparison.Ordinal))
            {
                continue;
            }

            if (BundledModuleAncestorTraversalRegex.IsMatch(line) || CollectLocalPathMatchSpans(line).Count > 0)
            {
                bannerViolations.Add($"world-editor.js:{i + 1}: [world-editor-banner] {RedactToken(line.Trim())}");
            }
        }

        return bannerViolations;
    }

    private static List<string> ScanWorldEditorSourceMap(string mapJson)
    {
        var mapViolations = new List<string>();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(mapJson);
            if (doc.RootElement.TryGetProperty("sourceRoot", out var sourceRoot)
                && sourceRoot.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrEmpty(sourceRoot.GetString()))
            {
                mapViolations.Add($"world-editor.js.map:1: [world-editor-map] {RedactToken(sourceRoot.GetString()!)}");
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
                        mapViolations.Add($"world-editor.js.map:1: [world-editor-map] {RedactToken(src)}");
                    }
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            mapViolations.Add($"world-editor.js.map:1: [malformed-source-map] {RedactToken("world-editor.js.map")}");
        }

        return mapViolations;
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

    /// <summary>Control: binary files, text files with embedded NUL bytes, and .map source maps are scanned via printable runs or text lines.</summary>
    [Test]
    public void CollectTextFilesScansNulTextFilesSourceMapsAndBinaryPrintableRuns_Control()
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
                .Concat(Encoding.UTF8.GetBytes("IHDR\0\0clean_metadata_only"))
                .ToArray();
            var leakPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }
                .Concat(Encoding.UTF8.GetBytes(string.Concat("// ", seq, "_payload D:", "\\", WorkspaceWord, "\\bin")))
                .ToArray();

            var cleanBinPngPath = Path.Combine(tmpDir, "client", "web", "public", "icon.png");
            Directory.CreateDirectory(Path.GetDirectoryName(cleanBinPngPath)!);
            File.WriteAllBytes(cleanBinPngPath, cleanPng);

            var badVendorPngPath = Path.Combine(tmpDir, "client", "web", "public", $"bad_{seq}_icon.png");
            File.WriteAllBytes(badVendorPngPath, cleanPng);

            var leakBinPngPath = Path.Combine(tmpDir, "client", "web", "public", "leak_payload.png");
            File.WriteAllBytes(leakBinPngPath, leakPng);

            var badLocalPngPath = Path.Combine(tmpDir, "docs", $"{WorkspaceWord}_shot.png");
            File.WriteAllBytes(badLocalPngPath, cleanPng);

            var badNulDatPath = Path.Combine(tmpDir, "docs", $"nul_{seq}_blob.dat");
            File.WriteAllBytes(badNulDatPath, leakPng);

            var nulCsPath = Path.Combine(tmpDir, "server", "src", "NulBypass.cs");
            File.WriteAllBytes(
                nulCsPath,
                Encoding.UTF8.GetBytes("public class A {}\0\n")
                    .Concat(Encoding.UTF8.GetBytes(string.Concat("// ", seq, "_SkillList.xml ", "D:", "\\", WorkspaceWord, "\\nul_leak\n")))
                    .ToArray());

            WriteTestFile(
                tmpDir,
                "client/web/public/bundle.js.map",
                string.Concat("{\"version\":3,\"sources\":[\"D:", "\\\\", WorkspaceWord, "\\\\leak.ts\"]}\n"));

            var escapedMapJson = string.Concat(
                "{\"version\":3,\"sources\":[\"src/app.ts\"],\"sourcesContent\":[\"",
                "const api_secre\\u0074\\u003d\\u0022ESCAPEDSECRET\\u005fHEAD99body88\\u005fTAIL\\u0022;\\n",
                "// D\\u003A\\\\\\u0057orkSpace\\\\ESCAPEDPATH_HEAD\\\\leak\\\\ESCAPEDPATH_TAIL\\n",
                "const endpoint\\u003d\\u002245\\u002e77\\u002e88\\u002e99\\u0022;",
                "\"]}\n");
            WriteTestFile(tmpDir, "client/web/public/escaped-content.js.map", escapedMapJson);
            WriteTestFile(tmpDir, "client/web/public/malformed.js.map", "{\"version\":3,\"sourcesContent\":[\"BROKENMAP_HEAD_NOT_ECHOED_TAIL\"");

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
            var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
            var pinnedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var vendorContentHits = collected
                .SelectMany(f => ScanLinesForBannedSequence(
                    f.RelativePath,
                    f.HasTextContent ? f.Lines : f.BinaryRuns,
                    RequiredOpaquePayloadAllowList,
                    opaqueCounts,
                    tokenCounts,
                    isMediaAsset: !f.HasTextContent && MediaAssetExtensions.Contains(Path.GetExtension(f.RelativePath))))
                .ToList();
            var localContentHits = collected
                .SelectMany(f => f.HasTextContent
                    ? ScanFileForLocalPaths(f.RelativePath, f.Lines, RequiredLocalPathAllowEntries, requiredCounts, TransitionalLocalPathAllowEntries, new HashSet<string>(), pinnedCounts)
                    : ScanBinaryRunsForLocalPaths(f.RelativePath, f.BinaryRuns, isMediaAsset: MediaAssetExtensions.Contains(Path.GetExtension(f.RelativePath))))
                .ToList();
            var secretContentHits = collected
                .SelectMany(f => ScanLinesForSecrets(f.RelativePath, f.HasTextContent ? f.Lines : f.BinaryRuns, f.FileSha256Hex, [], []))
                .ToList();
            var ipContentHits = collected
                .SelectMany(f => ScanLinesForPublicIpv4(f.RelativePath, f.HasTextContent ? f.Lines : f.BinaryRuns, [], [], isBinaryPayload: !f.HasTextContent))
                .ToList();
            var malformedMapHits = collected
                .Where(f => f.HasMalformedSourceMap)
                .Select(f => $"{f.RelativePath}:1: [malformed-source-map] {RedactToken(f.RelativePath)}")
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(byPath["client/web/public/icon.png"].HasTextContent, Is.False);
                Assert.That(byPath["server/src/NulBypass.cs"].HasTextContent, Is.True);
                Assert.That(byPath["client/web/public/bundle.js.map"].HasTextContent, Is.True);
                Assert.That(byPath["client/web/public/escaped-content.js.map"].HasMalformedSourceMap, Is.False);
                Assert.That(byPath["client/web/public/malformed.js.map"].HasMalformedSourceMap, Is.True);
                Assert.That(vendorPathHits, Is.EquivalentTo(new[]
                {
                    $"client/web/public/bad_{seq}_icon.png",
                    $"docs/nul_{seq}_blob.dat",
                }));
                Assert.That(localPathHits, Is.EquivalentTo(new[]
                {
                    $"docs/{WorkspaceWord}_shot.png",
                }));
                Assert.That(vendorContentHits.Any(v => v.StartsWith("client/web/public/icon.png:", StringComparison.Ordinal)), Is.False);
                Assert.That(vendorContentHits.Any(v => v.StartsWith("client/web/public/leak_payload.png:", StringComparison.Ordinal)), Is.True);
                Assert.That(vendorContentHits.Any(v => v.StartsWith("docs/nul_" + seq + "_blob.dat:", StringComparison.Ordinal)), Is.True);
                Assert.That(vendorContentHits.Any(v => v.StartsWith("server/src/NulBypass.cs:2:", StringComparison.Ordinal)), Is.True);
                Assert.That(localContentHits.Any(v => v.StartsWith("client/web/public/leak_payload.png:", StringComparison.Ordinal)), Is.True);
                Assert.That(localContentHits.Any(v => v.StartsWith("server/src/NulBypass.cs:2:", StringComparison.Ordinal)), Is.True);
                Assert.That(localContentHits.Any(v => v.StartsWith("client/web/public/bundle.js.map:1:", StringComparison.Ordinal)), Is.True);
                Assert.That(secretContentHits.Any(v => v.StartsWith("client/web/public/escaped-content.js.map:", StringComparison.Ordinal) && v.Contains("[secret] sha256:", StringComparison.Ordinal)), Is.True);
                Assert.That(localContentHits.Any(v => v.StartsWith("client/web/public/escaped-content.js.map:", StringComparison.Ordinal) && v.Contains("[local-path-or-handle] sha256:", StringComparison.Ordinal)), Is.True);
                Assert.That(ipContentHits.Any(v => v.StartsWith("client/web/public/escaped-content.js.map:", StringComparison.Ordinal) && v.Contains("[public-ipv4] sha256:", StringComparison.Ordinal)), Is.True);
                Assert.That(malformedMapHits.Any(v => v.StartsWith("client/web/public/malformed.js.map:1: [malformed-source-map] sha256:", StringComparison.Ordinal)), Is.True);

                var allEscapedHits = string.Join('\n', secretContentHits.Concat(localContentHits).Concat(ipContentHits).Concat(malformedMapHits));
                Assert.That(allEscapedHits, Does.Not.Contain("ESCAPEDSECRET_HEAD"));
                Assert.That(allEscapedHits, Does.Not.Contain("99body88_TAIL"));
                Assert.That(allEscapedHits, Does.Not.Contain("ESCAPEDPATH_HEAD"));
                Assert.That(allEscapedHits, Does.Not.Contain("ESCAPEDPATH_TAIL"));
                Assert.That(allEscapedHits, Does.Not.Contain("45.77"));
                Assert.That(allEscapedHits, Does.Not.Contain("88.99"));
                Assert.That(allEscapedHits, Does.Not.Contain("BROKENMAP_HEAD"));
                Assert.That(allEscapedHits, Does.Not.Contain("NOT_ECHOED_TAIL"));
            });
        }
        finally
        {
            DeleteDirectoryForce(tmpDir);
        }
    }

    /// <summary>Negative control: detects PEM private keys, token prefixes, KV secrets, public IPv4s, extended owner aliases, and verifies strict redaction.</summary>
    [Test]
    public void ScanDetectsSecretsPublicIpsAliasesAndRedactsAllViolations_NegativeControl()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo-hygiene-sec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var seq = CreateSyntheticBannedTestSequence();
            var pemHeader = string.Concat("-----BEGIN ", "REDACTHEAD KEY REDACTTAIL PRIVATE KEY-----");
            var ghTok = string.Concat("gh", "p_REDACTHEAD0123456789abcdefREDACTTAIL");
            var awsTok = string.Concat("AK", "IA", "IOSFODNN7EXAMPLE");
            var kvSecret = string.Concat("api_", "secret = \"REDACTHEAD0123456789", "REDACTTAIL\"");
            var kvConfigSecret = string.Concat("api_key_", "config = \"REDACTHEAD9876543210", "TsRqPoNmLkREDACTTAIL\"");
            var kvCodeSecret = string.Concat("secret_", "code = \"REDACTHEAD1234567890", "RuTyAlSkDjREDACTTAIL\"");
            var aliasLine = string.Concat("author=", AltHandleName, " email=", "nguyen.", SecondNameHandle, "@example.invalid");
            var vendorLine = string.Concat("// secret surrounding text ", seq, "_REDACTHEAD_VendorToken_REDACTTAIL");
            var localLine = string.Concat("path_comment=", "C:", "\\Users\\REDACTHEAD_alice\\hidden_secret_REDACTTAIL");
            var badPublicIp = Ip4(8, 8, 8, 8);
            var badCgnatEdgeIp = Ip4(100, 128, 0, 1);
            var badRfc1918EdgeIp = Ip4(172, 32, 0, 1);
            var badVpsIp = Ip4(45, 77, 12, 34);
            var markedWorldEditorMap = string.Concat(
                "{\"version\":3,\"sourceRoot\":\"/",
                WorkspaceWord,
                "/REDACTHEAD_ROOT_REDACTTAIL\",\"sources\":[\"../../../REDACTHEAD-wt/REDACTTAIL/leak.ts\"]}");
            var worldEditorMapHits = ScanWorldEditorSourceMap(markedWorldEditorMap);
            var worldEditorBannerHits = ScanWorldEditorBannerLines([string.Concat("// ../../../", FreshWorktreeMarker, "/REDACTHEAD/leak_REDACTTAIL.ts")]);

            WriteTestFile(tmpDir, "src/secrets.txt", string.Join('\n', pemHeader, ghTok, awsTok, kvSecret, kvConfigSecret, kvCodeSecret) + "\n");
            WriteTestFile(tmpDir, "src/secrets_crlf.txt", string.Join("\r\n", pemHeader, ghTok, awsTok, kvSecret, kvConfigSecret, kvCodeSecret) + "\r\n");
            var sha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(tmpDir, "src/secrets.txt"))));
            var lfScanned = ReadScannedRepoFile("src/secrets.txt", Path.Combine(tmpDir, "src/secrets.txt"), computeTextSha: true);
            var crlfScanned = ReadScannedRepoFile("src/secrets_crlf.txt", Path.Combine(tmpDir, "src/secrets_crlf.txt"), computeTextSha: true);
            var secretLines = File.ReadAllLines(Path.Combine(tmpDir, "src/secrets.txt"));

            var unallowedSecretHits = ScanLinesForSecrets("src/secrets.txt", secretLines, sha, [], []);
            var pinnedAllowedCounts = new int[1];
            var pinnedAllowedHits = ScanLinesForSecrets(
                "src/secrets.txt",
                secretLines,
                sha,
                [new FileSha256Entry("src/secrets.txt", sha)],
                pinnedAllowedCounts);
            var crlfAllowedCounts = new int[1];
            var crlfAllowedHits = ScanLinesForSecrets(
                "src/secrets_crlf.txt",
                crlfScanned.Lines,
                crlfScanned.FileSha256Hex,
                [new FileSha256Entry("src/secrets_crlf.txt", sha)],
                crlfAllowedCounts);
            var mutatedShaHits = ScanLinesForSecrets(
                "src/secrets.txt",
                secretLines,
                "0000000000000000000000000000000000000000000000000000000000000000",
                [new FileSha256Entry("src/secrets.txt", sha)],
                new int[1]);

            var badPublicIp2 = Ip4(45, 77, 12, 34);
            Assert.That(badPublicIp2, Is.EqualTo(badVpsIp));
            var verOk1 = Ip4(4, 0, 0, 0);
            var verOk2 = Ip4(6, 6, 87, 2);
            var verOk3 = Ip4(2, 5, 29, 17);
            var verOk4 = Ip4(1, 2, 15, 3);
            var ipLines = new[]
            {
                $"ok=10.0.0.1 172.16.0.5 192.168.1.9 127.0.0.1 0.0.0.0 169.254.1.2 100.64.0.1 192.0.2.1 198.51.100.2 203.0.113.3 Version={verOk1} (Linux {verOk2}) OID ({verOk3}) {verOk4}-1ubuntu1.3",
                $"bad={badPublicIp}",
                $"bad_cgnat_edge={badCgnatEdgeIp}",
                $"bad_rfc1918_edge={badRfc1918EdgeIp}",
                $"VPS ({badVpsIp})",
                $"Linux server connected to {badVpsIp}",
                $"version = \"1.0\" connecting to {badVpsIp}",
            };
            var ipHits = ScanLinesForPublicIpv4("src/net.cs", ipLines, [], [], isBinaryPayload: false);

            var opaqueCounts = new int[RequiredOpaquePayloadAllowList.Length];
            var tokenCounts = RequiredAllowedCoincidentalTokens.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
            var vendorHits = ScanLinesForBannedSequence("src/v.cs", [vendorLine], RequiredOpaquePayloadAllowList, opaqueCounts, tokenCounts);

            var requiredCounts = new int[RequiredLocalPathAllowEntries.Length];
            var localHits = ScanLinesForLocalPaths("src/l.cs", [localLine, aliasLine], RequiredLocalPathAllowEntries, requiredCounts, TransitionalLocalPathAllowEntries);

            Assert.Multiple(() =>
            {
                Assert.That(unallowedSecretHits, Has.Count.EqualTo(6));
                Assert.That(lfScanned.FileSha256Hex, Is.EqualTo(sha));
                Assert.That(crlfScanned.FileSha256Hex, Is.EqualTo(sha));
                Assert.That(crlfAllowedHits, Is.Empty);
                Assert.That(crlfAllowedCounts[0], Is.EqualTo(6));
                Assert.That(pinnedAllowedHits, Is.Empty);
                Assert.That(pinnedAllowedCounts[0], Is.EqualTo(6));
                Assert.That(mutatedShaHits, Has.Count.EqualTo(6));

                Assert.That(ipHits, Has.Count.EqualTo(6));
                Assert.That(ipHits.Any(v => v.StartsWith("src/net.cs:5:", StringComparison.Ordinal)), Is.True);
                Assert.That(ipHits.Any(v => v.StartsWith("src/net.cs:6:", StringComparison.Ordinal)), Is.True);
                Assert.That(ipHits.Any(v => v.StartsWith("src/net.cs:7:", StringComparison.Ordinal)), Is.True);
                Assert.That(vendorHits, Has.Count.EqualTo(1));
                Assert.That(localHits, Has.Count.EqualTo(2));

                Assert.That(unallowedSecretHits[0], Does.Contain("[secret] sha256:"));
                Assert.That(ipHits[0], Does.Contain("[public-ipv4] sha256:"));
                Assert.That(vendorHits[0], Does.Contain("[banned-vendor] sha256:"));
                Assert.That(localHits[0], Does.Contain("[local-path-or-handle] sha256:"));
                Assert.That(worldEditorMapHits, Has.Count.EqualTo(2));
                Assert.That(worldEditorBannerHits, Has.Count.EqualTo(1));

                // Absolute zero-character redaction: neither distinctive head/tail markers nor offending entry substrings may appear.
                var allDiagnostics = string.Join('\n', unallowedSecretHits.Concat(ipHits).Concat(vendorHits).Concat(localHits).Concat(worldEditorMapHits).Concat(worldEditorBannerHits));
                Assert.That(allDiagnostics, Does.Not.Contain("REDACTHEAD"));
                Assert.That(allDiagnostics, Does.Not.Contain("REDACTTAIL"));
                Assert.That(allDiagnostics, Does.Not.Contain("leak.ts"));
                Assert.That(allDiagnostics, Does.Not.Contain("45.77"));
                Assert.That(allDiagnostics, Does.Not.Contain("12.34"));
                Assert.That(allDiagnostics, Does.Not.Contain("gh" + "p_"));
                Assert.That(allDiagnostics, Does.Not.Contain("AK" + "IA"));
                Assert.That(allDiagnostics, Does.Not.Contain("BEGIN"));
                Assert.That(allDiagnostics, Does.Not.Contain("PRIVATE KEY"));
                Assert.That(allDiagnostics, Does.Not.Contain("100.1"));
                Assert.That(allDiagnostics, Does.Not.Contain("172.3"));
                Assert.That(allDiagnostics, Does.Not.Contain("secret surrounding text"));
                Assert.That(allDiagnostics, Does.Not.Contain(seq));
                Assert.That(allDiagnostics, Does.Not.Contain("path_comment="));
                Assert.That(allDiagnostics, Does.Not.Contain(AltHandleName));
                Assert.That(allDiagnostics, Does.Not.Contain(SecondNameHandle));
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
        int[]? requiredScopedTokenCounts = null,
        bool isMediaAsset = false)
    {
        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!ContainsBannedSequence(line, isMediaAsset))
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

            string? firstBadToken = null;
            var variants = line.IndexOf('\0') >= 0
                ? new[] { line.Replace('\0', ' '), line.Replace("\0", string.Empty) }
                : new[] { line.Replace('\0', ' ') };
            foreach (var variant in variants)
            {
                if (!ContainsBannedSequence(variant, isMediaAsset))
                {
                    continue;
                }

                foreach (Match tokenMatch in IdentifierTokenRegex.Matches(variant))
                {
                    var token = tokenMatch.Value;
                    if (!ContainsBannedSequence(token, isMediaAsset))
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

                    firstBadToken = token;
                    break;
                }

                if (firstBadToken is not null)
                {
                    break;
                }
            }

            if (firstBadToken is not null)
            {
                violations.Add($"{relPath}:{i + 1}: [banned-vendor] {RedactVendorToken(firstBadToken)}");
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

    private static bool ContainsBannedSequence(ReadOnlySpan<char> text, bool isMediaAsset = false)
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
                if (!isMediaAsset || IsLikelyMediaBinaryIdentifierLeak(text, i))
                {
                    return true;
                }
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

                var uncoveredIdx = matchSpans.FindIndex(
                    span => !allowedSpans.Any(allowed => span.Start >= allowed.Start && span.Start < allowed.End));
                if (uncoveredIdx < 0)
                {
                    pinnedQaLogCounts[relPath] = pinnedQaLogCounts.TryGetValue(relPath, out var existing) ? existing + 1 : 1;
                }
                else
                {
                    var uncovered = matchSpans[uncoveredIdx];
                    var snippet = line.Substring(uncovered.Start, uncovered.End - uncovered.Start);
                    qaViolations.Add($"{relPath}:{i + 1}: [local-path-or-handle] {RedactToken(snippet)}");
                }
            }

            return qaViolations;
        }

        return ScanLinesForLocalPaths(relPath, lines, requiredAllowEntries, requiredCounts, transitionalAllowEntries);
    }

    private static List<string> ScanBinaryRunsForLocalPaths(string relPath, IReadOnlyList<string> runs, bool isMediaAsset = false)
    {
        var violations = new List<string>();
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            var spans = CollectBinaryLocalPathMatchSpans(run, isMediaAsset);
            if (spans.Count > 0)
            {
                var first = spans[0];
                var snippet = run.Substring(first.Start, first.End - first.Start);
                violations.Add($"{relPath}:{i + 1}: [local-path-or-handle] {RedactToken(snippet)}");
            }
        }

        return violations;
    }

    private static List<(int Start, int End)> CollectBinaryLocalPathMatchSpans(string run, bool isMediaAsset)
    {
        var spans = new List<(int Start, int End)>();
        if (!isMediaAsset || run.AsSpan().IndexOfAny(MediaBinaryNoiseChars) < 0)
        {
            foreach (Match m in BinaryWindowsDrivePathRegex.Matches(run))
            {
                spans.Add((m.Index, m.Index + m.Length));
            }
        }

        foreach (Match m in MsysDrivePathRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in UnixHomePathRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in WorkspaceMarkerRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in WorktreeMentionRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in WorktreePathTraversalRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        foreach (Match m in AtHandleRegex.Matches(run))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        var withoutGh = GitHubRepoUrlRegex.Replace(run, m => new string(' ', m.Length));
        foreach (Match m in BareHandleRegex.Matches(withoutGh))
        {
            spans.Add((m.Index, m.Index + m.Length));
        }

        return spans;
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

            var uncoveredIdx = matchSpans.FindIndex(
                span => !allowedSpans.Any(allowed => span.Start >= allowed.Start && span.Start < allowed.End));
            if (uncoveredIdx >= 0)
            {
                var uncovered = matchSpans[uncoveredIdx];
                var snippet = line.Substring(uncovered.Start, uncovered.End - uncovered.Start);
                violations.Add($"{relPath}:{i + 1}: [local-path-or-handle] {RedactToken(snippet)}");
            }
        }

        return violations;
    }

    private static List<string> ScanLinesForSecrets(
        string relPath,
        IReadOnlyList<string> lines,
        string? fileSha256Hex,
        IReadOnlyList<FileSha256Entry> allowedFixtures,
        int[] allowedCounts)
    {
        var allowedFixtureIndex = -1;
        if (fileSha256Hex is not null)
        {
            for (var j = 0; j < allowedFixtures.Count; j++)
            {
                var entry = allowedFixtures[j];
                if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(fileSha256Hex, entry.FileSha256Hex, StringComparison.OrdinalIgnoreCase))
                {
                    allowedFixtureIndex = j;
                    break;
                }
            }
        }

        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var rawLine = lines[i];
            if (rawLine.Length < 16)
            {
                continue;
            }

            var hasPemTrigger = rawLine.Contains("PRIVATE", StringComparison.Ordinal);
            var hasKvTrigger = rawLine.Length >= 30 && (rawLine.Contains('=') || rawLine.Contains(':'));
            var hasPrefixTrigger = rawLine.Contains('_') || rawLine.Contains('-') || rawLine.Contains("AKIA", StringComparison.Ordinal) || rawLine.Contains("AIza", StringComparison.Ordinal);
            if (!hasPemTrigger && !hasKvTrigger && !hasPrefixTrigger)
            {
                continue;
            }

            var variants = rawLine.IndexOf('\0') >= 0
                ? new[] { rawLine.Replace('\0', ' '), rawLine.Replace("\0", string.Empty) }
                : new[] { rawLine };
            var matchedSecrets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in variants)
            {
                if (hasPemTrigger)
                {
                    foreach (Match m in PrivateKeyPemRegex.Matches(line))
                    {
                        if (!matchedSecrets.Add($"pem:{m.Value}"))
                        {
                            continue;
                        }

                        if (allowedFixtureIndex >= 0)
                        {
                            allowedCounts[allowedFixtureIndex]++;
                            continue;
                        }

                        violations.Add($"{relPath}:{i + 1}: [secret] {RedactToken(m.Value)}");
                    }
                }

                if (hasPrefixTrigger)
                {
                    foreach (Match m in TokenPrefixSecretRegex.Matches(line))
                    {
                        if (!matchedSecrets.Add($"tok:{m.Value}"))
                        {
                            continue;
                        }

                        if (allowedFixtureIndex >= 0)
                        {
                            allowedCounts[allowedFixtureIndex]++;
                            continue;
                        }

                        violations.Add($"{relPath}:{i + 1}: [secret] {RedactToken(m.Value)}");
                    }
                }

                if (hasKvTrigger && (line.Contains("secret", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("token", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("pass", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("pwd", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("key", StringComparison.OrdinalIgnoreCase)))
                {
                    foreach (Match m in KeyValueSecretRegex.Matches(line))
                    {
                        var id = m.Groups[1].Value;
                        var val = m.Groups[2].Value;
                        if (IgnoredSecretIdentifierSuffixRegex.IsMatch(id)
                            || GuidLiteralRegex.IsMatch(val)
                            || !HasAsciiLetterAndDigit(val))
                        {
                            continue;
                        }

                        if (!matchedSecrets.Add($"kv:{val}"))
                        {
                            continue;
                        }

                        if (allowedFixtureIndex >= 0)
                        {
                            allowedCounts[allowedFixtureIndex]++;
                            continue;
                        }

                        violations.Add($"{relPath}:{i + 1}: [secret] {RedactToken(val)}");
                    }
                }
            }
        }

        return violations;
    }

    private static List<string> ScanLinesForPublicIpv4(
        string relPath,
        IReadOnlyList<string> lines,
        IReadOnlyList<AllowEntry> requiredAllowEntries,
        int[] requiredCounts,
        bool isBinaryPayload)
    {
        if (relPath.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var violations = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length < 7 || line.IndexOf('.') < 0)
            {
                continue;
            }

            foreach (Match m in Ipv4QuadRegex.Matches(line))
            {
                var ip = m.Value;
                if (IsAllowlistedIpv4(ip))
                {
                    continue;
                }

                if (IsVersionOrOidContext(relPath, line, m.Index, ip, isBinaryPayload))
                {
                    continue;
                }

                var allowed = false;
                for (var j = 0; j < requiredAllowEntries.Count; j++)
                {
                    var entry = requiredAllowEntries[j];
                    if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(ip, entry.RequiredSubstring, StringComparison.Ordinal))
                    {
                        requiredCounts[j]++;
                        allowed = true;
                        break;
                    }
                }

                if (!allowed)
                {
                    violations.Add($"{relPath}:{i + 1}: [public-ipv4] {RedactToken(ip)}");
                }
            }
        }

        return violations;
    }

    private static bool IsAllowlistedIpv4(string ip)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4
            || !int.TryParse(parts[0], out var a)
            || !int.TryParse(parts[1], out var b)
            || !int.TryParse(parts[2], out var c)
            || !int.TryParse(parts[3], out var d)
            || a < 0 || a > 255 || b < 0 || b > 255 || c < 0 || c > 255 || d < 0 || d > 255)
        {
            return true;
        }

        if (a == 0 || a == 10 || a == 127)
        {
            return true;
        }

        if (a == 169 && b == 254)
        {
            return true;
        }

        if (a == 172 && b >= 16 && b <= 31)
        {
            return true;
        }

        if (a == 192 && b == 168)
        {
            return true;
        }

        if (a == 100 && b >= 64 && b <= 127)
        {
            return true;
        }

        if ((a == 192 && b == 0 && c == 2)
            || (a == 198 && b == 51 && c == 100)
            || (a == 203 && b == 0 && c == 113))
        {
            return true;
        }

        return a == 255 && b >= 240;
    }

    private static bool IsVersionOrOidContext(string relPath, string line, int index, string ip, bool isBinaryPayload)
    {
        if (isBinaryPayload && string.Equals(ip, GfxEmbeddedVersion, StringComparison.Ordinal) && line.StartsWith("__gfx_ver__:", StringComparison.Ordinal))
        {
            return true;
        }

        var prefixStart = Math.Max(0, index - 80);
        var prefix = line.Substring(prefixStart, index - prefixStart);
        var suffixLen = Math.Min(30, line.Length - (index + ip.Length));
        var suffix = suffixLen > 0 ? line.Substring(index + ip.Length, suffixLen) : string.Empty;

        if (VersionOrOidPrefixRegex.IsMatch(prefix))
        {
            return true;
        }

        if (UbuntuRevisionSuffixRegex.IsMatch(suffix))
        {
            return true;
        }

        if (suffix.StartsWith(")", StringComparison.Ordinal))
        {
            if (ParenthesizedVersionOrOidPrefixRegex.IsMatch(prefix))
            {
                return true;
            }

            if (relPath.StartsWith(FrozenArchivePrefix, StringComparison.OrdinalIgnoreCase)
                && string.Equals(ip, QaLogClientBuildVersion, StringComparison.Ordinal)
                && prefix.Contains("Mu online ", StringComparison.Ordinal)
                && prefix.EndsWith("executed. (", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAsciiLetterAndDigit(string value)
    {
        var hasLetter = false;
        var hasDigit = false;
        foreach (var ch in value)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'))
            {
                hasLetter = true;
            }
            else if (ch >= '0' && ch <= '9')
            {
                hasDigit = true;
            }

            if (hasLetter && hasDigit)
            {
                return true;
            }
        }

        return false;
    }

    private const string FingerprintSalt = "hnmo-hygiene-v1:";

    private static string RedactToken(string? token)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(FingerprintSalt, token ?? string.Empty)));
        return $"sha256:{Convert.ToHexStringLower(digest).AsSpan(0, 12)}";
    }

    private static string RedactVendorToken(string? token) => RedactToken(token);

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

                slots[i] = ReadScannedRepoFile(relPath, fullPath);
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

                results.Add(ReadScannedRepoFile(relPath, file));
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

    private static ScannedRepoFile ReadScannedRepoFile(string relPath, string fullPath, bool computeTextSha = false)
    {
        var bytes = File.ReadAllBytes(fullPath);
        var needsSha = computeTextSha
            || RequiredSecretFileAllowEntries.Any(e => string.Equals(e.RelativePath, relPath, StringComparison.OrdinalIgnoreCase))
            || RequiredLegacyBinaryAllowEntries.Any(e => string.Equals(e.RelativePath, relPath, StringComparison.OrdinalIgnoreCase));

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            var text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).Replace('\0', ' ');
            var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
            var sha = needsSha ? ComputeNormalizedTextSha256Hex(Encoding.UTF8.GetBytes(text)) : null;
            return new ScannedRepoFile(relPath, lines, HasTextContent: true, [], sha);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            var text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2).Replace('\0', ' ');
            var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
            var sha = needsSha ? ComputeNormalizedTextSha256Hex(Encoding.UTF8.GetBytes(text)) : null;
            return new ScannedRepoFile(relPath, lines, HasTextContent: true, [], sha);
        }

        var ext = Path.GetExtension(relPath);
        var knownBinary = BinaryExtensions.Contains(ext);
        var isBinaryMap = IsBinaryTerrainMap(relPath, bytes);
        if (!knownBinary && !isBinaryMap && (Array.IndexOf(bytes, (byte)0) < 0 || IsTextLikePath(relPath, bytes)))
        {
            var text = Encoding.UTF8.GetString(bytes);
            var (lines, hasMalformedMap) = DecodeTextAndSourceMapLines(relPath, text);
            var sha = needsSha ? ComputeNormalizedTextSha256Hex(bytes) : null;
            return new ScannedRepoFile(relPath, lines, HasTextContent: true, [], sha, hasMalformedMap);
        }

        var isMediaAsset = MediaAssetExtensions.Contains(ext);
        var binaryRuns = ExtractRelevantBinaryRuns(bytes, isMediaAsset);
        string? binSha = null;
        if (needsSha || binaryRuns.Length > 0)
        {
            binSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        }

        return new ScannedRepoFile(relPath, [], HasTextContent: false, binaryRuns, binSha);
    }

    private static (string[] Lines, bool HasMalformedSourceMap) DecodeTextAndSourceMapLines(string relPath, string text)
    {
        var rawLines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        if (!relPath.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return (rawLines, false);
        }

        var trimmed = text.TrimStart('\uFEFF');
        var isExplicitBundleMap = relPath.EndsWith(".js.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".mjs.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".cjs.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".css.map", StringComparison.OrdinalIgnoreCase);
        var looksLikeJsonMap = trimmed.TrimStart().StartsWith('{');
        if (!isExplicitBundleMap && !looksLikeJsonMap)
        {
            return (rawLines, false);
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
            var combined = new List<string>(rawLines);
            CollectSourceMapJsonStrings(doc.RootElement, combined);
            return (combined.ToArray(), false);
        }
        catch (System.Text.Json.JsonException)
        {
            return (rawLines, true);
        }
    }

    private static void CollectSourceMapJsonStrings(System.Text.Json.JsonElement elem, List<string> target)
    {
        if (elem.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return;
        }

        foreach (var propName in new[] { "file", "sourceRoot" })
        {
            if (elem.TryGetProperty(propName, out var prop) && prop.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                target.AddRange((prop.GetString() ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.None));
            }
        }

        foreach (var arrName in new[] { "sources", "names", "sourcesContent" })
        {
            if (elem.TryGetProperty(arrName, out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        target.AddRange((item.GetString() ?? string.Empty).Split(["\r\n", "\n"], StringSplitOptions.None));
                    }
                }
            }
        }

        if (elem.TryGetProperty("sections", out var sections) && sections.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var sec in sections.EnumerateArray())
            {
                if (sec.ValueKind == System.Text.Json.JsonValueKind.Object && sec.TryGetProperty("map", out var nested))
                {
                    CollectSourceMapJsonStrings(nested, target);
                }
            }
        }
    }

    private static string ComputeNormalizedTextSha256Hex(byte[] bytes)
    {
        // Strip CR in CRLF pairs so text fixture SHA-256 digests match across Windows (CRLF) and Linux (LF) checkouts.
        var normalized = new byte[bytes.Length];
        var outIdx = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == 0x0D && i + 1 < bytes.Length && bytes[i + 1] == 0x0A)
            {
                continue;
            }

            normalized[outIdx++] = bytes[i];
        }

        return Convert.ToHexStringLower(SHA256.HashData(normalized.AsSpan(0, outIdx)));
    }

    private static bool IsTextLikePath(string relPath, byte[] bytes)
    {
        var lower = relPath.ToLowerInvariant();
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

    private static bool IsBinaryTerrainMap(string relPath, byte[] bytes)
    {
        if (!relPath.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (relPath.EndsWith(".js.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".mjs.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".cjs.map", StringComparison.OrdinalIgnoreCase)
            || relPath.EndsWith(".css.map", StringComparison.OrdinalIgnoreCase))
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

    private static string[] ExtractRelevantBinaryRuns(byte[] bytes, bool isMediaAsset)
    {
        var runs = new List<string>();
        var start = -1;
        var prevRunWasVersion = false;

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
                if (len >= 4)
                {
                    var span = bytes.AsSpan(start, len);
                    var isVersionRun = len == 7
                        && (span[0] | 0x20) == 'v' && (span[1] | 0x20) == 'e'
                        && (span[2] | 0x20) == 'r' && (span[3] | 0x20) == 's'
                        && (span[4] | 0x20) == 'i' && (span[5] | 0x20) == 'o'
                        && (span[6] | 0x20) == 'n';

                    if (ShouldDecodeBinaryRun(span, isMediaAsset))
                    {
                        var decoded = Encoding.ASCII.GetString(span);
                        if (prevRunWasVersion && decoded == GfxEmbeddedVersion)
                        {
                            runs.Add("__gfx_ver__:" + decoded);
                        }
                        else
                        {
                            runs.Add(decoded);
                        }
                    }

                    prevRunWasVersion = isVersionRun;
                }
                else
                {
                    prevRunWasVersion = false;
                }

                start = -1;
            }
        }

        return runs.ToArray();
    }

    private static bool ShouldDecodeBinaryRun(ReadOnlySpan<byte> span, bool isMediaAsset)
    {
        // Fast byte-level precheck across all >= 4 byte printable runs before allocating strings.
        if (HasBinaryVendorTrigger(span, isMediaAsset))
        {
            return true;
        }

        if (span.Contains((byte)':') && (span.Contains((byte)'\\') || span.Contains((byte)'/')))
        {
            return true;
        }

        if (span.IndexOf((byte)'/') >= 0
            && (span.IndexOf("Users"u8) >= 0 || span.IndexOf("home"u8) >= 0 || span.IndexOf("/c/"u8) >= 0 || span.IndexOf("/d/"u8) >= 0))
        {
            return true;
        }

        if (span.Contains((byte)'@')
            || span.IndexOf("Work"u8) >= 0
            || span.IndexOf("HNMO-"u8) >= 0
            || span.IndexOf("hnmo-"u8) >= 0
            || span.IndexOf("qa-"u8) >= 0
            || span.IndexOf("nguyen"u8) >= 0
            || span.IndexOf("Nguyen"u8) >= 0
            || span.IndexOf("NGUYEN"u8) >= 0
            || span.IndexOf("PRIVATE KEY"u8) >= 0
            || span.IndexOf("github_pat_"u8) >= 0
            || span.IndexOf("glpat-"u8) >= 0
            || span.IndexOf("sk_live_"u8) >= 0
            || span.IndexOf("rk_live_"u8) >= 0
            || span.IndexOf("AKIA"u8) >= 0
            || span.IndexOf("AIza"u8) >= 0)
        {
            return true;
        }

        if (span.IndexOf((byte)'_') >= 0 && (span.IndexOf("gh"u8) >= 0 || span.IndexOf("live_"u8) >= 0))
        {
            return true;
        }

        if (span.IndexOf((byte)'-') >= 0 && span.IndexOf("xox"u8) >= 0)
        {
            return true;
        }

        if (span.Length >= 24 && (span.Contains((byte)'=') || span.Contains((byte)':')))
        {
            return true;
        }

        if (span.Length >= 7 && span.Contains((byte)'.') && ContainsAsciiDigit(span))
        {
            return true;
        }

        return false;
    }

    private static bool ContainsAsciiDigit(ReadOnlySpan<byte> span)
    {
        foreach (var b in span)
        {
            if (b >= (byte)'0' && b <= (byte)'9')
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasBinaryVendorTrigger(ReadOnlySpan<byte> span, bool isMediaAsset)
    {
        if (span.Length < 3)
        {
            return false;
        }

        Span<byte> window = stackalloc byte[3];
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        for (var i = 0; i <= span.Length - 3; i++)
        {
            var l0 = ToLowerAsciiLetter((char)span[i]);
            if (l0 < 0)
            {
                continue;
            }

            var l1 = ToLowerAsciiLetter((char)span[i + 1]);
            if (l1 < 0)
            {
                i += 1;
                continue;
            }

            var l2 = ToLowerAsciiLetter((char)span[i + 2]);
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
                if (!isMediaAsset || IsLikelyMediaBinaryIdentifierLeak(span, i))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private const string MediaBinaryNoiseChars = "^~{}[]`|<>";
    private static readonly byte[] MediaBinaryNoiseBytes = "^~{}[]`|<>"u8.ToArray();

    private static bool IsLikelyMediaBinaryIdentifierLeak(ReadOnlySpan<byte> span, int trigramIndex)
    {
        // Media/audio/font/image containers naturally produce random 3-byte collisions.
        // Require a clean identifier word boundary (>= 6 chars with word continuation, e.g. seq_payload)
        // and no raw PCM symbol noise so synthetic embedded leaks like seq_payload are caught cleanly.
        if (span.IndexOfAny(MediaBinaryNoiseBytes) >= 0)
        {
            return false;
        }

        static bool IsIdent(byte b) =>
            (b >= (byte)'A' && b <= (byte)'Z')
            || (b >= (byte)'a' && b <= (byte)'z')
            || (b >= (byte)'0' && b <= (byte)'9')
            || b == (byte)'_';

        var tokStart = trigramIndex;
        while (tokStart > 0 && IsIdent(span[tokStart - 1]))
        {
            tokStart--;
        }

        var tokEnd = trigramIndex + 3;
        while (tokEnd < span.Length && IsIdent(span[tokEnd]))
        {
            tokEnd++;
        }

        if (tokEnd - tokStart < 6)
        {
            return false;
        }

        var hasLowercaseSegment = false;
        for (var j = tokStart; j < tokEnd; j++)
        {
            if (span[j] == (byte)'_' && j - tokStart >= 3 && tokEnd - j - 1 >= 3)
            {
                // Require at least one lowercase letter in both segments around '_' to filter ALL-CAPS/PCM noise.
                var leftLower = false;
                var rightLower = false;
                for (var k = tokStart; k < j; k++)
                {
                    if (span[k] >= (byte)'a' && span[k] <= (byte)'z')
                    {
                        leftLower = true;
                        break;
                    }
                }

                for (var k = j + 1; k < tokEnd; k++)
                {
                    if (span[k] >= (byte)'a' && span[k] <= (byte)'z')
                    {
                        rightLower = true;
                        break;
                    }
                }

                if (leftLower && rightLower)
                {
                    hasLowercaseSegment = true;
                    break;
                }
            }
        }

        return hasLowercaseSegment;
    }

    private static bool IsLikelyMediaBinaryIdentifierLeak(ReadOnlySpan<char> text, int trigramIndex)
    {
        if (text.IndexOfAny(MediaBinaryNoiseChars) >= 0)
        {
            return false;
        }

        static bool IsIdent(char c) =>
            (c >= 'A' && c <= 'Z')
            || (c >= 'a' && c <= 'z')
            || (c >= '0' && c <= '9')
            || c == '_';

        var tokStart = trigramIndex;
        while (tokStart > 0 && IsIdent(text[tokStart - 1]))
        {
            tokStart--;
        }

        var tokEnd = trigramIndex + 3;
        while (tokEnd < text.Length && IsIdent(text[tokEnd]))
        {
            tokEnd++;
        }

        if (tokEnd - tokStart < 6)
        {
            return false;
        }

        for (var j = tokStart; j < tokEnd; j++)
        {
            if (text[j] == '_' && j - tokStart >= 3 && tokEnd - j - 1 >= 3)
            {
                var leftLower = false;
                var rightLower = false;
                for (var k = tokStart; k < j; k++)
                {
                    if (text[k] >= 'a' && text[k] <= 'z')
                    {
                        leftLower = true;
                        break;
                    }
                }

                for (var k = j + 1; k < tokEnd; k++)
                {
                    if (text[k] >= 'a' && text[k] <= 'z')
                    {
                        rightLower = true;
                        break;
                    }
                }

                if (leftLower && rightLower)
                {
                    return true;
                }
            }
        }

        return false;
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

    private sealed record FileSha256Entry(string RelativePath, string FileSha256Hex);

    private sealed record ScopedTokenHashEntry(string RelativePath, string TokenSha256Hex, byte[] TokenSha256Bytes)
    {
        public static ScopedTokenHashEntry FromSha256Hex(string relativePath, string tokenSha256Hex) =>
            new(relativePath, tokenSha256Hex, Convert.FromHexString(tokenSha256Hex));
    }

    private sealed record ScannedRepoFile(
        string RelativePath,
        string[] Lines,
        bool HasTextContent,
        string[] BinaryRuns,
        string? FileSha256Hex = null,
        bool HasMalformedSourceMap = false);
}
