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

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
