using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class PerOsUpgradeCompatibilityTests
{
    private string _root = string.Empty;
    private string _save = string.Empty;
    private string _work = string.Empty;
    private string? _previousHub;

    [SetUp]
    public void SetUp()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        this._work = Path.Combine(Path.GetTempPath(), "hnmo-upgrade-compat-" + Guid.NewGuid().ToString("N"));
        this._root = Path.Combine(this._work, "HNMO");
        this._save = Path.Combine(this._root, "save");
        Directory.CreateDirectory(this._save);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
        if (Directory.Exists(this._work))
        {
            try
            {
                Directory.Delete(this._work, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Test]
    public void PerOsPackage_WebAndServerRemainSelfContainedWithoutBundledRuntime()
    {
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "client", "web", "tools", "package-hnmo.sh");
        var perOsBlock = ExtractPerOsPackageBlock(File.ReadAllText(scriptPath));

        Assert.That(perOsBlock, Does.Contain("HNMO.Startup.csproj"));
        Assert.That(perOsBlock, Does.Contain("HNMO.Web.csproj"));
        Assert.That(perOsBlock, Does.Contain("--self-contained"));
        Assert.That(perOsBlock, Does.Not.Contain("--no-self-contained"));
        Assert.That(perOsBlock, Does.Contain("-p:PublishSingleFile=true"));
        Assert.That(perOsBlock, Does.Not.Contain("runtime_rids=(\"$RUNTIME\")"));
    }

    [Test]
    public void SetAutoStart_UsesBuildLaunchTargetInsteadOfBareProcessPath()
    {
        var repoRoot = FindRepoRoot();
        var controlEndpointsPath = Path.Combine(repoRoot, "client", "web", "bridge", "ControlEndpoints.cs");
        var source = File.ReadAllText(controlEndpointsPath);

        var match = Regex.Match(
            source,
            @"(?:private|internal) static void SetAutoStart\(bool enabled, string contentRoot\)\s*\{(?<body>.*?)\n    \}\s*\n\s*private static bool IsServiceInstalled",
            RegexOptions.Singleline);
        Assert.That(match.Success, Is.True, "Expected SetAutoStart method in ControlEndpoints.cs");
        var body = match.Groups["body"].Value;

        Assert.That(
            body,
            Does.Not.Contain("var exe = Environment.ProcessPath"),
            "SetAutoStart must not use raw Environment.ProcessPath (saves bare dotnet.exe without HNMO.dll).");
        Assert.That(
            body,
            Does.Contain("BuildLaunchTarget").Or.Contain("BuildAutoStart").Or.Contain("BuildWindowsRunValue"),
            "SetAutoStart must use BuildLaunchTarget / BuildAutoStart* helpers so dotnet.exe receives HNMO.dll.");

        // Behavioral verification for both self-contained (per-OS) and framework-dependent dotnet hosts.
        var winContentRoot = @"C:\Games\HNMO\web";
        var selfContainedExe = @"C:\Games\HNMO\web\HNMO.exe";
        var bundledDotnetExe = @"C:\Games\HNMO\runtime\win-x64\dotnet.exe";
        Assert.That(
            ControlEndpoints.BuildWindowsRunValue(winContentRoot, selfContainedExe),
            Is.EqualTo($"\"{selfContainedExe}\""));
        Assert.That(
            ControlEndpoints.BuildWindowsRunValue(winContentRoot, bundledDotnetExe),
            Is.EqualTo($"\"{bundledDotnetExe}\" \"{Path.Combine(winContentRoot, "HNMO.dll")}\""));
        Assert.That(
            ControlEndpoints.BuildWindowsServiceBinPath(winContentRoot, bundledDotnetExe),
            Is.EqualTo($"\\\"{bundledDotnetExe}\\\" \\\"{Path.Combine(winContentRoot, "HNMO.dll")}\\\" --contentRoot \\\"{winContentRoot}\\\" --service"));

        var unixContentRoot = "/opt/hnmo/web";
        var bundledUnixDotnet = "/opt/hnmo/runtime/linux-x64/dotnet";
        var unixDll = Path.Combine(unixContentRoot, "HNMO.dll");
        var unixDotnetDir = Path.GetDirectoryName(bundledUnixDotnet)!;
        var desktop = ControlEndpoints.BuildLinuxDesktopEntry(unixContentRoot, bundledUnixDotnet);
        Assert.That(desktop, Does.Contain($"DOTNET_ROOT={unixDotnetDir}"));
        Assert.That(desktop, Does.Contain("DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo/save/bundle-extract"));
        Assert.That(desktop, Does.Contain(unixDll));
        var systemdUnit = ControlEndpoints.BuildLinuxSystemdUnit(unixContentRoot, bundledUnixDotnet);
        Assert.That(systemdUnit, Does.Contain($"Environment=\"DOTNET_ROOT={unixDotnetDir}\""));
        Assert.That(systemdUnit, Does.Contain("Environment=\"DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo/save/bundle-extract\""));
        Assert.That(systemdUnit, Does.Contain($"\"{bundledUnixDotnet}\" \"{unixDll}\""));

        var macContentRoot = "/Applications/HNMO/web";
        var bundledMacDotnet = "/Applications/HNMO/runtime/osx-arm64/dotnet";
        var macDll = Path.Combine(macContentRoot, "HNMO.dll");
        var macDotnetDir = Path.GetDirectoryName(bundledMacDotnet)!;
        var plist = ControlEndpoints.BuildMacOsLaunchAgentPlist(macContentRoot, bundledMacDotnet);
        Assert.That(plist, Does.Contain($"<string>{bundledMacDotnet}</string><string>{macDll}</string>"));
        Assert.That(plist, Does.Contain($"<key>DOTNET_ROOT</key><string>{macDotnetDir}</string>"));
        Assert.That(plist, Does.Contain("<key>DOTNET_BUNDLE_EXTRACT_BASE_DIR</key><string>/Applications/HNMO/save/bundle-extract</string>"));
    }

    [Test]
    public void BundleExtractBaseDir_ConfiguredForSystemdDesktopLaunchdStartScriptAndSpawner()
    {
        var linuxUnit = ControlEndpoints.BuildLinuxSystemdUnit("/opt/hnmo/web", "/opt/hnmo/web/HNMO");
        Assert.That(linuxUnit, Does.Not.Contain("DOTNET_ROOT="));
        Assert.That(linuxUnit, Does.Contain("Environment=\"DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo/save/bundle-extract\""));

        var escapedUnit = ControlEndpoints.BuildLinuxSystemdUnit("/opt/hnmo 100%/web/", "/opt/hnmo 100%/web/HNMO");
        Assert.That(escapedUnit, Does.Contain("Environment=\"DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo 100%%/save/bundle-extract\""));

        var desktop = ControlEndpoints.BuildLinuxDesktopEntry("/opt/hnmo/web", "/opt/hnmo/web/HNMO");
        Assert.That(desktop, Does.Contain("\"/usr/bin/env\" \"DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo/save/bundle-extract\" \"/opt/hnmo/web/HNMO\""));

        var specialContentRoot = """/opt/hnmo a\b"c$d`e%f/web""";
        var specialExe = """/opt/hnmo a\b"c$d`e%f/web/HNMO""";
        var specialDesktop = ControlEndpoints.BuildLinuxDesktopEntry(specialContentRoot, specialExe);
        var expectedEnvArg = """DOTNET_BUNDLE_EXTRACT_BASE_DIR=/opt/hnmo a\\\\b\\"c\\$d\\`e%%f/save/bundle-extract""";
        Assert.That(
            specialDesktop,
            Does.Contain($"\"{expectedEnvArg}\""),
            "XDG Desktop Entry Exec requires double-quoted escaping followed by string-layer backslash escaping.");

        var plist = ControlEndpoints.BuildMacOsLaunchAgentPlist("/Applications/HNMO/web", "/Applications/HNMO/web/HNMO");
        Assert.That(plist, Does.Contain("<key>EnvironmentVariables</key><dict><key>DOTNET_BUNDLE_EXTRACT_BASE_DIR</key><string>/Applications/HNMO/save/bundle-extract</string></dict>"));

        var expectedExtractDir = Path.Combine(this._save, "bundle-extract");
        var env = new Dictionary<string, string?>();
        Assert.That(GameLauncher.ApplyBundleExtractDirectory(env, this._save), Is.EqualTo(expectedExtractDir));
        Assert.That(env[GameLauncher.BundleExtractBaseDirEnvironmentVariable], Is.EqualTo(expectedExtractDir));
        Assert.That(Directory.Exists(expectedExtractDir), Is.True);

        var presetEnv = new Dictionary<string, string?> { [GameLauncher.BundleExtractBaseDirEnvironmentVariable] = "/custom/extract" };
        Assert.That(GameLauncher.ApplyBundleExtractDirectory(presetEnv, this._save, onlyIfUnset: true), Is.EqualTo("/custom/extract"));
        Assert.That(presetEnv[GameLauncher.BundleExtractBaseDirEnvironmentVariable], Is.EqualTo("/custom/extract"));

        var blankEnv = new Dictionary<string, string?> { [GameLauncher.BundleExtractBaseDirEnvironmentVariable] = "   " };
        Assert.That(GameLauncher.ApplyBundleExtractDirectory(blankEnv, this._save, onlyIfUnset: true), Is.EqualTo(expectedExtractDir));
        Assert.That(blankEnv[GameLauncher.BundleExtractBaseDirEnvironmentVariable], Is.EqualTo(expectedExtractDir));

        var emptySaveEnv = new Dictionary<string, string?>();
        Assert.That(GameLauncher.ApplyBundleExtractDirectory(emptySaveEnv, " "), Is.Null);
        Assert.That(emptySaveEnv.ContainsKey(GameLauncher.BundleExtractBaseDirEnvironmentVariable), Is.False);

        var repoRoot = FindRepoRoot();
        var startScriptPath = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "start-hnmo.sh");
        var startScript = File.ReadAllText(startScriptPath);
        Assert.That(startScript, Does.Not.Contain("\r"), "start-hnmo.sh must keep pure LF line endings.");
        var guardIdx = startScript.IndexOf("if [ -z \"${DOTNET_BUNDLE_EXTRACT_BASE_DIR:-}\" ]; then", StringComparison.Ordinal);
        var mkdirIdx = startScript.IndexOf("mkdir -p \"$root_dir/$DATA_DIR/bundle-extract\"", StringComparison.Ordinal);
        var exportIdx = startScript.IndexOf("export DOTNET_BUNDLE_EXTRACT_BASE_DIR=\"$root_dir/$DATA_DIR/bundle-extract\"", StringComparison.Ordinal);
        var execIdx = startScript.IndexOf("\nexec ", StringComparison.Ordinal);
        Assert.That(guardIdx, Is.GreaterThanOrEqualTo(0));
        Assert.That(mkdirIdx, Is.GreaterThan(guardIdx));
        Assert.That(exportIdx, Is.GreaterThan(mkdirIdx));
        Assert.That(execIdx, Is.GreaterThan(exportIdx));
    }

    [Test]
    public async Task Upgrade_107To108_PreservesAutoStartAndServiceEntryPointsAndRollbackAsync()
    {
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "client", "web", "tools", "package-hnmo.sh");
        var perOsBlock = ExtractPerOsPackageBlock(File.ReadAllText(scriptPath));
        var isPerOsSelfContained = perOsBlock.Contains("--self-contained", StringComparison.Ordinal)
            && !perOsBlock.Contains("--no-self-contained", StringComparison.Ordinal)
            && perOsBlock.Contains("-p:PublishSingleFile=true", StringComparison.Ordinal);

        var hostTarget = HnmoUpdater.CurrentHostTarget();
        if (hostTarget is "portable" or "macos")
        {
            hostTarget = "win-x64";
        }

        var isWindows = hostTarget == "win-x64";
        var webExeRel = isWindows ? "web/HNMO.exe" : "web/HNMO";
        var serverExeRel = isWindows ? "server/HNMO.Startup.exe" : "server/HNMO.Startup";
        var rid = hostTarget;

        var key = TestKey.Create();

        // Real 1.0.7 per-OS package layout: self-contained server and single-file self-contained web apphost, no runtime/<rid>.
        var files107 = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [serverExeRel] = Encoding.UTF8.GetBytes("1.0.7-self-contained-startup"),
            ["server/HNMO.Startup.dll"] = Encoding.UTF8.GetBytes("1.0.7-startup-dll"),
            [webExeRel] = Encoding.UTF8.GetBytes("1.0.7-self-contained-web"),
            ["start-hnmo.sh"] = Encoding.UTF8.GetBytes("#!/bin/sh\n"),
        };
        var release107 = MakeSignedRelease("1.0.7", files107, key, hostTarget);
        InstallRelease(this._root, release107, key);

        // Record exact 1.0.7 entry points saved in HKCU Run key and Windows Service binPath.
        var webExeFull = Path.Combine(this._root, webExeRel.Replace('/', Path.DirectorySeparatorChar));
        var serviceBinPath = ControlEndpoints.BuildWindowsServiceBinPath(Path.Combine(this._root, "web"), webExeFull);
        Assert.That(serviceBinPath, Does.Contain($"\\\"{webExeFull}\\\""));

        // 1.0.8 per-OS layout derived directly from package-hnmo.sh's per-OS publish mode (single-file HNMO.Startup, no loose server/HNMO.Startup.dll).
        var files108 = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [serverExeRel] = Encoding.UTF8.GetBytes("1.0.8-startup"),
            [webExeRel] = Encoding.UTF8.GetBytes(isPerOsSelfContained ? "1.0.8-self-contained-web" : "1.0.8-framework-dependent-apphost"),
            ["start-hnmo.sh"] = Encoding.UTF8.GetBytes("#!/bin/sh\n"),
        };
        if (!isPerOsSelfContained)
        {
            files108["web/HNMO.dll"] = Encoding.UTF8.GetBytes("1.0.8-web-dll");
            files108[$"runtime/{rid}/dotnet" + (isWindows ? ".exe" : string.Empty)] = Encoding.UTF8.GetBytes("1.0.8-runtime");
        }

        var release108 = MakeSignedRelease("1.0.8", files108, key, hostTarget);
        var updater = new HnmoUpdater(
            this._root,
            this._save,
            ReserveUnusedPort(),
            ReserveUnusedPort(),
            new StubFactory(release108),
            NullLogger.Instance,
            () => "aaaa1111bbbb2222",
            () => "cccc3333dddd4444",
            new UpdateTrust([key.PublicPem]));

        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True, status.OfferProblem);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var moved = UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });

        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.8"));
        Assert.That(File.Exists(webExeFull), Is.True, "Upgraded 1.0.8 must preserve web/HNMO(.exe) for existing 1.0.7 Run keys and services.");
        Assert.That(
            File.Exists(Path.Combine(this._root, "web", "HNMO.dll")),
            Is.False,
            "Per-OS web/HNMO(.exe) must remain single-file self-contained so 1.0.7 Run keys and services work without DOTNET_ROOT.");
        Assert.That(
            Directory.Exists(Path.Combine(this._root, "runtime", rid)),
            Is.False,
            "Per-OS builds must not depend on an external runtime/<rid> folder.");

        // Updater runner host for self-contained web/HNMO(.exe) stays self-contained when DOTNET_ROOT is stripped.
        var runner = Path.Combine(this._save, "updates", "runner");
        Assert.That(HnmoUpdater.PrepareRunnerHost(runner, this._root, webExeFull), Is.EqualTo(webExeFull));

        // Rollback 1.0.8 -> 1.0.7 cleanly restores the 1.0.7 package.
        UpdateApplier.PutBack(moved);
        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.7"));
        Assert.That(File.ReadAllText(webExeFull), Is.EqualTo("1.0.7-self-contained-web"));
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "HNMO.Startup.dll")), Is.EqualTo("1.0.7-startup-dll"));
    }

    [Test]
    public async Task Upgrade_107To108_RemovesLooseServerAssembliesToBackupAndPreservesDataAsync()
    {
        var hostTarget = HnmoUpdater.CurrentHostTarget();
        if (hostTarget is "portable" or "macos")
        {
            hostTarget = "win-x64";
        }

        var isWindows = hostTarget == "win-x64";
        var webExeRel = isWindows ? "web/HNMO.exe" : "web/HNMO";
        var serverExeRel = isWindows ? "server/HNMO.Startup.exe" : "server/HNMO.Startup";
        var rid = hostTarget;
        var key = TestKey.Create();

        var looseServerFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["server/HNMO.Startup.dll"] = "1.0.7-startup-dll",
            ["server/HNMO.GameLogic.dll"] = "1.0.7-gamelogic-dll",
            ["server/SomeDep.dll"] = "1.0.7-somedep-dll",
            ["server/SomeDep.deps.json"] = "{\"targets\":{}}",
        };

        var files107 = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [serverExeRel] = Encoding.UTF8.GetBytes("1.0.7-startup"),
            [webExeRel] = Encoding.UTF8.GetBytes("1.0.7-web"),
            ["start-hnmo.sh"] = Encoding.UTF8.GetBytes("#!/bin/sh\n"),
            [$"runtime/{rid}/keep.txt"] = Encoding.UTF8.GetBytes("runtime-keep"),
            ["server/appsettings.json"] = Encoding.UTF8.GetBytes("{\"keep\":true}"),
        };
        foreach (var (rel, content) in looseServerFiles)
        {
            files107[rel] = Encoding.UTF8.GetBytes(content);
        }

        var files108 = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [serverExeRel] = Encoding.UTF8.GetBytes("1.0.8-singlefile-startup"),
            [webExeRel] = Encoding.UTF8.GetBytes("1.0.8-singlefile-web"),
            ["start-hnmo.sh"] = Encoding.UTF8.GetBytes("#!/bin/sh\n"),
            [$"runtime/{rid}/keep.txt"] = Encoding.UTF8.GetBytes("runtime-keep"),
            ["server/appsettings.json"] = Encoding.UTF8.GetBytes("{\"keep\":true}"),
        };

        var release107 = MakeSignedRelease("1.0.7", files107, key, hostTarget);
        var release108 = MakeSignedRelease("1.0.8", files108, key, hostTarget);
        InstallRelease(this._root, release107, key);

        // Host-owned plugin config, untracked runtime marker, and save data must survive untouched.
        var pluginConfigPath = Path.Combine(this._root, "server", "plugins", "custom.json");
        Directory.CreateDirectory(Path.GetDirectoryName(pluginConfigPath)!);
        File.WriteAllText(pluginConfigPath, "{\"plugin\":true}");
        var runtimeExtraPath = Path.Combine(this._root, "runtime", rid, "host-extra.txt");
        File.WriteAllText(runtimeExtraPath, "runtime-extra");
        var saveDataPath = Path.Combine(this._save, "user-data.txt");
        File.WriteAllText(saveDataPath, "player-save");

        var manifest107 = new UpdateManifest("1.0.7", "stamp", [.. release107.Contents.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new UpdateFile(kv.Key, kv.Value.Length, Sha(kv.Value)))]);
        var manifest108 = new UpdateManifest("1.0.8", "stamp", [.. release108.Contents.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new UpdateFile(kv.Key, kv.Value.Length, Sha(kv.Value)))]);
        var (_, diffRemoves) = HnmoUpdater.Diff(manifest107, manifest108);
        Assert.That(diffRemoves, Is.EquivalentTo(looseServerFiles.Keys));

        var updater = new HnmoUpdater(
            this._root,
            this._save,
            ReserveUnusedPort(),
            ReserveUnusedPort(),
            new StubFactory(release108),
            NullLogger.Instance,
            () => "aaaa1111bbbb2222",
            () => "cccc3333dddd4444",
            new UpdateTrust([key.PublicPem]));

        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True, status.OfferProblem);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        Assert.That(plan.Removes, Is.EquivalentTo(looseServerFiles.Keys));

        var moved = UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });

        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.8"));
        Assert.That(File.ReadAllText(Path.Combine(this._root, serverExeRel.Replace('/', Path.DirectorySeparatorChar))), Is.EqualTo("1.0.8-singlefile-startup"));

        foreach (var (rel, content) in looseServerFiles)
        {
            var livePath = Path.Combine(this._root, rel.Replace('/', Path.DirectorySeparatorChar));
            var backupPath = Path.Combine(this._save, "updates", "1.0.8", "backup", rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(livePath), Is.False, $"{rel} should be removed from server/ on single-file 1.0.8 upgrade.");
            Assert.That(File.Exists(backupPath), Is.True, $"{rel} should be moved to backup for rollback.");
            Assert.That(File.ReadAllText(backupPath), Is.EqualTo(content));
        }

        Assert.That(File.ReadAllText(Path.Combine(this._root, "runtime", rid, "keep.txt")), Is.EqualTo("runtime-keep"));
        Assert.That(File.ReadAllText(runtimeExtraPath), Is.EqualTo("runtime-extra"));
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "appsettings.json")), Is.EqualTo("{\"keep\":true}"));
        Assert.That(File.ReadAllText(pluginConfigPath), Is.EqualTo("{\"plugin\":true}"));
        Assert.That(File.ReadAllText(saveDataPath), Is.EqualTo("player-save"));

        UpdateApplier.PutBack(moved);
        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.7"));
        Assert.That(File.ReadAllText(Path.Combine(this._root, serverExeRel.Replace('/', Path.DirectorySeparatorChar))), Is.EqualTo("1.0.7-startup"));
        foreach (var (rel, content) in looseServerFiles)
        {
            var livePath = Path.Combine(this._root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(livePath), Is.True, $"{rel} should be restored on rollback.");
            Assert.That(File.ReadAllText(livePath), Is.EqualTo(content));
        }

        Assert.That(File.ReadAllText(Path.Combine(this._root, "runtime", rid, "keep.txt")), Is.EqualTo("runtime-keep"));
        Assert.That(File.ReadAllText(runtimeExtraPath), Is.EqualTo("runtime-extra"));
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "appsettings.json")), Is.EqualTo("{\"keep\":true}"));
        Assert.That(File.ReadAllText(pluginConfigPath), Is.EqualTo("{\"plugin\":true}"));
        Assert.That(File.ReadAllText(saveDataPath), Is.EqualTo("player-save"));
    }

    private static string ExtractPerOsPackageBlock(string scriptText)
    {
        var start = scriptText.IndexOf("if [ \"$RUNTIME\" = portable ] || [ \"$RUNTIME\" = macos ]; then", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "Could not locate runtime switch in package-hnmo.sh");
        var elseIdx = scriptText.IndexOf("\nelse\n", start, StringComparison.Ordinal);
        if (elseIdx < 0)
        {
            elseIdx = scriptText.IndexOf("\r\nelse\r\n", start, StringComparison.Ordinal);
        }

        Assert.That(elseIdx, Is.GreaterThan(start), "Could not locate per-OS else branch in package-hnmo.sh");
        var fiIdx = scriptText.IndexOf("\nfi\n", elseIdx, StringComparison.Ordinal);
        if (fiIdx < 0)
        {
            fiIdx = scriptText.IndexOf("\r\nfi\r\n", elseIdx, StringComparison.Ordinal);
        }

        Assert.That(fiIdx, Is.GreaterThan(elseIdx), "Could not locate end of per-OS branch in package-hnmo.sh");
        return scriptText[elseIdx..fiIdx];
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION"))
                && Directory.Exists(Path.Combine(dir.FullName, "client", "web", "tools")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repository root.");
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static int ReserveUnusedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void InstallRelease(string root, SignedRelease release, TestKey key)
    {
        foreach (var (path, bytes) in release.Contents)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        File.WriteAllBytes(Path.Combine(root, "manifest.json"), release.Manifest);
        File.WriteAllBytes(Path.Combine(root, HnmoUpdater.SignatureFileName), release.Signature);
    }

    private static SignedRelease MakeSignedRelease(string version, Dictionary<string, byte[]> filesMap, TestKey key, string target)
    {
        var contents = new Dictionary<string, byte[]>(filesMap, StringComparer.Ordinal);
        var (platform, arch) = target switch
        {
            "win-x64" => ("windows", "x64"),
            "linux-x64" => ("linux", "x64"),
            "linux-arm64" => ("linux", "arm64"),
            _ => ("windows", "x64"),
        };
        var metadata = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["buildId"] = "20261217T010203Z-0123456789ab-1a2b3c4d",
            ["commitSha"] = "0123456789abcdef0123456789abcdef01234567",
            ["shortSha"] = "0123456789ab",
            ["builtAtUtc"] = "20261217T01:02:03Z",
            ["dirty"] = false,
            ["revisionState"] = "clean",
            ["source"] = "ci",
            ["packageTarget"] = target,
            ["platform"] = platform,
            ["architecture"] = arch,
            ["ciRunId"] = "1",
            ["ciRunAttempt"] = "1",
        };
        var versionJson = new JsonObject
        {
            ["version"] = version,
            ["build"] = "HNMO-x-20261217",
            ["buildMetadata"] = metadata.DeepClone(),
        };
        contents["version.json"] = Encoding.UTF8.GetBytes(versionJson.ToJsonString());

        var files = contents.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new JsonObject
        {
            ["path"] = kv.Key,
            ["size"] = kv.Value.Length,
            ["sha256"] = Sha(kv.Value),
            ["exec"] = false,
        }).ToList();

        var manifest = new JsonObject
        {
            ["version"] = version,
            ["build"] = "HNMO-x-20261217",
            ["files"] = new JsonArray([.. files.Select(f => f.DeepClone())]),
            ["buildMetadata"] = metadata.DeepClone(),
            ["channel"] = "official",
        };
        var manifestBytes = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        return new SignedRelease(version, contents, files, metadata, manifestBytes, key.SignatureFile(manifestBytes));
    }

    private sealed record SignedRelease(
        string Version,
        Dictionary<string, byte[]> Contents,
        List<JsonObject> Files,
        JsonObject Metadata,
        byte[] Manifest,
        byte[] Signature);

    private sealed class TestKey
    {
        private Ed25519PrivateKeyParameters _private = null!;

        public byte[] PublicPem { get; private set; } = [];

        public string KeyId => UpdateTrust.KeyIdOf(this.PublicPem)!;

        public static TestKey Create()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var pair = generator.GenerateKeyPair();
            using var text = new StringWriter();
            var writer = new PemWriter(text);
            writer.WriteObject(pair.Public);
            writer.Writer.Flush();
            return new TestKey { _private = (Ed25519PrivateKeyParameters)pair.Private, PublicPem = Encoding.ASCII.GetBytes(text.ToString()) };
        }

        public byte[] SignatureFile(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, this._private);
            signer.BlockUpdate(data, 0, data.Length);
            var signature = Convert.ToBase64String(signer.GenerateSignature());
            return Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"algorithm":"Ed25519","keyId":"{{this.KeyId}}","signature":"{{signature}}"}""" + "\n");
        }
    }

    private sealed class StubFactory(SignedRelease release) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler(release), disposeHandler: true);
    }

    private sealed class StubHandler(SignedRelease release) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/update-check")
            {
                var answer = new JsonObject
                {
                    ["manifestVersion"] = release.Version,
                    ["downloadBase"] = "https://hub.example/api/update-file",
                    ["token"] = "short-lived-token",
                    ["files"] = new JsonArray([.. release.Files.Select(f => f.DeepClone())]),
                    ["buildMetadata"] = release.Metadata.DeepClone(),
                    ["signedManifest"] = Convert.ToBase64String(release.Manifest),
                    ["manifestSignature"] = Convert.ToBase64String(release.Signature),
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(answer.ToJsonString()),
                    RequestMessage = request,
                });
            }

            var path = Uri.UnescapeDataString(request.RequestUri.Query.Replace("?path=", string.Empty, StringComparison.Ordinal));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(release.Contents[path]),
                RequestMessage = request,
            });
        }
    }
}
