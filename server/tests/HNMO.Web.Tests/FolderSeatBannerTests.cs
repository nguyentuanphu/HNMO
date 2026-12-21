// <copyright file="FolderSeatBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Owner decision i326: the blocked folder-seat banner shows only folder names to remote requests (and null
/// <see cref="HttpContext"/>), and reveals full paths only to host-computer requests inside <c>&lt;details&gt;</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FolderSeatBannerTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousStateFile;
    private string? _previousFallbackDir;
    private string _previousMachineId = string.Empty;
    private CultureInfo _previousUiCulture = null!;
    private CultureInfo _previousCulture = null!;

    /// <summary>Prepares an isolated seats directory and resets global seat state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-seat-banner-");
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousFallbackDir = FolderSeat.FallbackDirectoryOverrideForTests;
        this._previousMachineId = DeveloperHub.MachineId;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousCulture = CultureInfo.CurrentCulture;

        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = "mach-banner-test";
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = Path.Combine(this._dir.FullName, "fallback");
    }

    /// <summary>Restores global state and cleans up the temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = this._previousFallbackDir;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.MachineId = this._previousMachineId;
        DeveloperHub.ResetMemoryState();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.DisplayNameOf"/> and <see cref="FolderSeatStatus.LooksLikeFullPath"/> cross-platform.</summary>
    [Test]
    public void DisplayNameOfHandlesPathsAndSentinels()
    {
        var cases = new[]
        {
            (Entry: WinPath("HNMO", "RC-TEST"), Name: "RC-TEST", FullPath: true),
            (Entry: WinPath("HNMO", "RC-TEST") + '\\', Name: "RC-TEST", FullPath: true),
            (Entry: "/srv/hnmo/RC-TEST", Name: "RC-TEST", FullPath: true),
            (Entry: "/srv/hnmo/RC-TEST/", Name: "RC-TEST", FullPath: true),
            (Entry: "seat directory unavailable", Name: "seat directory unavailable", FullPath: false),
            (Entry: "?", Name: "?", FullPath: false),
            (Entry: "0123456789abcdef", Name: "0123456789abcdef", FullPath: false),
            (Entry: string.Empty, Name: "?", FullPath: false),
            (Entry: "   ", Name: "?", FullPath: false),
            (Entry: "/", Name: "?", FullPath: true),
            (Entry: WinPath(string.Empty), Name: "?", FullPath: true),
            (Entry: WinPath(string.Empty).ToLowerInvariant().Replace('\\', '/'), Name: "?", FullPath: true),
            (Entry: "\\\\", Name: "?", FullPath: true),
            (Entry: @"\\server", Name: "?", FullPath: true),
            (Entry: "//server/", Name: "?", FullPath: true),
            (Entry: @"\\server\share", Name: "share", FullPath: true),
            (Entry: string.Concat("D", ":", "plan.hnmo"), Name: "plan.hnmo", FullPath: true),
            (Entry: string.Concat("D", ":"), Name: "?", FullPath: true),
            (Entry: WinPath("license.hnmo"), Name: "license.hnmo", FullPath: true),
            (Entry: "/license.hnmo", Name: "license.hnmo", FullPath: true),
            (Entry: string.Concat("D", ":", "folder"), Name: "folder", FullPath: true),
            (Entry: "s:6", Name: "s:6", FullPath: false),
            (Entry: "v:1", Name: "v:1", FullPath: false),
        };

        Assert.Multiple(() =>
        {
            foreach (var (entry, expectedName, expectedFullPath) in cases)
            {
                Assert.That(FolderSeatStatus.DisplayNameOf(entry), Is.EqualTo(expectedName), entry);
                Assert.That(FolderSeatStatus.LooksLikeFullPath(entry), Is.EqualTo(expectedFullPath), entry);
            }
        });
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.ScrubPaths"/> strips parent directories for exact, child, sibling, and standalone parent matches.</summary>
    [Test]
    public void ScrubPathsRemovesParentDirectoriesAcrossSeparators()
    {
        var dataRoot = WinPath("Users", "alice", "HNMO", "Data");
        var childSlash = dataRoot.Replace('\\', '/') + "/Items/Group00_Sword.json";
        var planFile = WinPath("SecretPlans", "custom-plan.hnmo");
        var siblingTmp = WinPath("SecretPlans", "custom-plan.hnmo.tmp");
        var parentOnly = WinPath("SecretPlans");

        Assert.Multiple(() =>
        {
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Access to '{childSlash}' denied.", dataRoot),
                Is.EqualTo("Access to 'Data/Items/Group00_Sword.json' denied."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Locked '{siblingTmp}'.", planFile),
                Is.EqualTo("Locked 'custom-plan.hnmo.tmp'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Missing '{parentOnly}'.", planFile),
                Is.EqualTo("Missing '?'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Denied '{planFile.ToUpperInvariant()}'.", planFile),
                Is.EqualTo("Denied 'custom-plan.hnmo'."));
            Assert.That(FolderSeatStatus.ScrubPaths(null, planFile), Is.EqualTo(string.Empty));
        });
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.ScrubPaths"/> normalizes <c>..</c>, macOS <c>/private/...</c> aliases, root files, drive-relative paths, bare UNC, and <c>ScrubAbsolutePathsInText</c>.</summary>
    [Test]
    public void ScrubPathsHandlesNormalizationMacPrivateRootDriveRelativeAndUnc()
    {
        var unnormalizedWin = WinPath("HNMO", "server", "..", "save", "hnmo-settings.json");
        var normalizedWin = WinPath("HNMO", "save", "hnmo-settings.json");
        var rootPlan = WinPath("license.hnmo");
        var rootSibling = WinPath("other.hnmo");
        var rootTmp = WinPath("license.hnmo.tmp");
        var rootOnly = WinPath(string.Empty);
        var driveRelative = string.Concat("D", ":", "plan.hnmo");
        var serverDir = WinPath("HNMO", "server");
        var serverTmp = Path.Combine(serverDir, "license.hnmo.tmp");
        var macVarPath = "/var/folders/ab/save/license.hnmo";
        var macPrivatePath = "/private/var/folders/ab/save/license.hnmo";

        Assert.Multiple(() =>
        {
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Missing '{normalizedWin}'.", unnormalizedWin),
                Is.EqualTo("Missing 'hnmo-settings.json'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Error at '{macPrivatePath}'.", macVarPath),
                Is.EqualTo("Error at 'license.hnmo'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Error at '{macVarPath}'.", macPrivatePath),
                Is.EqualTo("Error at 'license.hnmo'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Locked '{rootTmp}' and '{rootSibling}' at '{rootOnly}'.", rootPlan),
                Is.EqualTo("Locked 'license.hnmo.tmp' and 'other.hnmo' at '?'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Cannot open '{driveRelative}'.", driveRelative),
                Is.EqualTo("Cannot open 'plan.hnmo'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths(@"Unreachable '\\server' and '\\server\share\file.txt'.", @"\\server"),
                Is.EqualTo(@"Unreachable '?' and 'file.txt'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths(@"Unreachable '\\server2\share\file.txt' and '\\server2'.", @"\\server"),
                Is.EqualTo("Unreachable 'file.txt' and '?'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Cannot open '{WinPath("SecretBackup", "other.hnmo")}'.", rootPlan),
                Is.EqualTo("Cannot open 'other.hnmo'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Locked '{serverTmp}'.", Path.Combine(serverDir, "license.hnmo")),
                Is.EqualTo("Locked 'license.hnmo.tmp'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths("Missing //server/share/file.txt and D:sub\\plan.hnmo and D:plan.cfg.", driveRelative),
                Is.EqualTo("Missing file.txt and plan.hnmo and plan.cfg."));
            Assert.That(
                FolderSeatStatus.ScrubPaths("Tokens s:6 v:1 d:123 stay intact.", driveRelative),
                Is.EqualTo("Tokens s:6 v:1 d:123 stay intact."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"GET https://example.com/-/var/log/a.txt failed reading {normalizedWin} and /srv/hnmo/save/a.log."),
                Is.EqualTo("GET https://example.com/-/var/log/a.txt failed reading hnmo-settings.json and a.log."));
        });
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.ScrubAbsolutePathsInText"/> redacts quoted and unquoted paths containing spaces without swallowing trailing prose.</summary>
    [Test]
    public void ScrubAbsolutePathsInTextHandlesPathsWithSpacesAndTrailingProse()
    {
        var userExe = WinPath("Users", "Anh Tran", "HNMO", "server", "HNMO.Startup.exe");
        var userExeSlash = userExe.Replace('\\', '/');
        var unicodeExe = WinPath("Users", "Nguyễn Tuấn", "HNMO", "server", "HNMO.Startup.exe");
        var apostropheExe = WinPath("Users", "O'Brien", "HNMO", "server", "HNMO.Startup.exe");
        var programFilesExe = WinPath("Program Files", "My App", "bin", "server.exe");
        var programFiles86Exe = WinPath("Program Files (x86)", "My App", "bin", "server.exe");
        var spacedFolder = WinPath("Users", "Anh Tran", "HNMO", "My Server Folder") + '\\';
        var spacedFinal = WinPath("Users", "Anh Tran", "HNMO", "My App.exe");
        var otherExe = WinPath("Users", "Bob Smith", "Other App", "worker.exe");
        var driveRoot = WinPath(string.Empty);
        var macApp = PosixPath("Users", "Anh Tran", "Library", "Application Support", "HNMO", "app.dll");
        var linuxScript = PosixPath("home", "my user", "hnmo", "My App", "run.sh");
        var linuxColonFile = PosixPath("home", "my user", "file:1");
        var linuxColonProse = PosixPath("home", "my user", "file: permission denied");
        var volumeDll = "/Volumes/My Drive/HNMO/server.dll";
        var uncBackslash = @"\\server\my share\my folder\file.txt";
        var uncSlash = "//server/my share/my folder/file.txt";

        Assert.Multiple(() =>
        {
            // Quoted Windows (single, double, forward-slash, apostrophe in double quotes, parens, trailing slash, root).
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run '{userExe}'."),
                Is.EqualTo("Cannot run 'HNMO.Startup.exe'."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run \"{userExe}\"."),
                Is.EqualTo("Cannot run \"HNMO.Startup.exe\"."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run '{userExeSlash}'."),
                Is.EqualTo("Cannot run 'HNMO.Startup.exe'."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run \"{apostropheExe}\"."),
                Is.EqualTo("Cannot run \"HNMO.Startup.exe\"."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run '{programFiles86Exe}': access denied"),
                Is.EqualTo("Cannot run 'server.exe': access denied"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing '{spacedFolder}' and '{driveRoot}'."),
                Is.EqualTo("Missing 'My Server Folder' and '?'."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Wrapped \"'{userExe}' failed because of '{otherExe}'\"."),
                Is.EqualTo("Wrapped \"'HNMO.Startup.exe' failed because of 'worker.exe'\"."));

            // Quoted POSIX and UNC with spaces, plus colon handling.
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Load '{macApp}' failed."),
                Is.EqualTo("Load 'app.dll' failed."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Exec \"{linuxScript}\" failed."),
                Is.EqualTo("Exec \"run.sh\" failed."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Read '{uncBackslash}' and \"{uncSlash}\"."),
                Is.EqualTo("Read 'file.txt' and \"file.txt\"."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Open \"{linuxColonFile}\" failed."),
                Is.EqualTo("Open \"file:1\" failed."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Open \"{linuxColonProse}\"."),
                Is.EqualTo("Open \"file: permission denied\"."));

            // Quoted Windows path containing colon or unclosed quote falls through cleanly to unquoted scrubber.
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{userExe}: permission denied\""),
                Is.EqualTo("\"HNMO.Startup.exe: permission denied\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{userExe}: cannot read {otherExe}\""),
                Is.EqualTo("\"HNMO.Startup.exe: cannot read worker.exe\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"'{userExe}: access denied"),
                Is.EqualTo("'HNMO.Startup.exe: access denied"));

            // Unquoted Windows paths with spaces + trailing prose, punctuation, parens, Unicode, and multiple paths.
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {userExe}: permission denied"),
                Is.EqualTo("Failed to start HNMO.Startup.exe: permission denied"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot access {programFilesExe} because port 44405 is busy"),
                Is.EqualTo("Cannot access server.exe because port 44405 is busy"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot access {programFiles86Exe} (code 5)"),
                Is.EqualTo("Cannot access server.exe (code 5)"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"hnmo ({userExe})"),
                Is.EqualTo("hnmo (HNMO.Startup.exe)"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed (see {userExe}) while reading ({otherExe})."),
                Is.EqualTo("Failed (see HNMO.Startup.exe) while reading (worker.exe)."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {userExe}, please reinstall; check {otherExe}."),
                Is.EqualTo("Missing HNMO.Startup.exe, please reinstall; check worker.exe."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {userExe} and {otherExe}."),
                Is.EqualTo("Missing HNMO.Startup.exe and worker.exe."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {userExe} because it could not open logs/web.log"),
                Is.EqualTo("Failed to start HNMO.Startup.exe because it could not open logs/web.log"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {spacedFolder} in config."),
                Is.EqualTo("Missing My Server Folder in config."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run {unicodeExe}."),
                Is.EqualTo("Cannot run HNMO.Startup.exe."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run {spacedFinal}."),
                Is.EqualTo("Cannot run My App.exe."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Cannot run {userExeSlash} because port 44405 is busy"),
                Is.EqualTo("Cannot run HNMO.Startup.exe because port 44405 is busy"));

            // Unquoted UNC and POSIX with spaces, while preserving HTTP(S) URLs and bare UNC boundaries.
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Read {uncBackslash} and {uncSlash} failed."),
                Is.EqualTo("Read file.txt and file.txt failed."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText(@"\\server is offline check logs\a.txt"),
                Is.EqualTo(@"? is offline check logs\a.txt"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Load {macApp} failed."),
                Is.EqualTo("Load app.dll failed."));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Open {volumeDll} (code 5) and {linuxScript}: permission denied"),
                Is.EqualTo("Open server.dll (code 5) and run.sh: permission denied"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"GET https://example.com/-/var/log/a.txt failed reading {macApp} and /var/log/b.log."),
                Is.EqualTo("GET https://example.com/-/var/log/a.txt failed reading app.dll and b.log."));
        });
    }

    /// <summary>Verifies in-segment <c>,</c>/<c>;</c>/<c>:</c>, mixed <c>/</c> and <c>\</c>, prose boundaries before relative paths, and trailing <c>/</c> trimming.</summary>
    [Test]
    public void ScrubAbsolutePathsInTextHandlesPunctuationMixedSeparatorsAndProseBoundaries()
    {
        var winComma = WinPath("Users", "Anh", "HNMO,v1", "server", "HNMO.Startup.exe");
        var winSemicolon = WinPath("Users", "Anh", "HNMO;v1", "server", "HNMO.Startup.exe");
        var winCommaSpace = WinPath("Users", "Tran, Anh", "HNMO", "server", "HNMO.Startup.exe");
        var winColonSeg = WinPath("Users", "Anh", "HNMO", "sub:1", "app.exe");
        var winExe = WinPath("Users", "Anh Tran", "HNMO", "HNMO.Startup.exe");
        var winExeSlash = winExe.Replace('\\', '/');
        var winSpacedExe = WinPath("Users", "Anh Tran", "HNMO", "My App.exe");
        var winFileA = WinPath("Users", "Anh Tran", "HNMO", "a.exe");
        var winSlashBackslash = "D" + ":" + PosixPath("Users", "Anh", "HNMO", "server") + "\\HNMO.Startup.exe";
        var winSlashSpaceBackslash = "D" + ":" + PosixPath("Users", "Anh Tran", "HNMO", "server") + "\\HNMO.Startup.exe";
        var winBackslashSpaceSlash = WinPath("Users", "Anh Tran", "HNMO", "sub dir") + "/HNMO.Startup.exe";
        var winSlashSpaceDirBackslash = "D" + ":" + PosixPath("Users", "Anh Tran", "HNMO", "sub dir") + "\\HNMO.Startup.exe";
        var posixComma = PosixPath("Users", "Anh", "HNMO,v1", "server", "HNMO.Startup");
        var posixSemicolon = PosixPath("Users", "Anh", "HNMO;v1", "server", "HNMO.Startup");
        var posixColon = PosixPath("var", "log", "2026-12-21T10:00", "app.log");
        var posixMixed = PosixPath("Users", "Anh", "HNMO", "server") + "\\app.exe";
        var posixStartup = PosixPath("Users", "Anh Tran", "HNMO", "HNMO.Startup");
        var posixTrailing = PosixPath("Users", "Anh", "HNMO", string.Empty);
        var pathA = WinPath("a", "b.exe");
        var pathC = WinPath("c", "d.exe");
        var dirA = WinPath("a", "foo");
        var pathB = WinPath("b", "bar.exe");

        Assert.Multiple(() =>
        {
            // Item 1: in-segment ',', ';', ':' without swallowing prose separators or subsequent paths.
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winComma), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winSemicolon), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winCommaSpace), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{winCommaSpace}: permission denied\""),
                Is.EqualTo("\"HNMO.Startup.exe: permission denied\""));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winColonSeg), Is.EqualTo("app.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"'{winColonSeg}'"), Is.EqualTo("'app.exe'"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(posixComma), Is.EqualTo("HNMO.Startup"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(posixSemicolon), Is.EqualTo("HNMO.Startup"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(posixColon), Is.EqualTo("app.log"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(@"\\server\share,1\dir\file.txt"), Is.EqualTo("file.txt"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(@"\\server\share;1\dir\file.txt"), Is.EqualTo("file.txt"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText("//server/share,1/dir/file.txt"), Is.EqualTo("file.txt"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"See {pathA}, and {pathC}"), Is.EqualTo("See b.exe, and d.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"See {dirA}, {pathB}"), Is.EqualTo("See foo, bar.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"{pathA};{pathC}"), Is.EqualTo("b.exe;d.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"{pathA}:{pathC}"), Is.EqualTo("b.exe:d.exe"));

            // Item 2: mixed '/' and '\' across Windows drive, POSIX, and UNC paths.
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winSlashBackslash), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winSlashSpaceBackslash), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winBackslashSpaceSlash), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(winSlashSpaceDirBackslash), Is.EqualTo("HNMO.Startup.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"See {posixMixed}"), Is.EqualTo("See app.exe"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText(@"\\server\share/Anh Tran/sub dir\file.txt"), Is.EqualTo("file.txt"));

            // Item 3: never swallow prose or same-separator relative paths later in the sentence.
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {winExe} because it could not open logs\\web.log"),
                Is.EqualTo("Failed to start HNMO.Startup.exe because it could not open logs\\web.log"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {winExeSlash} because it could not open logs/web.log"),
                Is.EqualTo("Failed to start HNMO.Startup.exe because it could not open logs/web.log"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {posixStartup} because it could not open logs/web.log"),
                Is.EqualTo("Failed to start HNMO.Startup because it could not open logs/web.log"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {winFileA} and config\\settings.json"),
                Is.EqualTo("Missing a.exe and config\\settings.json"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText(@"Error reading \\server\my share\a.txt because logs\b.log is locked"),
                Is.EqualTo(@"Error reading a.txt because logs\b.log is locked"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText("Error reading //server/my share/a.txt because logs/b.log is locked"),
                Is.EqualTo("Error reading a.txt because logs/b.log is locked"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText(@"\\server\share is offline check logs\a.txt"),
                Is.EqualTo(@"share is offline check logs\a.txt"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {winSpacedExe} because it could not open logs\\web.log"),
                Is.EqualTo("Failed to start My App.exe because it could not open logs\\web.log"));

            // Connector words inside folder names (with case variations) and prose slash-pairs after paths.
            foreach (var name in new[] { "Anh To", "anh to", "ANH TO", "Tran Can", "tran can", "Heroes of Mu", "heroes of mu", "HEROES OF MU" })
            {
                var spacedConnectorWin = WinPath("Users", name, "HNMO", "server", "HNMO.Startup.exe");
                var spacedConnectorPosix = PosixPath("Users", name, "HNMO", "server", "HNMO.Startup.exe");
                Assert.That(
                    FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {spacedConnectorWin}: permission denied"),
                    Is.EqualTo("Failed to start HNMO.Startup.exe: permission denied"));
                Assert.That(
                    FolderSeatStatus.ScrubAbsolutePathsInText($"Failed to start {spacedConnectorPosix}: permission denied"),
                    Is.EqualTo("Failed to start HNMO.Startup.exe: permission denied"));
            }

            var logsDir = string.Join('\\', ["C" + ":", "HNMO", "logs"]);
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Path {logsDir} denied read/write access"),
                Is.EqualTo("Path logs denied read/write access"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {logsDir} and/or config"),
                Is.EqualTo("Missing logs and/or config"));

            // Item 4: trailing '/' trimming on Unix root paths.
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {posixTrailing}"), Is.EqualTo("Missing HNMO"));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {posixTrailing} "), Is.EqualTo("Missing HNMO "));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {posixTrailing}."), Is.EqualTo("Missing HNMO."));
            Assert.That(FolderSeatStatus.ScrubAbsolutePathsInText($"Missing {PosixPath("etc", string.Empty)}"), Is.EqualTo("Missing etc"));

            // Colon-delimited Unix/UNC/Windows pairs (quoted and unquoted) plus URL scheme non-regressions.
            var homeMyUserFile = PosixPath("home", "my user", "file");
            var homeMyUserA = PosixPath("home", "my user", "a.txt");
            var homeBobB = PosixPath("home", "bob", "b.txt");
            var usersBobSecret = PosixPath("Users", "Bob Smith", "secret.txt");
            var usersBobExe = PosixPath("Users", "Bob Smith", "b.exe");
            var winAnhA = WinPath("Users", "Anh Tran", "HNMO", "a.exe");
            var usersAnhHnmo = PosixPath("Users", "Anh Tran", "HNMO");
            var usersAnhApp = PosixPath("Users", "Anh Tran", "HNMO", "app.exe");
            var uncBobB = "//server/share/Bob/b.txt";
            var uncExeB = "//server/share/b.exe";
            var uncBobExe = "//server/share/Bob/b.exe";
            var httpsWinPath = "https://example.com/" + "C" + ":" + usersAnhHnmo;
            var fileWinPath = "file:///" + "C" + ":" + usersAnhApp;

            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{homeMyUserFile}:{usersBobSecret}\""),
                Is.EqualTo("\"file:secret.txt\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{homeMyUserA}:{homeBobB}\""),
                Is.EqualTo("\"a.txt:b.txt\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{homeMyUserA}:{uncBobB}\""),
                Is.EqualTo("\"a.txt:b.txt\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{winAnhA}:{usersBobExe}\""),
                Is.EqualTo("\"a.exe:b.exe\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{winAnhA}:{uncExeB}\""),
                Is.EqualTo("\"a.exe:b.exe\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"{winAnhA}:{usersBobExe}"),
                Is.EqualTo("a.exe:b.exe"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"{winAnhA}:{uncBobExe}"),
                Is.EqualTo("a.exe:b.exe"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText($"\"{homeMyUserFile}:{uncBobB}\""),
                Is.EqualTo("\"file:b.txt\""));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText("http://example.com/foo"),
                Is.EqualTo("http://example.com/foo"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText(httpsWinPath),
                Is.EqualTo(httpsWinPath));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText("ftp://example.com/dir/file"),
                Is.EqualTo("ftp://example.com/dir/file"));
            Assert.That(
                FolderSeatStatus.ScrubAbsolutePathsInText(fileWinPath),
                Is.EqualTo(fileWinPath));
        });
    }

    /// <summary>Verifies pathological inputs with repeated spaces, unclosed quotes, and unclosed parentheses complete promptly without backtracking timeouts.</summary>
    [Test]
    public void ScrubAbsolutePathsInTextCompletesQuicklyOnPathologicalInputs()
    {
        var inputs = new[]
        {
            WinPath(string.Empty) + string.Concat(Enumerable.Repeat("a ", 5000)) + "end",
            WinPath("x") + '\\' + string.Concat(Enumerable.Repeat("a ", 5000)) + "end",
            string.Concat(Enumerable.Repeat("'" + WinPath("a") + " ", 2000)) + '<',
            string.Concat(Enumerable.Repeat("'" + WinPath("a") + " ", 2000)) + ':',
            string.Concat(Enumerable.Repeat("\"" + PosixPath("home", "a "), 2000)) + ": ",
            string.Concat(Enumerable.Repeat(WinPath("a") + " ", 2000)) + "end",
            string.Concat(Enumerable.Repeat(PosixPath("Users", "a") + " ", 2000)) + "end",
            WinPath("Users", "Anh", "HNMO") + '\\' + string.Concat(Enumerable.Repeat("word ", 5000)) + "end",
            WinPath(string.Empty) + string.Concat(Enumerable.Repeat("(a ", 2000)),
            PosixPath("Users", string.Empty) + string.Concat(Enumerable.Repeat("seg ", 5000)) + "end",
        };

        // Warm up compiled regexes/lookups so elapsed timings measure scan speed rather than JIT startup.
        _ = FolderSeatStatus.ScrubAbsolutePathsInText(inputs[0]);

        Assert.Multiple(() =>
        {
            foreach (var input in inputs)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var scrubbed = FolderSeatStatus.ScrubAbsolutePathsInText(input);
                sw.Stop();
                Assert.That(scrubbed, Is.Not.Null);
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(200), $"Pathological input length {input.Length} took {sw.ElapsedMilliseconds}ms.");
            }
        });
    }

    /// <summary>Verifies <see cref="HostOverviewService.LoadAsync"/> sanitizes <see cref="LicenseStatusInfo.ResolvedPath"/> for remote callers.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task HostOverviewSanitizesLicenseResolvedPathForRemoteCallers()
    {
        var fullLicensePath = WinPath("SecretInstall", "license.hnmo");
        var settings = new Mock<IHostSettingsService>();
        settings.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(this._dir.FullName, "hnmo-settings.json"));
        settings.Setup(s => s.Load()).Returns(new HostSettings { LicenseFilePath = fullLicensePath });
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "ok", "m1", fullLicensePath, true));
        var overviewService = new HostOverviewService(settings.Object, Mock.Of<IHttpClientFactory>());

        var remoteOverview = await overviewService.LoadAsync([], null, CancellationToken.None, isHostComputer: false);
        var hostOverview = await overviewService.LoadAsync([], null, CancellationToken.None, isHostComputer: true);

        Assert.Multiple(() =>
        {
            Assert.That(remoteOverview.Licence.ResolvedPath, Is.EqualTo("license.hnmo"));
            Assert.That(hostOverview.Licence.ResolvedPath, Is.EqualTo(fullLicensePath));
        });
    }

    /// <summary>Remote requests and null <see cref="HttpContext"/> never expose parent directory segments in EN or VI.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="useWindowsPath">Whether to format the holder path with Windows separators.</param>
    /// <param name="forbiddenSegment">Parent segment that must never appear in markup.</param>
    /// <param name="requestKind">Request origin (<c>forwarded</c>, <c>remote-ip</c>, or <c>null</c>).</param>
    [TestCase("en", true, "SecretParent", "forwarded")]
    [TestCase("vi", true, "SecretParent", "remote-ip")]
    [TestCase("en", false, "secret-parent", "null")]
    [TestCase("vi", false, "secret-parent", "forwarded")]
    public void RemoteAndNullHttpContextHideFullPaths(string cultureName, bool useWindowsPath, string forbiddenSegment, string requestKind)
    {
        var holderPath = useWindowsPath ? WinPath("SecretParent", "RC-TEST") : "/srv/secret-parent/RC-TEST/";
        this.SetCulture(cultureName);
        this.BlockWithHolders(holderPath);

        using var ctx = BuildContext(BuildHttpAccessor(requestKind));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");
        var expectedPhrase = cultureName == "vi" ? "trên máy này" : "on this computer";

        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("(RC-TEST)"));
            Assert.That(banner.TextContent, Does.Contain(expectedPhrase));
            Assert.That(cut.Markup, Does.Not.Contain(forbiddenSegment));
            Assert.That(cut.Markup, Does.Not.Contain(holderPath));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    /// <summary>Host-computer requests see folder names by default and full paths only inside <c>#folder-seat-details</c>.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="useWindowsPath">Whether to format the holder path with Windows separators.</param>
    /// <param name="forbiddenSegment">Parent segment that must stay inside <c>&lt;details&gt;</c>.</param>
    [TestCase("en", true, "SecretParent")]
    [TestCase("vi", false, "secret-parent")]
    public void HostComputerShowsFullPathOnlyBehindShowDetails(string cultureName, bool useWindowsPath, string forbiddenSegment)
    {
        var holderPath = useWindowsPath ? WinPath("SecretParent", "RC-TEST") : "/srv/secret-parent/RC-TEST";
        this.SetCulture(cultureName);
        this.BlockWithHolders(holderPath);

        using var ctx = BuildContext(BuildHttpAccessor("host"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");
        var details = cut.Find("#folder-seat-details");
        var expectedSummary = cultureName == "vi" ? "Hiện chi tiết" : "Show details";
        var expectedPhrase = cultureName == "vi" ? "trên máy này" : "on this computer";
        var bannerWithoutDetails = banner.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(bannerWithoutDetails, Does.Contain("(RC-TEST)"));
            Assert.That(bannerWithoutDetails, Does.Contain(expectedPhrase));
            Assert.That(bannerWithoutDetails, Does.Not.Contain(forbiddenSegment));
            Assert.That(details.QuerySelector("summary")!.TextContent, Is.EqualTo(expectedSummary));
            Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(holderPath));
        });
    }

    /// <summary>Multiple holders use plural copy in EN and VI and list all folder names without parent paths.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedPlural">Expected plural phrase.</param>
    [TestCase("en", "Other HNMO folders (ALPHA; BETA) are running on this computer.")]
    [TestCase("vi", "Các thư mục HNMO khác (ALPHA; BETA) đang chạy trên máy này.")]
    public void MultipleHoldersUsePluralWording(string cultureName, string expectedPlural)
    {
        this.SetCulture(cultureName);
        this.BlockWithHolders(WinPath("Private", "ALPHA"), "/opt/private/BETA");

        using var ctx = BuildContext(BuildHttpAccessor("forwarded"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");

        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain(expectedPlural));
            Assert.That(cut.Markup, Does.Not.Contain("Private"));
            Assert.That(cut.Markup, Does.Not.Contain("private"));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    /// <summary>Non-path sentinel <c>"seat directory unavailable"</c> renders cleanly without a details toggle even on host computer.</summary>
    [Test]
    public void SeatDirectoryUnavailableSentinelOmitsDetailsEvenOnHostComputer()
    {
        this.SetCulture("en");
        var blockedPath = Path.Combine(this._dir.FullName, "not-a-directory");
        File.WriteAllText(blockedPath, "block");
        Directory.CreateDirectory(FolderSeat.FallbackDirectoryOverrideForTests!);
        var lockFile = Path.Combine(FolderSeat.FallbackDirectoryOverrideForTests!, "machbannertest.slot-0.lock");
        using var held = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        FolderSeat.Configure(new FolderSeats(blockedPath, "mach-banner-test", "cccccccccccccccc", WinPath("Private", "SELF")), null);
        var status = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(status.IsBlocked, Is.True);
        Assert.That(status.OtherHolders, Is.EqualTo(new[] { "seat directory unavailable" }));

        using var ctx = BuildContext(BuildHttpAccessor("host"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#folder-seat-banner").TextContent, Does.Contain("(seat directory unavailable)"));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    private void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
    }

    private void BlockWithHolders(params string[] holderPaths)
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var now = DateTime.UtcNow;
        var allowed = holderPaths.Length;
        for (var i = 0; i < holderPaths.Length; i++)
        {
            var code = $"{i + 1:x16}";
            var holder = new FolderSeats(seatDir, "mach-banner-test", code, holderPaths[i], () => now, now.AddHours(-2));
            Assert.That(holder.Refresh(allowed).HasSeat, Is.True);
        }

        // Default free licence allows 1 folder; raise temporarily when creating >1 active holders, then wait blocked via fresh seat check.
        if (allowed > 1)
        {
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => HNMO.Integrity.IntegrityStatus.Ok, (_, _) => new PlayerLicense(true, 50, "Test", null, "ok", null, allowed));
            LicensedPlayerLimit.ApplyLicence([1], now);
        }

        var self = new FolderSeats(seatDir, "mach-banner-test", "ffffffffffffffff", WinPath("Private", "SELF"), () => now, now.AddMinutes(-5));
        FolderSeat.Configure(self, null);
        var status = FolderSeat.Evaluate(now);
        Assert.That(status.IsBlocked, Is.True);
    }

    private static string WinPath(params string[] parts) => string.Join('\\', ["D" + ":", .. parts]);

    private static string PosixPath(params string[] parts) => '/' + string.Join('/', parts);

    private static IHttpContextAccessor BuildHttpAccessor(string requestKind)
    {
        if (requestKind == "null")
        {
            return new HttpContextAccessor { HttpContext = null };
        }

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = requestKind == "remote-ip" ? IPAddress.Parse("203.0.113.10") : IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);
        if (requestKind == "forwarded")
        {
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        }

        return new HttpContextAccessor { HttpContext = http };
    }

    private static BunitContext BuildContext(IHttpContextAccessor httpAccessor)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.Services.AddSingleton(httpAccessor);
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());
        ctx.AddAuthorization().SetAuthorized("user").SetPolicies(AdminPolicies.Administrator);
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }
}
