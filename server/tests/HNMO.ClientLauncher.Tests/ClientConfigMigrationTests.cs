// <copyright file="ClientConfigMigrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using HNMO.ClientLauncher.Core;

[TestFixture]
[SupportedOSPlatform("windows")]
public sealed class ClientConfigMigrationTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-d2-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                foreach (var file in Directory.GetFiles(this._tempDir, "*", SearchOption.AllDirectories))
                {
                    var attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    }
                }

                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Test]
    public void ResolveAndMigrate_CreatesMissingDirMovesIdenticalBytesAndDeletesLegacy()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        var payload = Encoding.UTF8.GetBytes("[Window]\r\nWidth=1600\r\nHeight=900\r\n[UI]\r\nLocale=vi\r\n");
        File.WriteAllBytes(legacy, payload);

        var warnings = new List<string>();
        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            clientRoot,
            userConfigRoot: userRoot,
            warningSink: warnings.Add);

        var expectedTarget = Path.Combine(userRoot, "client.ini");
        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(expectedTarget));
            Assert.That(File.Exists(expectedTarget), Is.True);
            Assert.That(File.ReadAllBytes(expectedTarget), Is.EqualTo(payload));
            Assert.That(File.Exists(legacy), Is.False);
            Assert.That(warnings, Is.Empty);
        });
    }

    [Test]
    public void ResolveAndMigrate_ChecksDistinctLegacyExeDirectory()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var exeDir = Path.Combine(clientRoot, "game");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(exeDir);
        var legacy = Path.Combine(exeDir, "config.ini");
        var payload = Encoding.UTF8.GetBytes("[UI]\nLocale=vi\n");
        File.WriteAllBytes(legacy, payload);

        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            clientRoot,
            legacyExeDirectory: exeDir,
            userConfigRoot: userRoot);
        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(Path.Combine(userRoot, "client.ini")));
            Assert.That(File.ReadAllBytes(resolved), Is.EqualTo(payload));
            Assert.That(File.Exists(legacy), Is.False);
        });
    }

    [Test]
    public void ResolveAndMigrate_NeverOverwritesExistingClientIni()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(clientRoot);
        Directory.CreateDirectory(userRoot);

        var legacy = Path.Combine(clientRoot, "config.ini");
        var target = Path.Combine(userRoot, "client.ini");
        File.WriteAllText(legacy, "[UI]\nLocale=en\n");
        File.WriteAllText(target, "[UI]\nLocale=vi\n");

        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot);
        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(target));
            Assert.That(File.ReadAllText(target), Is.EqualTo("[UI]\nLocale=vi\n"));
            Assert.That(File.Exists(legacy), Is.True);
        });
    }

    [Test]
    public void ResolveAndMigrate_ReadOnlyLegacyFileIsNonFatalWithWarning()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        var payload = Encoding.UTF8.GetBytes("[Window]\nWidth=1280\nHeight=720\n");
        File.WriteAllBytes(legacy, payload);
        File.SetAttributes(legacy, File.GetAttributes(legacy) | FileAttributes.ReadOnly);

        var warnings = new List<string>();
        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            clientRoot,
            userConfigRoot: userRoot,
            warningSink: warnings.Add);

        var expectedTarget = Path.Combine(userRoot, "client.ini");
        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(expectedTarget));
            Assert.That(File.Exists(expectedTarget), Is.True);
            Assert.That(File.ReadAllBytes(expectedTarget), Is.EqualTo(payload));
            Assert.That(warnings, Is.Not.Empty);
        });
    }

    [Test]
    public void ResolveAndMigrate_FallsBackToLegacyWhenTargetDirCannotBeCreated()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        File.WriteAllText(legacy, "[Window]\nWidth=1024\n");
        var blocker = Path.Combine(this._tempDir, "file-not-dir");
        File.WriteAllText(blocker, "blocker");

        var warnings = new List<string>();
        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            clientRoot,
            userConfigRoot: blocker,
            warningSink: warnings.Add);

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(legacy));
            Assert.That(File.Exists(legacy), Is.True);
            Assert.That(warnings, Is.Not.Empty);
        });
    }

    [Test]
    public void ProblemReporter_PrefersUserClientIniAndFallsBackToLegacyWithoutMigrating()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(clientRoot);
        Directory.CreateDirectory(userRoot);
        File.WriteAllText(Path.Combine(clientRoot, "version.txt"), "1.0.8");
        File.WriteAllText(Path.Combine(clientRoot, "config.ini"), "[Window]\nWindowed=1\n[UI]\nLocale=en\n");

        var legacyZip = Path.Combine(this._tempDir, "legacy.zip");
        HNMO.ClientLauncher.ProblemReporter.CreateReport(clientRoot, legacyZip, fallbackLogDir: null, TimeProvider.System, 5, userRoot);
        Assert.That(File.Exists(Path.Combine(userRoot, "client.ini")), Is.False);
        using (var archive = ZipFile.OpenRead(legacyZip))
        using (var reader = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8))
        {
            var json = reader.ReadToEnd();
            Assert.That(json, Does.Contain("\"language\": \"en\""));
            Assert.That(json, Does.Contain("\"windowMode\": \"windowed\""));
        }

        File.WriteAllText(Path.Combine(userRoot, "client.ini"), "[Window]\nWindowed=0\n[UI]\nLocale=vi\n");
        var userZip = Path.Combine(this._tempDir, "user.zip");
        HNMO.ClientLauncher.ProblemReporter.CreateReport(clientRoot, userZip, fallbackLogDir: null, TimeProvider.System, 5, userRoot);
        using (var archive = ZipFile.OpenRead(userZip))
        using (var reader = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8))
        {
            var json = reader.ReadToEnd();
            Assert.That(json, Does.Contain("\"language\": \"vi\""));
            Assert.That(json, Does.Contain("\"windowMode\": \"fullscreen\""));
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_CreatesMissingClientIniAndPreservesUnrelatedSections()
    {
        var userRoot = Path.Combine(this._tempDir, "new-appdata", "HNMO");
        var iniPath = Path.Combine(userRoot, "client.ini");
        Assert.That(File.Exists(iniPath), Is.False);

        using (var createDialog = new ClientSettingsDialog("en", iniPath))
        {
            createDialog.SaveIniOverridesForTests();
        }

        Assert.That(File.Exists(iniPath), Is.True);

        // Now verify section-aware roundtrip: duplicate keys under an unrelated section must stay untouched.
        File.WriteAllText(
            iniPath,
            "[Other]\nWidth=999\nLocale=en\n\n[Window]\nWidth=1600\nHeight=900\nWindowed=0\n\n[UI]\nLocale=vi\n\n[Render]\nEnhancedLighting=1\nDynamicLights=1\nPostProcessing=1\n\n[CONNECTION SETTINGS]\nServerIP=10.2.3.4\nServerPort=44406\n");

        using (var editDialog = new ClientSettingsDialog("en", iniPath))
        {
            editDialog.SaveIniOverridesForTests();
        }

        var raw = File.ReadAllText(iniPath);
        var loaded = ConfigIniSettingsStore.Load(iniPath);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.Windowed, Is.False);
            Assert.That(loaded.Locale, Is.EqualTo("vi"));
            Assert.That(loaded.GetQualityPreset(), Is.EqualTo(GraphicsQualityPreset.High));
            Assert.That(raw, Does.Contain("[Other]"));
            Assert.That(raw, Does.Contain("Width=999"));
            Assert.That(raw, Does.Contain("ServerIP=10.2.3.4"));
            Assert.That(raw, Does.Contain("Locale=vi"));
        });
    }

    [Test]
    public void ResolveAndMigrate_SanitizesLegacyLoginCredentialsAndPreservesOtherSections()
    {
        var clientRoot = Path.Combine(this._tempDir, "install");
        var userRoot = Path.Combine(this._tempDir, "appdata", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        var bom = new byte[] { 0xEF, 0xBB, 0xBF };
        var body = Encoding.UTF8.GetBytes(
            "[Window]\r\nWidth=1600\r\nHeight=900\r\n" +
            "[LOGIN] # legacy\r\nRememberMe=1\r\nUsername=hero\r\nPassword=hunter2\r\nID=old\r\nPW=secret\r\nUser=u\r\nPass=p\r\nPwd=x\r\n" +
            "EncryptedPassword=plaintext123\r\nEncryptedUsername=01020304\r\n" +
            "[UI]\r\nLocale=vi\r\n[Render]\r\nVSync=1\r\n[Other] ; trailing\r\nID=42\r\n");
        var payload = new byte[bom.Length + body.Length];
        bom.CopyTo(payload, 0);
        body.CopyTo(payload, bom.Length);
        File.WriteAllBytes(legacy, payload);

        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot);
        var migratedBytes = File.ReadAllBytes(resolved);
        var migratedText = Encoding.UTF8.GetString(migratedBytes.AsSpan(bom.Length));

        Assert.Multiple(() =>
        {
            Assert.That(migratedBytes.AsSpan(0, 3).SequenceEqual(bom), Is.True);
            Assert.That(migratedText, Does.Not.Contain("Username=hero"));
            Assert.That(migratedText, Does.Not.Contain("Password=hunter2"));
            Assert.That(migratedText, Does.Not.Contain("ID=old"));
            Assert.That(migratedText, Does.Not.Contain("PW=secret"));
            Assert.That(migratedText, Does.Not.Contain("User=u"));
            Assert.That(migratedText, Does.Not.Contain("Pass=p"));
            Assert.That(migratedText, Does.Not.Contain("Pwd=x"));
            Assert.That(migratedText, Does.Not.Contain("plaintext123"));
            Assert.That(migratedText, Does.Contain("[LOGIN] # legacy\r\n"));
            Assert.That(migratedText, Does.Contain("EncryptedPassword=\r\n"));
            Assert.That(migratedText, Does.Contain("EncryptedUsername=01020304\r\n"));
            Assert.That(migratedText, Does.Contain("RememberMe=1\r\n"));
            Assert.That(migratedText, Does.Contain("[Window]\r\nWidth=1600\r\nHeight=900\r\n"));
            Assert.That(migratedText, Does.Contain("[UI]\r\nLocale=vi\r\n"));
            Assert.That(migratedText, Does.Contain("[Render]\r\nVSync=1\r\n"));
            Assert.That(migratedText, Does.Contain("[Other] ; trailing\r\nID=42\r\n"));
            Assert.That(File.Exists(legacy), Is.False);
        });
    }
}
