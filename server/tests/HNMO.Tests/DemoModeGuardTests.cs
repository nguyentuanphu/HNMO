// <copyright file="DemoModeGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Verifies that launching with <c>-demo</c> does not write machine licence state, folder seats,
/// hub state files, or pre-1.0.8 grandfather seals.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DemoModeGuardTests
{
    private string _tempDir = string.Empty;
    private string _previousCwd = string.Empty;
    private string? _previousStateFile;
    private string _previousMachineId = string.Empty;
    private string _previousLegacyMachineId = string.Empty;
    private string? _previousLicenceFile;
    private string? _previousSealDir;
    private string? _previousSealEntropy;
    private Func<string, IReadOnlyList<string>>? _previousSealProbe;

    /// <summary>Isolates global static state and creates a minimal <c>appsettings.json</c> for constructing <see cref="Program"/>.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-demo-guard-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        File.WriteAllText(Path.Combine(this._tempDir, "appsettings.json"), "{}");
        this._previousCwd = Directory.GetCurrentDirectory();
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousMachineId = DeveloperHub.MachineId;
        this._previousLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._previousLicenceFile = DeveloperHub.LicenceFile;
        this._previousSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._previousSealEntropy = GrandfatherSealStore.MachineEntropyOverrideForTests;
        this._previousSealProbe = GrandfatherSealStore.Pre108RealmsProbeOverrideForTests;

        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        DeveloperHub.ResetMemoryState();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir, "grandfather-seal");
        GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-DEMO-GUARD-ENTROPY";
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
    }

    /// <summary>Restores global static state and deletes the temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        Directory.SetCurrentDirectory(this._previousCwd);
        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.MachineId = this._previousMachineId;
        DeveloperHub.LegacyMachineId = this._previousLegacyMachineId;
        DeveloperHub.LicenceFile = this._previousLicenceFile;
        DeveloperHub.ResetMemoryState();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._previousSealDir;
        GrandfatherSealStore.MachineEntropyOverrideForTests = this._previousSealEntropy;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = this._previousSealProbe;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);

        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary><see cref="Program.IsDemoMode"/> matches exact ordinal <c>-demo</c>.</summary>
    [Test]
    public void IsDemoModeMatchesExactDemoFlag()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Program.IsDemoMode(["-demo"]), Is.True);
            Assert.That(Program.IsDemoMode(["-autostart", "-demo"]), Is.True);
            Assert.That(Program.IsDemoMode([]), Is.False);
            Assert.That(Program.IsDemoMode(["-DEMO"]), Is.False);
            Assert.That(Program.IsDemoMode(["-autostart"]), Is.False);
        });
    }

    /// <summary><see cref="Program.ApplyPlayerLicense"/> with <c>isDemo: true</c> leaves folder seat off and hub state in memory.</summary>
    [Test]
    public void ApplyPlayerLicenseInDemoModeLeavesFolderSeatOffAndStateFileNull()
    {
        var hubStatePath = Path.Combine(this._tempDir, "developer-hub.json");
        var installIdPath = Path.Combine(Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? AppContext.BaseDirectory, FolderIdentity.InstallIdFileName);
        var installIdExistedBefore = File.Exists(installIdPath);
        DeveloperHub.StateFile = hubStatePath;

        Directory.SetCurrentDirectory(this._tempDir);
        var program = new Program();
        program.ApplyPlayerLicense(isDemo: true);

        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.StateFile, Is.Null);
            Assert.That(File.Exists(hubStatePath), Is.False);
            Assert.That(FolderSeat.Status, Is.EqualTo(FolderSeatStatus.Off));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
            Assert.That(File.Exists(installIdPath), Is.EqualTo(installIdExistedBefore));
        });
    }

    /// <summary><see cref="Program.TryRegisterPre108GrandfatherProbe"/> does nothing in <c>-demo</c> mode.</summary>
    [Test]
    public void DemoModeDoesNotRegisterPre108ProbeOrWriteGrandfatherSeal()
    {
        var baseDir = Path.Combine(this._tempDir, "server");
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(saveDir);

        var registered = Program.TryRegisterPre108GrandfatherProbe(
            isDemo: true,
            "Host=127.0.0.1;Port=1;Database=hnmo;Username=test;Password=test",
            baseDir);

        var sealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests!;
        var evaluated = GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir);

        Assert.Multiple(() =>
        {
            Assert.That(registered, Is.False);
            Assert.That(evaluated, Is.Empty);
            Assert.That(Directory.Exists(sealDir), Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.False);
        });
    }

    /// <summary><c>Program.cs</c> gates <c>DeveloperHubWeeklyService</c> and <c>LicencePickupService</c> behind <c>!isDemo</c>.</summary>
    [Test]
    public void ProgramGatesBackgroundHubServicesAndProbeBehindIsDemo()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var source = File.ReadAllText(Path.Combine(root, "server", "src", "Startup", "Program.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(source, Does.Contain("if (!StartupDevPreset.IsEnabled(args) && !isDemo)"));
            Assert.That(source, Does.Contain("builder.Services.AddHostedService<DeveloperHubWeeklyService>();"));
            Assert.That(source, Does.Contain("if (!isDemo)\r\n        {\r\n            builder.Services.AddHostedService<LicencePickupService>();")
                .Or.Contain("if (!isDemo)\n        {\n            builder.Services.AddHostedService<LicencePickupService>();"));
            Assert.That(source, Does.Contain("TryRegisterPre108GrandfatherProbe(isDemo,"));
        });
    }

    /// <summary><see cref="Program.ShouldSkipFolderSeatForDebugDev"/> honors <c>HNMO_DEV_SKIP_FOLDER_SEAT</c> only in <c>DEBUG</c> builds.</summary>
    [Test]
    public void DebugSkipFolderSeatSwitchIsCompiledOutOfReleaseBuilds()
    {
        Assert.Multiple(() =>
        {
#if DEBUG
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("1"), Is.True);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("true"), Is.True);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("YES"), Is.True);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("0"), Is.False);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("false"), Is.False);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev(null), Is.False);
#else
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("1"), Is.False);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("true"), Is.False);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev("yes"), Is.False);
            Assert.That(Program.ShouldSkipFolderSeatForDebugDev(null), Is.False);
#endif
        });
    }
}
