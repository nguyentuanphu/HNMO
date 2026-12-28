// <copyright file="GameLauncherAndIniTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

[TestFixture]
public sealed class GameLauncherAndIniTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-ini-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Test]
    public void GameLauncher_LocatesMacOsGameBundleAndSetsArgsAndTicketEnv()
    {
        var resourcesDir = Path.Combine(_tempDir, "HNMO.app", "Contents", "Resources");
        var gameExe = Path.Combine(resourcesDir, "HNMO-game.app", "Contents", "MacOS", "Main");
        Directory.CreateDirectory(Path.GetDirectoryName(gameExe)!);
        Directory.CreateDirectory(Path.Combine(resourcesDir, "Data"));
        File.WriteAllBytes(gameExe, new byte[] { 0xCF, 0xFA, 0xED, 0xFE });
        File.WriteAllBytes(Path.Combine(resourcesDir, "Data", "hnmo.pak"), new byte[] { 1 });

        var located = GameLauncher.LocateGameExecutable(resourcesDir);
        Assert.That(located, Is.EqualTo(Path.GetFullPath(gameExe)));

        var workDir = GameLauncher.ResolveGameWorkingDirectory(located!, resourcesDir);
        Assert.That(workDir, Is.EqualTo(Path.GetFullPath(resourcesDir)));

        var startInfo = GameLauncher.CreateStartInfo(
            located!,
            "play.mu.local",
            44706,
            workDir,
            "alice",
            "ticket-abc-123",
            "  Titan MU\r\n");

        Assert.Multiple(() =>
        {
            Assert.That(startInfo.UseShellExecute, Is.False);
            Assert.That(startInfo.ArgumentList, Is.EqualTo(new[] { "connect", "/uplay.mu.local", "/p44706" }));
            Assert.That(startInfo.WorkingDirectory, Is.EqualTo(Path.GetFullPath(resourcesDir)));
            Assert.That(startInfo.Environment["HNMO_LOGIN_USER"], Is.EqualTo("alice"));
            Assert.That(startInfo.Environment["HNMO_LOGIN_TICKET"], Is.EqualTo("ticket-abc-123"));
            Assert.That(startInfo.Environment["HNMO_HOST_NAME"], Is.EqualTo("Titan MU"));
        });
    }

    [TestCase("http://127.0.0.1:8080/", "127.0.0.1", "http", 8080, "s6")]
    [TestCase("http://127.0.0.1:18180/", "127.0.0.1", "http", 18180, "s9")]
    [TestCase("http://192.168.5.26:18180/", "192.168.5.26", "http", 18180, "arena")]
    [TestCase("https://play.mu.local:8443/", "play.mu.local", "https", 8443, "classic")]
    [TestCase("https://play.mu.local/", "play.mu.local", "https", 443, "s9")]
    public void GameLauncher_ResolveWebMetadataEndpoint_PassesHttpAndHttpsForAllPortsAndRealms(
        string websiteUrl,
        string expectedHost,
        string expectedScheme,
        int expectedPort,
        string realm)
    {
        var (webHost, webScheme, webPort) = GameLauncher.ResolveWebMetadataEndpoint(websiteUrl);
        var startInfo = GameLauncher.CreateStartInfo(
            Path.Combine(_tempDir, "HNMO-game.exe"),
            expectedHost,
            45906,
            _tempDir,
            realm: realm,
            webHost: webHost,
            webScheme: webScheme,
            webPort: webPort);

        Assert.Multiple(() =>
        {
            Assert.That(startInfo.Environment["HNMO_WEB_HOST"], Is.EqualTo(expectedHost));
            Assert.That(startInfo.Environment["HNMO_WEB_SCHEME"], Is.EqualTo(expectedScheme));
            Assert.That(startInfo.Environment["HNMO_WEB_PORT"], Is.EqualTo(expectedPort.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(startInfo.Environment["HNMO_REALM"], Is.EqualTo(realm));
        });
    }

    [Test]
    public void GameLauncher_SanitizesAndTruncatesHostNameEnvironmentVariable()
    {
        var gameExe = Path.Combine(_tempDir, "Main");
        File.WriteAllBytes(gameExe, new byte[] { 1 });

        var previous = Environment.GetEnvironmentVariable("HNMO_HOST_NAME");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_HOST_NAME", "Inherited Host");
            var omitted = GameLauncher.CreateStartInfo(gameExe, "play.mu.local", 44406, _tempDir, hostName: null);
            var blank = GameLauncher.CreateStartInfo(gameExe, "play.mu.local", 44406, _tempDir, hostName: "   \r\n");
            var bidiOnly = GameLauncher.CreateStartInfo(gameExe, "play.mu.local", 44406, _tempDir, hostName: "\u202E\u2066\u2069\u200E\uFEFF\u061C");
            var stripped = GameLauncher.CreateStartInfo(gameExe, "play.mu.local", 44406, _tempDir, hostName: "  \uFEFF\u202ATi\u200Etan\u2028\u2029\t\u061C\u202EMU  ");
            var truncated = GameLauncher.CreateStartInfo(gameExe, "play.mu.local", 44406, _tempDir, hostName: new string('A', 127) + "😀");

            Assert.Multiple(() =>
            {
                Assert.That(omitted.Environment.ContainsKey("HNMO_HOST_NAME"), Is.False);
                Assert.That(blank.Environment.ContainsKey("HNMO_HOST_NAME"), Is.False);
                Assert.That(bidiOnly.Environment.ContainsKey("HNMO_HOST_NAME"), Is.False);
                Assert.That(stripped.Environment["HNMO_HOST_NAME"], Is.EqualTo("Titan MU"));
                Assert.That(string.Join(" ", stripped.ArgumentList), Does.Not.Contain("Titan MU"));
                Assert.That(truncated.Environment["HNMO_HOST_NAME"], Is.EqualTo(new string('A', 127)));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_HOST_NAME", previous);
        }
    }

    [Test]
    public void ConfigIniSettingsStore_RoundTripsWithoutClobberingUnrelatedSections()
    {
        var iniPath = Path.Combine(_tempDir, "config.ini");
        File.WriteAllText(
            iniPath,
            "; preserved comment\n[Window]\nWidth=1024\nHeight=768\nWindowed=1\n\n[CONNECTION SETTINGS]\nServerIP=10.0.0.5\nServerPort=44406\n");

        var settings = ConfigIniSettingsStore.Load(iniPath);
        Assert.That(settings.Width, Is.EqualTo(1024));
        Assert.That(settings.Height, Is.EqualTo(768));

        settings.Width = 1920;
        settings.Height = 1080;
        settings.Windowed = false;
        settings.SoundVolume = 7;
        settings.MusicVolume = 0;
        settings.Locale = "vi";
        settings.ApplyQualityPreset(GraphicsQualityPreset.Medium);
        ConfigIniSettingsStore.Save(iniPath, settings);

        var reloaded = ConfigIniSettingsStore.Load(iniPath);
        var raw = File.ReadAllText(iniPath);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Width, Is.EqualTo(1920));
            Assert.That(reloaded.Height, Is.EqualTo(1080));
            Assert.That(reloaded.Windowed, Is.False);
            Assert.That(reloaded.SoundVolume, Is.EqualTo(7));
            Assert.That(reloaded.MusicVolume, Is.Zero);
            Assert.That(reloaded.Locale, Is.EqualTo("vi"));
            Assert.That(reloaded.GetQualityPreset(), Is.EqualTo(GraphicsQualityPreset.Medium));
            Assert.That(raw, Does.Contain("; preserved comment"));
            Assert.That(raw, Does.Contain("ServerIP=10.0.0.5"));
        });
    }

    [Test]
    public void ConfigIniSettingsStore_MigratesLegacyAndProtectsExistingClientIni()
    {
        var clientRoot = Path.Combine(_tempDir, "client");
        var userRoot = Path.Combine(_tempDir, "user-config", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        var payload = Encoding.UTF8.GetBytes("[Window]\nWidth=1600\nHeight=900\n[UI]\nLocale=vi\n");
        File.WriteAllBytes(legacy, payload);

        var warnings = new List<string>();
        var migrated = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot, warningSink: warnings.Add);
        var expected = Path.Combine(userRoot, "client.ini");
        Assert.Multiple(() =>
        {
            Assert.That(migrated, Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(expected), Is.EqualTo(payload));
            Assert.That(File.Exists(legacy), Is.True);
            Assert.That(File.ReadAllBytes(legacy), Is.EqualTo(payload));
            Assert.That(warnings, Is.Empty);
        });

        // Existing client.ini must never be overwritten by a recreated legacy config.ini.
        File.WriteAllText(legacy, "[UI]\nLocale=en\n");
        var preserved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot, warningSink: warnings.Add);
        Assert.Multiple(() =>
        {
            Assert.That(preserved, Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(expected), Is.EqualTo(payload));
            Assert.That(File.Exists(legacy), Is.True);
        });

        // Core ProblemReporter reads user client.ini over legacy config.ini.
        var zipPath = ProblemReporter.CreateReportArchive(clientRoot, _tempDir, userConfigRoot: userRoot);
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        using var reader = new StreamReader(zip.GetEntry("safe-config.json")!.Open(), Encoding.UTF8);
        var safeJson = reader.ReadToEnd();
        Assert.That(safeJson, Does.Contain("\"Locale\": \"vi\""));
    }

    [Test]
    public void ConfigIniSettingsStore_ReadOnlyLegacyAndUncreatableDirAreNonFatal()
    {
        var clientRoot = Path.Combine(_tempDir, "ro-client");
        var userRoot = Path.Combine(_tempDir, "ro-user");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        File.WriteAllText(legacy, "[Window]\nWidth=1024\n");
        if (!OperatingSystem.IsWindows())
        {
            // POSIX unlink() checks parent directory write permission, not the file's write bit.
            if (Environment.IsPrivilegedProcess)
            {
                Assert.Ignore("Privileged Unix user bypasses directory read-only mode bits.");
            }

            File.SetUnixFileMode(clientRoot, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
        else
        {
            File.SetAttributes(legacy, File.GetAttributes(legacy) | FileAttributes.ReadOnly);
        }

        try
        {
            var warnings = new List<string>();
            var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot, warningSink: warnings.Add);
            Assert.That(resolved, Is.EqualTo(Path.Combine(userRoot, "client.ini")));
            Assert.That(File.Exists(resolved), Is.True);
            Assert.That(File.Exists(legacy), Is.True);
            Assert.That(warnings, Is.Empty);

            var blocker = Path.Combine(_tempDir, "blocker-file");
            File.WriteAllText(blocker, "x");
            var fallback = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: blocker, warningSink: warnings.Add);
            Assert.That(fallback, Is.EqualTo(legacy));
            Assert.That(warnings, Is.Not.Empty);
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(clientRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            else if (File.Exists(legacy))
            {
                File.SetAttributes(legacy, File.GetAttributes(legacy) & ~FileAttributes.ReadOnly);
            }
        }
    }

    [Test]
    public void ServerCatalog_OfflineFallbackIncludesAllFourRealmsAndBuildsPlayUrl()
    {
        var seasons = ServerCatalog.BuildOfflineFallbackSeasons(44406, "classic");
        var expectedVersion = ServerCatalog.GetAssemblyVersion();
        Assert.Multiple(() =>
        {
            Assert.That(seasons.Select(s => (s.Key, s.Port)).ToArray(), Is.EqualTo(new[]
            {
                ("s6", 44406),
                ("s9", 44506),
                ("arena", 44606),
                ("classic", 44706),
            }));
            Assert.That(seasons.Select(s => s.Label).ToArray(), Is.EqualTo(new[]
            {
                "Season 6.3",
                "Season 9",
                "Arena",
                "Classic 0.97d",
            }));
            Assert.That(seasons[0].Version, Is.EqualTo(expectedVersion));
            Assert.That(seasons[1].Version, Is.EqualTo(expectedVersion));
            Assert.That(seasons[2].Version, Is.EqualTo(expectedVersion));
            Assert.That(seasons[3].Version, Is.EqualTo("0.97d"));
        });

        var entry = new SavedServerEntry
        {
            Name = "Lorencia",
            Host = "lorencia.example",
            Port = 44406,
            WebsiteUrl = "https://lorencia.example/news",
            SelectedSeason = "classic",
        };
        var selected = ServerCatalog.ResolveSelectedSeasonOption(entry);
        Assert.That(selected.Key, Is.EqualTo("classic"));
        Assert.That(selected.Port, Is.EqualTo(44706));

        var browserUrl = ServerCatalog.BuildPlayInBrowserUrl(entry);
        Assert.That(browserUrl, Is.EqualTo("https://lorencia.example/account.html?season=classic#play"));
    }

    [Test]
    public async Task ServerCatalog_FetchesLauncherInfoAndRedeemsDesktopTicketAsync()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/website/launcher-info")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """
                        {
                          "name": "Mac Realm",
                          "version": "1.0.8",
                          "minClientVersion": "1.0.8",
                          "tagline": "Native Metal Client",
                          "seasons": [
                            { "key": "s6", "label": "Season 6.3", "port": 44406, "status": "online" },
                            { "key": "classic", "label": "Classic 0.97d", "port": 44706, "status": "online" }
                          ],
                          "notices": [
                            { "id": "n1", "title": "macOS Support Live", "summary": "Play natively on Apple Silicon." }
                          ]
                        }
                        """,
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (req.RequestUri.AbsolutePath == "/portal/desktop-ticket/redeem")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"ok":true,"loginName":"macplayer","gameTicket":"tk-999"}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var server = new SavedServerEntry
        {
            Name = "Mac",
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = "https://mac.example",
        };

        var refreshed = await ServerCatalog.RefreshLauncherInfoAsync(server, http);
        Assert.That(refreshed, Is.True);
        Assert.That(server.Name, Is.EqualTo("Mac Realm"));
        Assert.That(server.Tagline, Is.EqualTo("Native Metal Client"));
        Assert.That(server.Notices.Count, Is.EqualTo(1));

        var ticket = await ServerCatalog.RedeemDesktopTicketAsync(server, "macplayer", "code-123", http);
        Assert.That(ticket, Is.EqualTo(("macplayer", "tk-999")));
    }

    [Test]
    public void ExternalBrowserOpener_AcceptsHttpsOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ExternalBrowserOpener.IsAllowedUrl("https://hnmo.example/play", out var httpsUri), Is.True);
            Assert.That(httpsUri?.Scheme, Is.EqualTo("https"));
            Assert.That(ExternalBrowserOpener.IsAllowedUrl("http://hnmo.example/play", out _), Is.False);
            Assert.That(ExternalBrowserOpener.IsAllowedUrl("javascript:alert(1)", out _), Is.False);
            Assert.That(ExternalBrowserOpener.IsAllowedUrl("file:///etc/passwd", out _), Is.False);
            Assert.That(ExternalBrowserOpener.IsAllowedUrl(string.Empty, out _), Is.False);
            Assert.That(ExternalBrowserOpener.IsAllowedUrl(null, out _), Is.False);
            Assert.That(ExternalBrowserOpener.TryOpen("http://hnmo.example/play"), Is.False);
            Assert.That(ExternalBrowserOpener.TryOpen("javascript:alert(1)"), Is.False);
            Assert.That(ExternalBrowserOpener.TryOpen("file:///etc/passwd"), Is.False);
            Assert.That(ExternalBrowserOpener.TryOpen(null), Is.False);
        });
    }

    [Test]
    public void ConfigIniSettingsStore_MigrationSanitizesLegacyLoginCredentialsAndPreservesOtherSections()
    {
        var clientRoot = Path.Combine(_tempDir, "cred-client");
        var userRoot = Path.Combine(_tempDir, "cred-user", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        File.WriteAllText(
            legacy,
            "[Window]\nWidth=1280\n[LOGIN] # legacy\nRememberMe=1\nSavePassword=1\nUsername=hero\nPassword=hunter2\nID=old\nPW=secret\n" +
            "User=u\nPass=p\nPwd=x\nEncryptedPassword=plaintext123\nEncryptedPassword=0a0b0c0d\nEncryptedUsername=01020304\n" +
            "[UI]\nLocale=en\n[Render]\nVSync=1\n[Other] ; trailing\nID=42\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot);
        var text = File.ReadAllText(resolved, Encoding.UTF8);

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Not.Contain("Username=hero"));
            Assert.That(text, Does.Not.Contain("Password=hunter2"));
            Assert.That(text, Does.Not.Contain("ID=old"));
            Assert.That(text, Does.Not.Contain("PW=secret"));
            Assert.That(text, Does.Not.Contain("User=u"));
            Assert.That(text, Does.Not.Contain("Pass=p"));
            Assert.That(text, Does.Not.Contain("Pwd=x"));
            Assert.That(text, Does.Not.Contain("plaintext123"));
            Assert.That(text, Does.Contain("[LOGIN] # legacy\n"));
            Assert.That(text, Does.Contain("EncryptedPassword=\n"));
            if (OperatingSystem.IsWindows())
            {
                Assert.That(text, Does.Contain("EncryptedPassword=0a0b0c0d\n"));
                Assert.That(text, Does.Contain("EncryptedUsername=01020304\n"));
                Assert.That(text, Does.Contain("SavePassword=1\n"));
            }
            else
            {
                Assert.That(text, Does.Not.Contain("0a0b0c0d"));
                Assert.That(text, Does.Not.Contain("01020304"));
                Assert.That(text, Does.Contain("EncryptedUsername=\n"));
                Assert.That(text, Does.Contain("SavePassword=0\n"));
            }

            Assert.That(text, Does.Contain("[Window]\nWidth=1280\n"));
            Assert.That(text, Does.Contain("[UI]\nLocale=en\n"));
            Assert.That(text, Does.Contain("[Render]\nVSync=1\n"));
            Assert.That(text, Does.Contain("[Other] ; trailing\nID=42\n"));
            Assert.That(File.Exists(legacy), Is.True);
        });
    }

    [Test]
    public void MacOsCredentialStore_WithoutKeychainOrHooks_FailsClosedAndWritesNoVaultKey()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Ignore("macOS uses the real Keychain when no override hooks are provided.");
        }

        var vaultDir = Path.Combine(_tempDir, "no-fallback-vault");
        var store = new MacOsCredentialStore(vaultDir);

        Assert.Multiple(() =>
        {
            Assert.That(store.Save("srv-1", "hero", "SuperSecretPassword!"), Is.False);
            Assert.That(File.Exists(Path.Combine(vaultDir, ".vault-key")), Is.False);
            Assert.That(Directory.Exists(vaultDir), Is.False);
            Assert.That(store.TryLoad("srv-1"), Is.Null);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConfigIniSettingsStore_DecodesUtf16BomToUtf8AndSanitizesLoginCredentials(bool bigEndian)
    {
        var clientRoot = Path.Combine(_tempDir, bigEndian ? "u16be-client" : "u16le-client");
        var userRoot = Path.Combine(_tempDir, bigEndian ? "u16be-user" : "u16le-user", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        const string content =
            "[Window]\nWidth=1600\n; Vi\u1EC7t\n" +
            "[LOGIN]\nRememberMe=1\nSavePassword=1\nUsername=hero\nPassword=hunter2\nID=old\nPW=secret\n" +
            "EncryptedPassword=plaintext123\nEncryptedUsername=01020304\n" +
            "[UI] # lang\nLocale=vi\n[Other] ; keep\nID=42\n";
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true);
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(content);
        var payload = new byte[preamble.Length + body.Length];
        preamble.CopyTo(payload, 0);
        body.CopyTo(payload, preamble.Length);
        File.WriteAllBytes(legacy, payload);

        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot);
        var migratedBytes = File.ReadAllBytes(resolved);
        var text = Encoding.UTF8.GetString(migratedBytes);

        Assert.Multiple(() =>
        {
            Assert.That(migratedBytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE }), Is.False);
            Assert.That(migratedBytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF }), Is.False);
            Assert.That(migratedBytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }), Is.False);
            Assert.That(text, Does.Not.Contain("Username=hero"));
            Assert.That(text, Does.Not.Contain("Password=hunter2"));
            Assert.That(text, Does.Not.Contain("ID=old"));
            Assert.That(text, Does.Not.Contain("PW=secret"));
            Assert.That(text, Does.Not.Contain("plaintext123"));
            Assert.That(text, Does.Contain("Vi\u1EC7t"));
            Assert.That(text, Does.Contain("[UI] # lang\nLocale=vi\n"));
            Assert.That(text, Does.Contain("[Other] ; keep\nID=42\n"));
            if (OperatingSystem.IsWindows())
            {
                Assert.That(text, Does.Contain("EncryptedUsername=01020304\n"));
            }
            else
            {
                Assert.That(text, Does.Not.Contain("01020304"));
                Assert.That(text, Does.Contain("SavePassword=0\n"));
                var dirMode = File.GetUnixFileMode(userRoot);
                var fileMode = File.GetUnixFileMode(resolved);
                Assert.That(dirMode, Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
                Assert.That(fileMode, Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            }

            Assert.That(File.Exists(legacy), Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConfigIniSettingsStore_RefusesOddLengthUtf16WithoutCopyingRawBytes(bool bigEndian)
    {
        var clientRoot = Path.Combine(_tempDir, bigEndian ? "odd-be-client" : "odd-le-client");
        var userRoot = Path.Combine(_tempDir, bigEndian ? "odd-be-user" : "odd-le-user", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: true);
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes("[LOGIN]\nPW=secret\n");
        var payload = new byte[preamble.Length + body.Length + 1];
        preamble.CopyTo(payload, 0);
        body.CopyTo(payload, preamble.Length);
        payload[^1] = (byte)'x';
        File.WriteAllBytes(legacy, payload);

        var warnings = new List<string>();
        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot, warningSink: warnings.Add);

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(legacy));
            Assert.That(File.Exists(Path.Combine(userRoot, "client.ini")), Is.False);
            Assert.That(File.Exists(legacy), Is.True);
            Assert.That(warnings, Is.Not.Empty);
        });
    }

    [Test]
    public void ConfigIniSettingsStore_LoadAndSaveHandleTrailingCommentsOnSectionHeaders()
    {
        var iniPath = Path.Combine(_tempDir, "trailing-comments.ini");
        File.WriteAllText(
            iniPath,
            "[Window] ; size\nWidth=1600\nHeight=900\nWindowed=0\n[UI] # language\nLocale=vi\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var loaded = ConfigIniSettingsStore.Load(iniPath);
        loaded.Width = 1920;
        loaded.Locale = "en";
        ConfigIniSettingsStore.Save(iniPath, loaded);

        var saved = File.ReadAllText(iniPath, Encoding.UTF8);
        Assert.Multiple(() =>
        {
            Assert.That(saved, Does.Contain("[Window] ; size"));
            Assert.That(saved, Does.Contain("[UI] # language"));
            Assert.That(saved, Does.Not.Contain("[Window]" + Environment.NewLine));
            Assert.That(saved, Does.Not.Contain("[UI]" + Environment.NewLine));
            Assert.That(saved, Does.Contain("Width=1920"));
            Assert.That(saved, Does.Contain("Locale=en"));
        });
    }

    [Test]
    public void ConfigIniSettingsStore_UnsetHomeAndXdgDoesNotFallbackToSharedTempOnPosix()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("POSIX HOME/XDG_CONFIG_HOME behavior.");
        }

        var oldHome = Environment.GetEnvironmentVariable("HOME");
        var oldXdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        try
        {
            Environment.SetEnvironmentVariable("HOME", null);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
            Assert.That(ConfigIniSettingsStore.GetUserConfigDirectory(), Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOME", oldHome);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", oldXdg);
        }
    }

    [TestCase(0xFF, 0xFE, 0x00, 0x00)]
    [TestCase(0x00, 0x00, 0xFE, 0xFF)]
    public void ConfigIniSettingsStore_RefusesUtf32BomWithoutCopyingRawBytes(byte b0, byte b1, byte b2, byte b3)
    {
        var clientRoot = Path.Combine(_tempDir, $"u32-{b0:X2}-client");
        var userRoot = Path.Combine(_tempDir, $"u32-{b0:X2}-user", "HNMO");
        Directory.CreateDirectory(clientRoot);
        var legacy = Path.Combine(clientRoot, "config.ini");
        File.WriteAllBytes(legacy, [b0, b1, b2, b3, 0x5B, 0x00, 0x00, 0x00]);

        var warnings = new List<string>();
        var resolved = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(clientRoot, userConfigRoot: userRoot, warningSink: warnings.Add);

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.EqualTo(legacy));
            Assert.That(File.Exists(Path.Combine(userRoot, "client.ini")), Is.False);
            Assert.That(File.Exists(legacy), Is.True);
            Assert.That(warnings, Is.Not.Empty);
        });
    }

    [Test]
    public void ProblemReporter_RedactSensitiveText_HandlesLeadingBomBeforeLoginSection()
    {
        var redacted = ProblemReporter.RedactSensitiveText(
            "\uFEFF[LOGIN]\nID=legacyuser\nPW=legacypass\n[Other]\nID=42\n");

        Assert.Multiple(() =>
        {
            Assert.That(redacted, Does.Not.Contain("legacyuser"));
            Assert.That(redacted, Does.Not.Contain("legacypass"));
            Assert.That(redacted, Does.Contain("ID=[REDACTED]"));
            Assert.That(redacted, Does.Contain("PW=[REDACTED]"));
            Assert.That(redacted, Does.Contain("[Other]" + Environment.NewLine + "ID=42"));
        });
    }

    [Test]
    public void ConfigIniSettingsStore_Load_DefaultsToLauncherLocale_WhenNoSavedChoiceExists()
    {
        var missingPath = Path.Combine(_tempDir, "missing-client.ini");
        var unsetPath = Path.Combine(_tempDir, "unset-client.ini");
        File.WriteAllText(unsetPath, "[Window]\nWidth=1280\nHeight=720\nWindowed=1\n");

        Assert.Multiple(() =>
        {
            Assert.That(ConfigIniSettingsStore.Load(missingPath, "vi").Locale, Is.EqualTo("vi"));
            Assert.That(ConfigIniSettingsStore.Load(missingPath, "en").Locale, Is.EqualTo("en"));
            Assert.That(ConfigIniSettingsStore.Load(unsetPath, "vi").Locale, Is.EqualTo("vi"));
            Assert.That(ConfigIniSettingsStore.Load(unsetPath, "en").Locale, Is.EqualTo("en"));
        });
    }

    [Test]
    public void ConfigIniSettingsStore_Load_SavedChoiceWinsOverLauncherLocale()
    {
        var savedEnPath = Path.Combine(_tempDir, "saved-en.ini");
        File.WriteAllText(savedEnPath, "[UI]\nLocale=en\n");

        var savedViPath = Path.Combine(_tempDir, "saved-vi.ini");
        File.WriteAllText(savedViPath, "[UI]\nLocale=vi\n");

        var legacyEnPath = Path.Combine(_tempDir, "legacy-en.ini");
        File.WriteAllText(legacyEnPath, "[LOGIN]\nLanguageSelection=Eng\n");

        var legacyViPath = Path.Combine(_tempDir, "legacy-vi.ini");
        File.WriteAllText(legacyViPath, "[LOGIN]\nLanguageSelection=Vi\n");

        Assert.Multiple(() =>
        {
            Assert.That(ConfigIniSettingsStore.Load(savedEnPath, "vi").Locale, Is.EqualTo("en"));
            Assert.That(ConfigIniSettingsStore.Load(savedViPath, "en").Locale, Is.EqualTo("vi"));
            Assert.That(ConfigIniSettingsStore.Load(legacyEnPath, "vi").Locale, Is.EqualTo("en"));
            Assert.That(ConfigIniSettingsStore.Load(legacyViPath, "en").Locale, Is.EqualTo("vi"));
        });
    }

    [Test]
    public void ConfigIniSettingsStore_EnsureDefaultLocaleBeforeLaunch_WritesOnlyWhenUnset()
    {
        var missingPath = Path.Combine(_tempDir, "launch-missing.ini");
        var unsetPath = Path.Combine(_tempDir, "launch-unset.ini");
        File.WriteAllText(unsetPath, "[Window]\nWidth=1280\nHeight=720\n");

        var savedEnPath = Path.Combine(_tempDir, "launch-saved-en.ini");
        const string savedEnRaw = "[UI]\nLocale=en\n# untouched-marker\n";
        File.WriteAllText(savedEnPath, savedEnRaw);

        var wroteMissing = ConfigIniSettingsStore.EnsureDefaultLocaleBeforeLaunch(missingPath, "vi");
        var wroteUnset = ConfigIniSettingsStore.EnsureDefaultLocaleBeforeLaunch(unsetPath, "vi");
        var wroteSaved = ConfigIniSettingsStore.EnsureDefaultLocaleBeforeLaunch(savedEnPath, "vi");

        Assert.Multiple(() =>
        {
            Assert.That(wroteMissing, Is.True);
            Assert.That(ConfigIniSettingsStore.Load(missingPath).Locale, Is.EqualTo("vi"));
            Assert.That(wroteUnset, Is.True);
            Assert.That(ConfigIniSettingsStore.Load(unsetPath).Locale, Is.EqualTo("vi"));
            Assert.That(wroteSaved, Is.False);
            Assert.That(File.ReadAllText(savedEnPath), Is.EqualTo(savedEnRaw));
        });
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
