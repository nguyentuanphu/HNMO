// <copyright file="NoGitHubLinksGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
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
    private static readonly string RepoSlug = string.Concat("nguyen", "tuanphu/HNMO");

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
        ".ozj", ".ozt", ".ozb", ".ozg", ".ozd", ".bmd", ".map", ".att",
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
        "docs/feature-audit-2026-11-20.md",
        "docs/feature-audit-shops-events-2026-11-20.md",
    };

    private static readonly AllowEntry[] NarrowAllowList =
    [
        new("client/web/public/fonts/DejaVuSans-LICENSE", $"https://dejavu-fonts.{GitHubHostIo}/"),
        new("client/web/public/vendor/three/examples/jsm/loaders/KTX2Loader.js", $"https://{GitHubHostCom}/mrdoob/three.js/pull/22928"),
        new("client/web/public/vendor/three/examples/jsm/utils/WorkerPool.js", $"https://{GitHubHostCom}/deepkolos"),
        new("client/src/bin/fonts/DejaVuSans-LICENSE", $"https://dejavu-fonts.{GitHubHostIo}/"),
        new("client/src/bin/fonts/LiberationSans-LICENSE", $"https://{GitHubHostCom}/liberationfonts"),
        new("client/src/bin/fonts/NotoSansJP-NOTICE", $"https://{GitHubHostCom}/notofonts/noto-cjk/"),
        new("client/src/source/Core/Color/OklchMix.cpp", $"https://bottosson.{GitHubHostIo}/posts/oklab/"),
        new("client/src/ThirdParty/cgltf/README.md", $"https://{GitHubHostCom}/jkuhlmann/cgltf"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/jkuhlmann/cgltf"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/KhronosGroup/glTF/tree/master/specification/2.0"),
        new("client/src/ThirdParty/cgltf/cgltf.h", $"https://{GitHubHostCom}/zserge/jsmn"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/nlohmann"),
        new("client/src/ThirdParty/json.hpp", $"https://nemequ.{GitHubHostIo}/hedley"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/abseil/abseil-cpp"),
        new("client/src/ThirdParty/json.hpp", $"https://cplusplus.{GitHubHostIo}/LWG/lwg-defects.html#2367"),
        new("client/src/ThirdParty/json.hpp", $"https://{GitHubHostCom}/NeuroJSON/jdata"),
        new("client/ConstantsReplacer/FileEncoding.cs", $"https://{GitHubHostCom}/khalidsalomao/SimpleHelpers.Net"),
        new("server/src/Web/Map/wwwroot/js/Stats.js", $"http://{GitHubHostCom}/mrdoob/stats.js"),
        new("server/src/Web/Shared/wwwroot/css/bootstrap.min.css", $"https://{GitHubHostCom}/twbs/bootstrap/blob/main/LICENSE"),
        new("server/src/Dapr/AdminPanel.Host/HNMO.AdminPanel.Host.csproj", $"https://{GitHubHostCom}/dotnet/sdk/issues/52089"),
        new("server/src/Dapr/GameServer.Host/HNMO.GameServer.Host.csproj", $"https://{GitHubHostCom}/dotnet/sdk/issues/52089"),
        new("server/src/Startup/HNMO.Startup.csproj", $"https://{GitHubHostCom}/dotnet/sdk/issues/52089"),
        new("server/src/Web/AdminPanel/HNMO.Web.AdminPanel.csproj", $"https://{GitHubHostCom}/dotnet/sdk/issues/52089"),
        new("server/src/DataModel/Configuration/GameVersion.cs", $"https://{GitHubHostCom}/Khdoop/mu-online-history"),
        new("server/src/Persistence/Initialization/IntroducedGameVersions.cs", $"https://{GitHubHostCom}/Khdoop/mu-online-history"),
        new("server/src/Persistence/EntityFramework/ConnectionConfigurator.cs", $"https://{GitHubHostCom}/dotnet/efcore/issues/34431"),
        new("server/docs-website/README.md", $"https://<user>.{GitHubHostIo}"),
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/advisories/GHSA-"),
    ];

    // Stripped on sibling branch docs/108-k5-strip-github-links (07d9ab780) & feat/108-data-dedup-zstd;
    // optional so this guard merges cleanly either before or after K5 docs cleanup lands.
    private static readonly AllowEntry[] TransitionalAllowList =
    [
        new("server/docs-website/README.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/docs-website/docs/admin-panel/game-configuration.md", $"https://{GitHubHostCom}/Khdoop/mu-online-history"),
        new("server/docs-website/docs/admin-panel/logs-and-monitoring.md", $"https://{GitHubHostCom}/serilog/serilog-settings-configuration"),
        new("server/docs-website/docs/admin-panel/logs-and-monitoring.md", $"https://{GitHubHostCom}/{RepoSlug}/issues"),
        new("server/docs-website/docs/admin-panel/plugins.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/PlugIns/Readme.md"),
        new("server/docs-website/docs/deployment/all-in-one-traefik.md", $"https://{GitHubHostCom}/git-guides/install-git"),
        new("server/docs-website/docs/deployment/all-in-one-traefik.md", $"https://{GitHubHostCom}/{RepoSlug}.git"),
        new("server/docs-website/docs/deployment/all-in-one.md", $"https://{GitHubHostCom}/git-guides/install-git"),
        new("server/docs-website/docs/deployment/all-in-one.md", $"https://{GitHubHostCom}/{RepoSlug}.git"),
        new("server/docs-website/docs/deployment/all-in-one.md", $"https://{GitHubHostCom}/grafana/docker-otel-lgtm"),
        new("server/docs-website/docs/deployment/distributed.md", $"https://{GitHubHostCom}/{RepoSlug}/issues?q=is%3Aissue%20state%3Aopen%20label%3Adistributed-deployment"),
        new("server/docs-website/docs/deployment/distributed.md", $"https://{GitHubHostCom}/{RepoSlug}.git"),
        new("server/docs-website/docs/deployment/distributed.md", $"https://{GitHubHostCom}/grafana/docker-otel-lgtm"),
        new("server/docs-website/docs/deployment/kubernetes.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/deploy/kubernetes/hnmo"),
        new("server/docs-website/docs/deployment/kubernetes.md", $"https://dapr.{GitHubHostIo}/helm-charts"),
        new("server/docs-website/docs/deployment/kubernetes.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/deploy/kubernetes/hnmo/values.yaml"),
        new("server/docs-website/docs/deployment/overview.md", $"https://{GitHubHostCom}/{RepoSlug}/issues?q=is%3Aissue%20state%3Aopen%20label%3Adistributed-deployment"),
        new("server/docs-website/docs/deployment/startup-parameters.md", $"https://{GitHubHostCom}/serilog/serilog-settings-configuration"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Interfaces"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Network/Connection.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/GameLogic/Views/IViewPlugIn.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Interfaces/GameEvent.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/DataModel/Configuration/GameConfiguration.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Persistence/EntityFramework/GameConfigurationRepository.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Persistence/IContext.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Persistence/IPlayerContext.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/DataModel/Entities/Account.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Persistence/IPersistenceContextProvider.cs"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Persistence/EntityFramework"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/dotnet/efcore"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/PlugIns/Readme.md"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/MasterSystem.md"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/GameMap.md"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/PacketStructureTests.md"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Progress.md"),
        new("server/docs-website/docs/development/architecture.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/AttributeSystem"),
        new("server/docs-website/docs/development/contributing.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/docs-website/docs/development/contributing.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/docs-website"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Network/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/AttributeSystem/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Pathfinding/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/PlugIns/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Persistence/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Persistence/EntityFramework/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Persistence/Initialization/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Network/Analyzer/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Network/Analyzer.WinForms/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/ClientErrorLogDecryptor/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/ChatServer/ExDbConnector/Readme.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/PacketStructureTests.md"),
        new("server/docs-website/docs/development/solution-structure.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs-website/README.md"),
        new("server/docs-website/docs/getting-started/docker.md", $"https://{GitHubHostCom}/git-guides/install-git"),
        new("server/docs-website/docs/getting-started/docker.md", $"https://{GitHubHostCom}/{RepoSlug}.git"),
        new("server/docs-website/docs/getting-started/from-source.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/AGENTS.md#building-and-running-tests"),
        new("server/docs-website/docs/getting-started/game-client.md", $"https://{GitHubHostCom}/{RepoSlug}/releases/download/v0.9.0/HNMO.ClientLauncher_0.9.6.zip"),
        new("server/docs-website/docs/getting-started/requirements.md", $"https://{GitHubHostCom}/{RepoSlug}/releases/download/v0.9.0/HNMO.ClientLauncher_0.9.6.zip"),
        new("server/docs-website/docs/intro.md", $"https://{GitHubHostCom}/dotnet/efcore"),
        new("server/docs-website/docs/intro.md", $"https://{GitHubHostCom}/{RepoSlug}/issues"),
        new("server/docs-website/docs/intro.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Network/Packets"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/docs/Packets"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/Readme.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/ServerToClient.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/ClientToServer.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/ConnectServer.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/ChatServer.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/Packets/PacketTypes.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/docs/PacketStructureTests.md"),
        new("server/docs-website/docs/reference/packets.md", $"https://{GitHubHostCom}/{RepoSlug}/tree/master/src/Network/Analyzer"),
        new("server/docs-website/docs/server-features/discord.md", $"https://{GitHubHostCom}/{RepoSlug}/blob/master/src/Discord/Provisioning/DefaultLayout.json"),
        new("server/docs-website/docs/server-features/discord.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/docs-website/docs/server-features/player-shop-currencies.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/src/Pathfinding/Readme.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/src/Persistence/EntityFramework/Readme.md", $"https://{GitHubHostCom}/{RepoSlug}"),
        new("server/src/Persistence/EntityFramework/Readme.md", $"https://{GitHubHostCom}/{RepoSlug}/issues/10"),
    ];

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

            var allowed = false;
            for (var j = 0; j < allowList.Count; j++)
            {
                var entry = allowList[j];
                if (string.Equals(relPath, entry.RelativePath, StringComparison.OrdinalIgnoreCase)
                    && rawLine.Contains(entry.RequiredSubstring, StringComparison.OrdinalIgnoreCase))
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
                        && rawLine.Contains(entry.RequiredSubstring, StringComparison.OrdinalIgnoreCase))
                    {
                        allowed = true;
                        break;
                    }
                }
            }

            if (!allowed)
            {
                violations.Add($"{relPath}:{i + 1}: {rawLine.Trim()}");
            }
        }

        return violations;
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

                    if (BinaryExtensions.Contains(Path.GetExtension(fullPath)))
                    {
                        return;
                    }

                    if (!TryReadTextLines(fullPath, out var lines))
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
                if (ShouldSkipNonShippedPath(relPath)
                    || BinaryExtensions.Contains(Path.GetExtension(relPath)))
                {
                    continue;
                }

                if (TryReadTextLines(file, out var lines))
                {
                    results.Add(new SurfaceTextFile(relPath, lines));
                }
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
