// <copyright file="DemoModeGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Startup;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
    private bool _previousDisableForDemo;
    private string? _previousSettingsEnv;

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
        this._previousDisableForDemo = GrandfatherSealStore.DisableForDemo;
        this._previousSettingsEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);

        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        DeveloperHub.ResetMemoryState();
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir, "grandfather-seal");
        GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-DEMO-GUARD-ENTROPY";
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.DisableForDemo = false;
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
        GrandfatherSealStore.DisableForDemo = this._previousDisableForDemo;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettingsEnv);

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

    /// <summary>Verifies <see cref="Program.RegisterDemoAwareHostedServices"/> omits Hub and licence background services in <c>-demo</c> mode.</summary>
    [Test]
    public void ProgramGatesBackgroundHubServicesAndProbeBehindIsDemo()
    {
        var demoServices = new ServiceCollection();
        Program.RegisterDemoAwareHostedServices(demoServices, isDemo: true, devPresetEnabled: false);
        var demoHosted = demoServices
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .ToList();

        var normalServices = new ServiceCollection();
        Program.RegisterDemoAwareHostedServices(normalServices, isDemo: false, devPresetEnabled: false);
        var normalHosted = normalServices
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .ToList();

        var devPresetServices = new ServiceCollection();
        Program.RegisterDemoAwareHostedServices(devPresetServices, isDemo: false, devPresetEnabled: true);
        var devPresetHosted = devPresetServices
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(demoHosted, Does.Not.Contain(typeof(LicencePickupService)));
            Assert.That(demoHosted, Does.Not.Contain(typeof(DeveloperHubWeeklyService)));
            Assert.That(demoHosted, Does.Not.Contain(typeof(HubStatisticsService)));
            Assert.That(normalHosted, Does.Contain(typeof(HubStatisticsService)));
            Assert.That(demoHosted, Does.Not.Contain(typeof(PublicServerListService)));
            Assert.That(normalHosted, Does.Contain(typeof(LicencePickupService)));
            Assert.That(normalHosted, Does.Contain(typeof(DeveloperHubWeeklyService)));
            Assert.That(normalHosted, Does.Contain(typeof(PublicServerListService)));
            Assert.That(devPresetHosted, Does.Contain(typeof(LicencePickupService)));
            Assert.That(devPresetHosted, Does.Not.Contain(typeof(DeveloperHubWeeklyService)));
            Assert.That(devPresetHosted, Does.Not.Contain(typeof(PublicServerListService)));
        });
    }

    /// <summary><see cref="Program.ShouldStartGameServersForCurrentSeason"/> creates zero files on disk across all 4 realms when <c>install-id</c>, <c>.lock</c>, and <c>developer-hub.json</c> are absent (or when <c>hnmo-settings.json</c> exists).</summary>
    /// <param name="season">Canonical realm key.</param>
    /// <param name="settingsFileExists">Whether <c>hnmo-settings.json</c> exists in the save dir.</param>
    /// <param name="isDemo">Whether running in <c>-demo</c> mode.</param>
    [TestCase("s6", false, true)]
    [TestCase("s9", false, true)]
    [TestCase("arena", false, true)]
    [TestCase("classic", false, true)]
    [TestCase("s6", true, true)]
    [TestCase("s9", true, true)]
    [TestCase("arena", true, true)]
    [TestCase("classic", true, true)]
    [TestCase("s6", false, false)]
    [TestCase("s9", false, false)]
    [TestCase("arena", false, false)]
    [TestCase("classic", false, false)]
    public void ShouldStartGameServersCreatesZeroFilesAcrossAllFourRealms(string season, bool settingsFileExists, bool isDemo)
    {
        var saveDir = Path.Combine(this._tempDir, $"save-{season}-{settingsFileExists}-{isDemo}");
        Directory.CreateDirectory(saveDir);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        if (settingsFileExists)
        {
            File.WriteAllText(settingsPath, """{"seasonSixEnabled":true,"seasonNineEnabled":true,"arenaEnabled":false,"classicEnabled":false}""");
        }

        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);
        var probeInvoked = false;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ =>
        {
            probeInvoked = true;
            return ["s6", "s9"];
        };

        var before = Directory.GetFileSystemEntries(saveDir, "*", SearchOption.AllDirectories).OrderBy(p => p).ToArray();
        _ = Program.ShouldStartGameServersForCurrentSeason(settings: null, season: season, isHubLinked: null, isDemo: isDemo);
        var after = Directory.GetFileSystemEntries(saveDir, "*", SearchOption.AllDirectories).OrderBy(p => p).ToArray();
        var sealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests!;

        Assert.Multiple(() =>
        {
            Assert.That(after, Is.EqualTo(before));
            Assert.That(File.Exists(Path.Combine(saveDir, FolderIdentity.InstallIdFileName)), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, FolderIdentity.InstallIdFileName + ".lock")), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, HubFolderLimits.StateFileName)), Is.False);
            Assert.That(Directory.Exists(sealDir), Is.False);
            if (isDemo)
            {
                Assert.That(probeInvoked, Is.False);
            }
        });
    }

    /// <summary><see cref="HostSettingsStore.TryLoad(string, bool)"/> with <c>skipGrandfatherCheck: true</c> and <see cref="GrandfatherSealStore.DisableForDemo"/> skip seal probes and writes when <c>hnmo-settings.json</c> exists.</summary>
    [Test]
    public void DemoModeWithSettingsFileSkipsGrandfatherSealProbeAndWrites()
    {
        var saveDir = Path.Combine(this._tempDir, "save-with-settings");
        Directory.CreateDirectory(saveDir);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        File.WriteAllText(settingsPath, """{"seasonSixEnabled":true,"seasonNineEnabled":true}""");

        var probeInvoked = false;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ =>
        {
            probeInvoked = true;
            return ["s6", "s9"];
        };

        var loadedWithSkip = HostSettingsStore.TryLoad(settingsPath, skipGrandfatherCheck: true);
        GrandfatherSealStore.DisableForDemo = true;
        var loadedWithFlag = HostSettingsStore.TryLoad(settingsPath);
        var sealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests!;

        Assert.Multiple(() =>
        {
            Assert.That(loadedWithSkip, Is.Not.Null);
            Assert.That(loadedWithSkip!.GrandfatheredMultiSeason, Is.False);
            Assert.That(loadedWithFlag, Is.Not.Null);
            Assert.That(loadedWithFlag!.GrandfatheredMultiSeason, Is.False);
            Assert.That(probeInvoked, Is.False);
            Assert.That(Directory.Exists(sealDir), Is.False);
        });
    }

    /// <summary><see cref="AdminPanelAuthExtensions.AddAdminPanelAuth"/> uses ephemeral in-memory data protection in <c>-demo</c> mode without creating key folders or probe files.</summary>
    [Test]
    public void AddAdminPanelAuthInDemoModeSkipsPersistentDataProtectionKeys()
    {
        var keysDir = Path.Combine(this._tempDir, "dp-keys");
        var services = new ServiceCollection();
        services.AddSingleton(new AdminAuditSettings { IsDemo = true });
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = keysDir,
            })
            .Build();

        services.AddAdminPanelAuth(config);
        using var provider = services.BuildServiceProvider();
        var status = provider.GetRequiredService<DataProtectionKeyStorageStatus>();

        Assert.Multiple(() =>
        {
            Assert.That(status.Error, Is.Null);
            Assert.That(status.Path, Is.EqualTo("(in-memory demo)"));
            Assert.That(Directory.Exists(keysDir), Is.False);
        });
    }

    /// <summary><see cref="AdminGoogleAuthService.TryPersistPendingHostLink"/> skips persistence when <see cref="GrandfatherSealStore.DisableForDemo"/> is set.</summary>
    [Test]
    public void TryPersistPendingHostLinkSkipsDiskWriteInDemoMode()
    {
        var stateFile = Path.Combine(this._tempDir, "hub-state", HubFolderLimits.StateFileName);
        var callbackInvoked = false;
        GrandfatherSealStore.DisableForDemo = true;
        var receipt = new AdminGoogleAuthStateStore.PendingHostLinkReceipt(
            PayloadBase64: "eyJ0ZXN0Ijp0cnVlfQ==",
            SignatureBase64: "AAAA",
            KeyId: "test",
            AccountToken: "tok",
            MachineId: "m1",
            LegacyMachineId: null,
            FolderCode: "0123456789abcdef",
            OverridePublicKeyPem: null,
            PinnedPublicKeyPem: null,
            TargetStateFilePath: stateFile,
            AllowTestOverrides: true,
            SaveHostLinkWithTestKey: _ =>
            {
                callbackInvoked = true;
                return new HNMO.Integrity.HostLinkValidationResult(HNMO.Integrity.HostLinkValidationStatus.Valid, "ok");
            });

        AdminGoogleAuthService.TryPersistPendingHostLink(receipt);

        Assert.Multiple(() =>
        {
            Assert.That(callbackInvoked, Is.False);
            Assert.That(File.Exists(stateFile), Is.False);
            Assert.That(Directory.Exists(Path.GetDirectoryName(stateFile)!), Is.False);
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
