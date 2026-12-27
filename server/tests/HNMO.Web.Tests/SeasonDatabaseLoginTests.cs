// <copyright file="SeasonDatabaseLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Npgsql;

/// <summary>
/// Unit and UI tests for per-season PostgreSQL login roles, encrypted machine- and folder-bound secret storage,
/// backup exclusion, connection string environment overrides, and AdminPanel fallback reporting.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonDatabaseLoginTests
{
    private string _root = string.Empty;
    private string? _oldKeyDir;
    private string? _oldMachine;
    private bool _oldForceUnix;
    private string? _oldBackupKeyFile;
    private bool _oldBackupIgnoreEnv;
    private string? _oldDbHost;
    private string? _oldDbAdminUser;
    private string? _oldDbAdminPw;
    private string? _oldDbSeasonUser;
    private string? _oldDbSeasonPw;
    private string? _oldFallbackEnv;
    private string? _oldHub;
    private CultureInfo _oldUiCulture = null!;

    /// <summary>Creates an isolated temp workspace and captures static/environment overrides.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-dblogins-unit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);

        this._oldKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        this._oldMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
        this._oldForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(this._root, "unix-keys");
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "machine-unit-a";
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;

        this._oldBackupKeyFile = BackupCrypto.KeyFilePathOverrideForTests;
        this._oldBackupIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._root, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;

        this._oldDbHost = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName);
        this._oldDbAdminUser = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName);
        this._oldDbAdminPw = Environment.GetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName);
        this._oldDbSeasonUser = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName);
        this._oldDbSeasonPw = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName);
        this._oldFallbackEnv = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.FallbackNoticeVariableName);
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._oldUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores static/environment overrides and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = this._oldKeyDir;
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = this._oldMachine;
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = this._oldForceUnix;

        BackupCrypto.KeyFilePathOverrideForTests = this._oldBackupKeyFile;
        BackupCrypto.IgnoreEnvForTests = this._oldBackupIgnoreEnv;

        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbHostVariableName, this._oldDbHost);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, this._oldDbAdminUser);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, this._oldDbAdminPw);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, this._oldDbSeasonUser);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, this._oldDbSeasonPw);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.FallbackNoticeVariableName, this._oldFallbackEnv);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        CultureInfo.CurrentUICulture = this._oldUiCulture;

        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    /// <summary>Maps all four seasons and shared host mode to their canonical PostgreSQL role names.</summary>
    [Test]
    public void RoleFor_MapsAllSeasonsAndSharedHost()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SeasonDatabaseLogins.RoleFor("s6", isSharedHost: false), Is.EqualTo(SeasonDatabaseLogins.SeasonSixRole));
            Assert.That(SeasonDatabaseLogins.RoleFor("s9", isSharedHost: false), Is.EqualTo(SeasonDatabaseLogins.SeasonNineRole));
            Assert.That(SeasonDatabaseLogins.RoleFor("arena", isSharedHost: false), Is.EqualTo(SeasonDatabaseLogins.ArenaRole));
            Assert.That(SeasonDatabaseLogins.RoleFor("classic", isSharedHost: false), Is.EqualTo(SeasonDatabaseLogins.ClassicRole));
            Assert.That(SeasonDatabaseLogins.RoleFor(null, isSharedHost: false), Is.EqualTo(SeasonDatabaseLogins.SeasonSixRole));
            Assert.That(SeasonDatabaseLogins.RoleFor("s6", isSharedHost: true), Is.EqualTo(SeasonDatabaseLogins.SharedHostRole));
            Assert.That(SeasonDatabaseLogins.RoleFor("arena", isSharedHost: true), Is.EqualTo(SeasonDatabaseLogins.SharedHostRole));
        });
    }

    /// <summary>Generates high-entropy URL-safe passwords and RFC 5802 SCRAM-SHA-256 verifiers without plaintext.</summary>
    [Test]
    public void PasswordGenerationAndScramVerifierFormatAreValid()
    {
        var pw1 = SeasonDatabaseLogins.GenerateRandomPassword();
        var pw2 = SeasonDatabaseLogins.GenerateRandomPassword();
        Assert.That(pw1, Is.Not.EqualTo(pw2));
        Assert.That(pw1.Length, Is.GreaterThanOrEqualTo(43));
        Assert.That(pw1, Does.Match("^[A-Za-z0-9_-]+$"));

        var salt = Convert.FromBase64String("W22ZaJ0SNY7soEsUEjb6gQ==");
        var v1 = SeasonDatabaseLogins.BuildScramSha256VerifierWithSalt("pencil", salt, iterations: 4096);
        var v2 = SeasonDatabaseLogins.BuildScramSha256VerifierWithSalt("pencil", salt, iterations: 4096);
        Assert.That(v1, Is.EqualTo(v2));
        Assert.That(v1, Does.StartWith("SCRAM-SHA-256$4096:W22ZaJ0SNY7soEsUEjb6gQ==$"));
        Assert.That(v1, Does.Not.Contain("pencil"));

        Assert.That(
            v1,
            Does.Match(@"^SCRAM-SHA-256\$4096:[A-Za-z0-9+/]+=*\$[A-Za-z0-9+/]{43}=:[A-Za-z0-9+/]{43}=$"));
    }

    /// <summary>
    /// Encrypted secrets open only on the same computer and save folder; copying to another folder or another computer,
    /// corrupting bytes, or placing a symlink fails cleanly without leaking plaintext.
    /// </summary>
    [Test]
    public void LoginStore_RoundTripsLocally_AndRefusesCopyToAnotherComputerOrFolder()
    {
        var saveA = Path.Combine(this._root, "node-a", "save");
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SeasonDatabaseLogins.SeasonSixRole] = "pw-s6-alpha",
            [SeasonDatabaseLogins.SeasonNineRole] = "pw-s9-beta",
            [SeasonDatabaseLogins.ArenaRole] = "pw-arena-gamma",
            [SeasonDatabaseLogins.ClassicRole] = "pw-classic-delta",
            [SeasonDatabaseLogins.SharedHostRole] = "pw-shared-epsilon",
        };

        Assert.That(SeasonDatabaseLoginStore.TrySave(saveA, expected), Is.True);
        var datPathA = SeasonDatabaseLoginStore.StorePathIn(saveA);
        Assert.That(File.Exists(datPathA), Is.True);
        Assert.That(File.ReadAllText(datPathA), Does.Not.Contain("pw-s6-alpha").And.Not.Contain("pw-shared-epsilon"));

        if (OperatingSystem.IsLinux())
        {
            var mode = File.GetUnixFileMode(datPathA);
            Assert.That(mode, Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }

        Assert.That(SeasonDatabaseLoginStore.TryLoad(saveA, out var loaded), Is.True);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded![SeasonDatabaseLogins.SeasonSixRole], Is.EqualTo("pw-s6-alpha"));
        Assert.That(loaded[SeasonDatabaseLogins.SharedHostRole], Is.EqualTo("pw-shared-epsilon"));

        // 1. Copy db-logins.dat to another save folder -> AAD save-path check rejects it.
        var saveB = Path.Combine(this._root, "node-b", "save");
        var datPathB = SeasonDatabaseLoginStore.StorePathIn(saveB);
        Directory.CreateDirectory(Path.GetDirectoryName(datPathB)!);
        File.Copy(datPathA, datPathB);
        Assert.That(SeasonDatabaseLoginStore.TryLoad(saveB, out var copiedFolderLoaded), Is.False);
        Assert.That(copiedFolderLoaded, Is.Null);

        // 2. Simulate moving to another computer (different machine identity) -> fails cleanly (same path as lost).
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "machine-unit-b";
        Assert.That(SeasonDatabaseLoginStore.TryLoad(saveA, out var otherMachineLoaded), Is.False);
        Assert.That(otherMachineLoaded, Is.Null);

        // Restore original machine identity; confirm tampering rejects too.
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "machine-unit-a";
        Assert.That(SeasonDatabaseLoginStore.TryLoad(saveA, out _), Is.True);

        var tampered = File.ReadAllBytes(datPathA);
        tampered[^1] ^= 0x5A;
        File.WriteAllBytes(datPathA, tampered);
        Assert.That(SeasonDatabaseLoginStore.TryLoad(saveA, out _), Is.False);

        // 3. Symlink guard: refused for both read and write.
        if (OperatingSystem.IsLinux())
        {
            File.Delete(datPathA);
            var targetFile = Path.Combine(this._root, "outside-target.dat");
            File.WriteAllBytes(targetFile, [1, 2, 3, 4]);
            File.CreateSymbolicLink(datPathA, targetFile);
            Assert.That(SeasonDatabaseLoginStore.TryLoad(saveA, out _), Is.False);
            Assert.That(SeasonDatabaseLoginStore.TrySave(saveA, expected), Is.False);
        }
    }

    /// <summary>
    /// <c>keys/db-logins.dat</c>, <c>keys/db-prepared.json</c>, and <c>db-login-fallback.json</c> are left out of
    /// backup archives so restoring onto another folder or machine never imports another host's encrypted store.
    /// </summary>
    [Test]
    public void BackupArchive_ExcludesSeasonDatabaseLoginFiles_WhileKeepingDataProtectionKeys()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ControlOperations.IsLeftOutOfBackup(SeasonDatabaseLoginStore.RelativePath), Is.True);
            Assert.That(ControlOperations.IsLeftOutOfBackup(SeasonDatabaseLoginStore.PreparedStampRelativePath), Is.True);
            Assert.That(ControlOperations.IsLeftOutOfBackup(SeasonDatabaseLoginStore.FallbackNoticeRelativePath), Is.True);
            Assert.That(ControlOperations.IsLeftOutOfBackup(DataProtectionKeyFolder.RelativePath + "/key-a.xml"), Is.False);
        });

        var oldSave = Path.Combine(this._root, "old-save");
        var dpDir = DataProtectionKeyFolder.PathIn(oldSave);
        Directory.CreateDirectory(dpDir);
        File.WriteAllText(Path.Combine(dpDir, "key-test.xml"), "<key id='test' />");

        Assert.That(SeasonDatabaseLoginStore.TrySave(oldSave, new Dictionary<string, string> { ["hnmo_s6"] = "secret-s6" }), Is.True);
        SeasonDatabaseLoginStore.MarkDatabasePrepared(oldSave, "hnmo_s6", "v1.0.9-stamp");
        SeasonDatabaseLoginStore.RecordFallbackNotice(oldSave, "Fallback active.", "Đang dùng dự phòng.");

        var backup = ControlOperations.CreateBackupZip(oldSave);
        var backupZipPath = Path.Combine(oldSave, "backups", backup.FileName);

        var newSave = Path.Combine(this._root, "restored-save");
        Directory.CreateDirectory(Path.Combine(newSave, "backups"));
        File.Copy(backupZipPath, Path.Combine(newSave, "backups", backup.FileName));
        ControlOperations.RestoreBackupZip(newSave, backup.FileName, InstallIdChoice.KeepThisFolder);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(DataProtectionKeyFolder.PathIn(newSave), "key-test.xml")), Is.True);
            Assert.That(File.Exists(SeasonDatabaseLoginStore.StorePathIn(newSave)), Is.False);
            Assert.That(File.Exists(Path.Combine(newSave, "keys", "db-prepared.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(newSave, "db-login-fallback.json")), Is.False);
        });
    }

    /// <summary><c>DB_SEASON_USER</c> and <c>DB_SEASON_PW</c> override role/password on runtime connection strings without admin vars.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void DatabaseConnectionStringHelper_AppliesSeasonLoginOverrideEvenOverCustomPassword(bool normalized)
    {
        const string raw = "Server=127.0.0.1;Port=5432;User Id=postgres;Password=custom_host_pw;Database=hnmo_s9;Command Timeout=60;";
        var input = normalized ? new NpgsqlConnectionStringBuilder(raw).ToString() : raw;

        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, null);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, null);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, SeasonDatabaseLogins.SeasonNineRole);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, "season-nine-runtime-secret");

        Assert.That(SeasonDatabaseLogins.HasActiveProcessLoginOverride(), Is.True);

        var applied = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyEnvironmentVariables(input));
        Assert.Multiple(() =>
        {
            Assert.That(applied.Username, Is.EqualTo(SeasonDatabaseLogins.SeasonNineRole));
            Assert.That(applied.Password, Is.EqualTo("season-nine-runtime-secret"));
            Assert.That(applied.Database, Is.EqualTo("hnmo_s9"));
        });
    }

    /// <summary><c>DB_SEASON_USER</c> and <c>DB_SEASON_PW</c> also override non-postgres ConnectionSettings roles (<c>config</c>, <c>account</c>, <c>friend</c>, <c>guild</c>).</summary>
    /// <param name="legacyUser">The legacy connection string user from ConnectionSettings.xml.</param>
    [TestCase("config")]
    [TestCase("account")]
    [TestCase("friend")]
    [TestCase("guild")]
    public void DatabaseConnectionStringHelper_AppliesSeasonLoginOverrideToAllNonAdminRoles(string legacyUser)
    {
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminUserVariableName, null);
        Environment.SetEnvironmentVariable(DatabaseConnectionStringHelper.DbAdminPasswordVariableName, null);
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, "hnmo_s9_1234abcd");
        Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, "season-runtime-secret");

        var raw = $"Server=127.0.0.1;Port=5432;User Id={legacyUser};Password={legacyUser};Database=hnmo_s9;Command Timeout=60;";
        var applied = new NpgsqlConnectionStringBuilder(DatabaseConnectionStringHelper.ApplyEnvironmentVariables(raw));
        Assert.Multiple(() =>
        {
            Assert.That(applied.Username, Is.EqualTo("hnmo_s9_1234abcd"));
            Assert.That(applied.Password, Is.EqualTo("season-runtime-secret"));
            Assert.That(applied.Database, Is.EqualTo("hnmo_s9"));
        });
    }

    /// <summary>Prepared stamps track per-database readiness and clear cleanly.</summary>
    [Test]
    public void PreparedDatabaseStamp_TracksAndClearsPerDatabase()
    {
        var saveDir = Path.Combine(this._root, "stamp-save");
        Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s6", "build-1"), Is.False);

        SeasonDatabaseLoginStore.MarkDatabasePrepared(saveDir, "hnmo_s6", "build-1");
        SeasonDatabaseLoginStore.MarkDatabasePrepared(saveDir, "hnmo_s9", "build-1");

        Assert.Multiple(() =>
        {
            Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s6", "build-1"), Is.True);
            Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s6", "build-2"), Is.False);
            Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s9", "build-1"), Is.True);
        });

        SeasonDatabaseLoginStore.ClearPreparedStamps(saveDir);
        Assert.Multiple(() =>
        {
            Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s6", "build-1"), Is.False);
            Assert.That(SeasonDatabaseLoginStore.IsDatabasePrepared(saveDir, "hnmo_s9", "build-1"), Is.False);
        });
    }

    /// <summary>
    /// Fallback notice in <c>save/db-login-fallback.json</c> (and <see cref="HostOverview.DatabaseLoginFallback"/>)
    /// surfaces as a problem item and a plain banner on <see cref="HostOverviewPanel"/>, and disappears when cleared.
    /// </summary>
    [Test]
    public void HostOverviewAndPanel_SurfaceFallbackNoticeWhenActive_AndHideWhenCleared()
    {
        var saveDir = Path.Combine(this._root, "host-save");
        Directory.CreateDirectory(saveDir);
        SeasonDatabaseLoginStore.RecordFallbackNotice(
            saveDir,
            "Season database login fell back to the host login; verify database role permissions.",
            "Đăng nhập cơ sở dữ liệu theo season đang quay về dùng tài khoản server; hãy kiểm tra quyền vai trò.");

        var readNotice = SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir);
        Assert.That(readNotice, Is.Not.Null);

        var cleanOverview = new HostOverview(
            true,
            true,
            [new HostSeasonState("s6", true, true)],
            0,
            TimeSpan.Zero,
            HostAddresses.From(new HostSettings(), null),
            new LicenseStatusInfo(10, "Free", "m", "license.hnmo", false),
            FolderSeatStatus.Off,
            "1.0.9",
            null,
            []);

        Assert.That(HostOverviewService.Problems(cleanOverview, []), Is.Empty);

        var fallbackOverview = cleanOverview with { DatabaseLoginFallback = readNotice };
        var problems = HostOverviewService.Problems(fallbackOverview, []);
        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].TextEn, Does.Contain("host login"));
        Assert.That(problems[0].TextVi, Does.Contain("tài khoản server"));

        // Verify HostOverviewPanel renders the fallback banner cleanly in English and Vietnamese.
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { DatabasePort = 1, ConnectServerPort = 1 });
        settings.Setup(s => s.SettingsFilePath).Returns(Path.Combine(saveDir, "hnmo-settings.json"));
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "Free", "m", "license.hnmo", false));
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([]);
        var http = new Mock<IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new NotFoundHttpHandler()));

        using (var bunit = new BunitContext())
        {
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.Services.AddLogging();
            bunit.Services.AddSingleton(settings.Object);
            bunit.Services.AddSingleton(servers.Object);
            bunit.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            bunit.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object));
            bunit.AddAdministratorAuthorization();

            var panel = bunit.Render<HostOverviewPanel>();
            panel.WaitForState(() => panel.FindAll("#host-db-login-fallback").Count == 1, TimeSpan.FromSeconds(15));
            Assert.That(panel.Find("#host-db-login-fallback").TextContent, Does.Contain("Season database login fell back to the host login"));
            Assert.That(panel.Find("#host-problems-list").TextContent, Does.Contain("host login"));
        }

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        using (var bunitVi = new BunitContext())
        {
            bunitVi.JSInterop.Mode = JSRuntimeMode.Loose;
            bunitVi.Services.AddLogging();
            bunitVi.Services.AddSingleton(settings.Object);
            bunitVi.Services.AddSingleton(servers.Object);
            bunitVi.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            bunitVi.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object));
            bunitVi.AddAdministratorAuthorization();

            var panelVi = bunitVi.Render<HostOverviewPanel>();
            panelVi.WaitForState(() => panelVi.FindAll("#host-db-login-fallback").Count == 1, TimeSpan.FromSeconds(15));
            Assert.That(panelVi.Find("#host-db-login-fallback").TextContent, Does.Contain("tài khoản server"));
        }

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        SeasonDatabaseLoginStore.ClearFallbackNotice(saveDir);
        using (var bunitClean = new BunitContext())
        {
            bunitClean.JSInterop.Mode = JSRuntimeMode.Loose;
            bunitClean.Services.AddLogging();
            bunitClean.Services.AddSingleton(settings.Object);
            bunitClean.Services.AddSingleton(servers.Object);
            bunitClean.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
            bunitClean.Services.AddSingleton(new HostOverviewService(settings.Object, http.Object));
            bunitClean.AddAdministratorAuthorization();

            var panelClean = bunitClean.Render<HostOverviewPanel>();
            panelClean.WaitForState(() => panelClean.FindAll("#host-status").Count == 1, TimeSpan.FromSeconds(15));
            Assert.That(panelClean.FindAll("#host-db-login-fallback"), Is.Empty);
        }
    }

    /// <summary>
    /// Clearing a succeeding season's fallback notice leaves active notices for other seasons intact, and
    /// single-season notices always name the affected season.
    /// </summary>
    [Test]
    public void PerSeasonFallbackNotices_DoNotClearOtherSeasonsWhenOneSeasonSucceeds()
    {
        var saveDir = Path.Combine(this._root, "per-season-fallback");
        Directory.CreateDirectory(saveDir);

        SeasonDatabaseLoginStore.RecordFallbackNotice(saveDir, "s6", "Check database permissions.", "Kiểm tra quyền cơ sở dữ liệu.");
        SeasonDatabaseLoginStore.RecordFallbackNotice(saveDir, "s9", "Role verification failed.", "Xác minh vai trò thất bại.");

        var beforeClear = SeasonDatabaseLoginStore.TryReadFallbackNoticesBySeason(saveDir);
        Assert.That(beforeClear.Keys, Is.EquivalentTo(new[] { "s6", "s9" }));

        SeasonDatabaseLoginStore.ClearFallbackNotice(saveDir, "s9");
        var afterS9 = SeasonDatabaseLoginStore.TryReadFallbackNoticesBySeason(saveDir);
        Assert.That(afterS9.Keys, Is.EqualTo(new[] { "s6" }));

        var combinedAfterS9 = SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir);
        Assert.That(combinedAfterS9, Is.Not.Null);
        Assert.That(combinedAfterS9!.MessageEn, Does.Contain("Season 6.3"));
        Assert.That(combinedAfterS9.MessageEn, Does.Contain("Check database permissions."));
        Assert.That(combinedAfterS9.MessageEn, Does.Not.Contain("Season 9"));

        SeasonDatabaseLoginStore.ClearFallbackNotice(saveDir, "s6");
        Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNoticesBySeason(saveDir), Is.Empty);
        Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir), Is.Null);
    }

    /// <summary>
    /// Two different save folders produce distinct cluster role names so they never overwrite each other's passwords.
    /// </summary>
    [Test]
    public void FolderScopedRoles_AreDistinctAcrossSaveFolders()
    {
        var folderA = Path.Combine(this._root, "folder-a", "save");
        var folderB = Path.Combine(this._root, "folder-b", "save");

        var roleA = SeasonDatabaseLogins.RoleFor("s9", isSharedHost: false, folderA);
        var roleB = SeasonDatabaseLogins.RoleFor("s9", isSharedHost: false, folderB);
        var sharedA = SeasonDatabaseLogins.SharedHostRoleFor(folderA);
        var sharedB = SeasonDatabaseLogins.SharedHostRoleFor(folderB);

        Assert.Multiple(() =>
        {
            Assert.That(roleA, Does.StartWith("hnmo_s9_"));
            Assert.That(roleB, Does.StartWith("hnmo_s9_"));
            Assert.That(roleA, Is.Not.EqualTo(roleB));
            Assert.That(sharedA, Does.StartWith("hnmo_shared_"));
            Assert.That(sharedB, Does.StartWith("hnmo_shared_"));
            Assert.That(sharedA, Is.Not.EqualTo(sharedB));
            Assert.That(SeasonDatabaseLogins.ExtractFolderSuffix(roleA), Is.EqualTo(SeasonDatabaseLogins.FolderRoleSuffix(folderA)));
            Assert.That(SeasonDatabaseLogins.DisplaySeasonName(roleA), Is.EqualTo("Season 9"));
            Assert.That(SeasonDatabaseLogins.DisplaySeasonName(sharedA), Is.EqualTo("Shared Host"));
        });
    }

    private sealed class NotFoundHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
