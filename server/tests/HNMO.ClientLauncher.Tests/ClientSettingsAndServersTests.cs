// <copyright file="ClientSettingsAndServersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NUnit.Framework;
using ConfigIniSettingsStore = HNMO.ClientLauncher.Core.ConfigIniSettingsStore;

/// <summary>
/// Unit tests for <see cref="ClientSettingsDialog"/> (music/sound sliders, color depth, EN/VI localization)
/// and saved server Edit/Remove actions on <see cref="MainForm"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public class ClientSettingsAndServersTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temporary directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up the temporary directory after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Verifies that sound and music sliders load and save independently without clobbering music volume.</summary>
    [Test]
    public void ClientSettingsDialog_SavesMusicAndSoundVolumesIndependently()
    {
        var iniPath = Path.Combine(this._tempDir, "config.ini");
        File.WriteAllText(
            iniPath,
            "[Audio]\nSoundVolume=8\nMusicVolume=3\n[Window]\nWidth=1280\nHeight=720\nWindowed=1\n");

        using var dialog = new ClientSettingsDialog("en", iniPath);
        Assert.Multiple(() =>
        {
            Assert.That(dialog.IsSoundEnabledForTests, Is.True);
            Assert.That(dialog.SoundVolumeValueForTests, Is.EqualTo(8));
            Assert.That(dialog.IsMusicEnabledForTests, Is.True);
            Assert.That(dialog.MusicVolumeValueForTests, Is.EqualTo(3));
        });

        dialog.SoundVolumeValueForTests = 9;
        dialog.MusicVolumeValueForTests = 2;
        dialog.SaveForTests(saveRegistry: false);

        var reloaded = ConfigIniSettingsStore.Load(iniPath);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.SoundVolume, Is.EqualTo(9));
            Assert.That(reloaded.MusicVolume, Is.EqualTo(2));
        });
    }

    /// <summary>Verifies that <see cref="ClientSettingsDialog"/> removes the Color depth control per D8 and round-trips INI settings.</summary>
    [Test]
    public void ClientSettingsDialog_RemovesColorDepthControl_AndRoundTripsIniSettings()
    {
        var iniPath = Path.Combine(this._tempDir, "config.ini");
        File.WriteAllText(
            iniPath,
            "[Window]\nWidth=1024\nHeight=768\nWindowed=1\n[Audio]\nSoundVolume=6\nMusicVolume=4\n");

        using var dialog = new ClientSettingsDialog("en", iniPath);
        var allTexts = CollectControlTexts(dialog);
        Assert.That(allTexts, Does.Not.Contain("Color Depth"));

        dialog.SoundVolumeValueForTests = 7;
        dialog.MusicVolumeValueForTests = 2;
        dialog.SaveForTests(saveRegistry: false);

        var reloaded = ConfigIniSettingsStore.Load(iniPath);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Width, Is.EqualTo(1024));
            Assert.That(reloaded.Height, Is.EqualTo(768));
            Assert.That(reloaded.SoundVolume, Is.EqualTo(7));
            Assert.That(reloaded.MusicVolume, Is.EqualTo(2));
        });
    }

    /// <summary>Verifies that <see cref="ClientSettingsDialog"/> localizes all visible controls in EN and VI.</summary>
    [Test]
    public void ClientSettingsDialog_LocalizesAllControlsForEnAndVi()
    {
        var iniPath = Path.Combine(this._tempDir, "config.ini");
        using var enDialog = new ClientSettingsDialog("en", iniPath);
        using var viDialog = new ClientSettingsDialog("vi", iniPath);

        var enTexts = enDialog.GetLocalizedTextsForTests();
        var viTexts = viDialog.GetLocalizedTextsForTests();

        Assert.Multiple(() =>
        {
            foreach (var key in enTexts.Keys)
            {
                Assert.That(enTexts[key], Is.Not.Empty, $"EN text for {key} should not be empty");
                Assert.That(viTexts[key], Is.Not.Empty, $"VI text for {key} should not be empty");
                Assert.That(viTexts[key], Is.Not.EqualTo(enTexts[key]), $"VI text for {key} should differ from EN");
            }

            Assert.That(viTexts["Title"], Is.EqualTo(LauncherLocalization.Get("SettingsTitle", "vi")));
            Assert.That(viTexts["Save"], Is.EqualTo(LauncherLocalization.Get("Ok", "vi")));
            Assert.That(viTexts["Cancel"], Is.EqualTo(LauncherLocalization.Get("Cancel", "vi")));
        });
    }

    /// <summary>Verifies that game language follows launcher language when no saved choice exists, and saved choice always wins.</summary>
    [Test]
    public void ClientSettingsDialog_DefaultsGameLanguageToLauncherLanguage_UnlessSavedInIni()
    {
        var unsetIniPath = Path.Combine(this._tempDir, "unset.ini");
        File.WriteAllText(unsetIniPath, "[Window]\nWidth=1280\nHeight=720\nWindowed=1\n");

        using var viUnsetDialog = new ClientSettingsDialog("vi", unsetIniPath);
        using var enUnsetDialog = new ClientSettingsDialog("en", unsetIniPath);

        var savedEnIniPath = Path.Combine(this._tempDir, "saved-en.ini");
        File.WriteAllText(savedEnIniPath, "[UI]\nLocale=en\n");
        using var viWithSavedEnDialog = new ClientSettingsDialog("vi", savedEnIniPath);

        var savedViIniPath = Path.Combine(this._tempDir, "saved-vi.ini");
        File.WriteAllText(savedViIniPath, "[UI]\nLocale=vi\n");
        using var enWithSavedViDialog = new ClientSettingsDialog("en", savedViIniPath);

        Assert.Multiple(() =>
        {
            Assert.That(viUnsetDialog.GetIniControlValuesForTests().Locale, Is.EqualTo("vi"));
            Assert.That(enUnsetDialog.GetIniControlValuesForTests().Locale, Is.EqualTo("en"));
            Assert.That(viWithSavedEnDialog.GetIniControlValuesForTests().Locale, Is.EqualTo("en"));
            Assert.That(enWithSavedViDialog.GetIniControlValuesForTests().Locale, Is.EqualTo("vi"));
        });
    }

    /// <summary>Verifies Edit and Remove saved server actions, localization in EN/VI, and catalog persistence.</summary>
    [Test]
    public void MainForm_EditAndRemoveSavedServer_UpdatesUiAndPersistsCatalog()
    {
        var catalogPath = Path.Combine(this._tempDir, "servers.json");
        using var http = new HttpClient(new StubHttpMessageHandler());
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
        };
        form.Show();
        try
        {
            var s1 = new SavedServerEntry
            {
                ServerId = "srv-1",
                Name = "Alpha Server",
                Host = "alpha.example.com",
                Port = 44506,
                WebsiteUrl = "https://alpha.example.com",
                LogoUrl = "https://alpha.example.com/logo.png",
                AccentColor = "#FFAA00",
                Description = "Old description",
                News = new List<string> { "Old news" },
                Notices = new List<ServerNoticeItem> { new() { Title = "Old notice" } },
                Theme = "modern",
                Support = new ServerSupportLinks { WebsiteUrl = "https://alpha.example.com", DiscordUrl = "https://discord.gg/old" },
                Status = "online",
                MaintenanceNote = "Back soon",
                PlayersOnline = 42,
                PingMs = 15,
                LastPlayedUtc = DateTimeOffset.UtcNow,
                LastPlayedSeason = "s9",
                SelectedSeason = "s9",
                Seasons = new List<ServerSeasonOption> { new() { Id = "s9", Name = "Season 9", Port = 44506 } },
                ServerVersion = "1.0.8",
                IsLanDiscovered = true,
            };
            var s2 = new SavedServerEntry
            {
                ServerId = "srv-2",
                Name = "Beta Server",
                Host = "beta.example.com",
                Port = 44406,
                WebsiteUrl = "https://beta.example.com",
            };

            form.SetTestServers(new[] { s1, s2 });
            Application.DoEvents();

            // Verify server menu contains Edit and Remove in EN and VI.
            form.SetLanguage("en");
            using (var enMenu = form.CreateServerMenuDialog())
            {
                var enAllText = CollectControlTexts(enMenu);
                Assert.That(enAllText, Does.Contain(LauncherLocalization.Get("EditServerShort", "en")));
                Assert.That(enAllText, Does.Contain(LauncherLocalization.Get("RemoveServerShort", "en")));
            }

            form.SetLanguage("vi");
            using (var viMenu = form.CreateServerMenuDialog())
            {
                var viAllText = CollectControlTexts(viMenu);
                Assert.That(viAllText, Does.Contain(LauncherLocalization.Get("EditServerShort", "vi")));
                Assert.That(viAllText, Does.Contain(LauncherLocalization.Get("RemoveServerShort", "vi")));
            }

            // Verify Edit dialog pre-fills name and URL.
            using (var editDialog = form.CreateEditServerDialog(s1, out var nameBox, out var urlBox))
            {
                Assert.That(nameBox.Text, Is.EqualTo("Alpha Server"));
                Assert.That(urlBox.Text, Is.EqualTo("https://alpha.example.com"));
            }

            // Name-only edit preserves host-specific metadata.
            var renamedOnly = form.ApplyEditServer(s1, "Alpha Name Only", "https://alpha.example.com", catalogPath);
            Assert.That(renamedOnly, Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(s1.Name, Is.EqualTo("Alpha Name Only"));
                Assert.That(s1.ServerId, Is.EqualTo("srv-1"));
                Assert.That(s1.Port, Is.EqualTo(44506));
                Assert.That(s1.LogoUrl, Is.EqualTo("https://alpha.example.com/logo.png"));
                Assert.That(s1.Seasons, Has.Count.EqualTo(1));
            });

            // Apply URL/address edit and verify all host-specific metadata is cleared and persisted.
            var edited = form.ApplyEditServer(s1, "Alpha Renamed", "https://play.alpha.example.com:8443", catalogPath);
            Assert.That(edited, Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(s1.Name, Is.EqualTo("Alpha Renamed"));
                Assert.That(s1.Host, Is.EqualTo("play.alpha.example.com"));
                Assert.That(s1.WebsiteUrl, Is.EqualTo("https://play.alpha.example.com:8443"));
                Assert.That(s1.ServerId, Is.Empty);
                Assert.That(s1.Port, Is.EqualTo(44406));
                Assert.That(s1.LogoUrl, Is.Null);
                Assert.That(s1.AccentColor, Is.Null);
                Assert.That(s1.Description, Is.Empty);
                Assert.That(s1.News, Is.Empty);
                Assert.That(s1.Notices, Is.Empty);
                Assert.That(s1.Theme, Is.EqualTo("classic"));
                Assert.That(s1.Support.DiscordUrl, Is.Empty);
                Assert.That(s1.Status, Is.EqualTo("offline"));
                Assert.That(s1.MaintenanceNote, Is.Empty);
                Assert.That(s1.PlayersOnline, Is.Zero);
                Assert.That(s1.PingMs, Is.Null);
                Assert.That(s1.LastPlayedUtc, Is.Null);
                Assert.That(s1.LastPlayedSeason, Is.Null);
                Assert.That(s1.SelectedSeason, Is.EqualTo("s6"));
                Assert.That(s1.Seasons, Is.Empty);
                Assert.That(s1.ServerVersion, Is.Null);
                Assert.That(s1.IsLanDiscovered, Is.False);
            });

            var loadedAfterEdit = ServerCatalog.Load(catalogPath);
            Assert.That(loadedAfterEdit.Select(x => x.Name), Is.EqualTo(new[] { "Alpha Renamed", "Beta Server" }));

            // Remove s1 and verify s2 remains and catalog is persisted.
            var removed = form.RemoveSavedServer(s1, catalogPath);
            Assert.That(removed, Is.True);

            var loadedAfterRemove = ServerCatalog.Load(catalogPath);
            Assert.Multiple(() =>
            {
                Assert.That(loadedAfterRemove, Has.Count.EqualTo(1));
                Assert.That(loadedAfterRemove[0].ServerId, Is.EqualTo("srv-2"));
                Assert.That(form.DisplayedServers.Select(x => x.ServerId), Is.EqualTo(new[] { "srv-2" }));
            });
            Application.DoEvents();
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>Verifies Add and Edit server dialogs show localized EN/VI error on invalid URL while preserving typed name/input.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void MainForm_AddAndEditServerDialogs_ShowLocalizedErrorOnInvalidUrlAndPreserveInput(string language)
    {
        using var http = new HttpClient(new StubHttpMessageHandler());
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
        };
        form.Show();
        try
        {
            form.SetLanguage(language);
            var server = new SavedServerEntry
            {
                ServerId = "srv-1",
                Name = "Alpha Server",
                Host = "alpha.example.com",
                Port = 44406,
                WebsiteUrl = "https://alpha.example.com",
            };
            form.SetTestServers(new[] { server });
            Application.DoEvents();

            var expectedError = LauncherLocalization.Get("InvalidServerUrlError", language);

            // Add server dialog: invalid URL sets localized error and keeps typed input.
            using (var addDialog = form.CreateAddServerDialog(out var addUrlBox))
            {
                addDialog.ShowInTaskbar = false;
                addDialog.StartPosition = FormStartPosition.Manual;
                addDialog.Location = new Point(-32000, -32000);
                addDialog.Show();
                try
                {
                    addUrlBox.Text = "not a valid url";
                    ((Button)addDialog.AcceptButton!).PerformClick();
                    var errorLabel = FindControlByName<Label>(addDialog, "InvalidUrlErrorLabel");
                    Assert.Multiple(() =>
                    {
                        Assert.That(errorLabel, Is.Not.Null);
                        Assert.That(errorLabel!.Visible, Is.True);
                        Assert.That(errorLabel.Text, Is.EqualTo(expectedError));
                        Assert.That(addUrlBox.Text, Is.EqualTo("not a valid url"));
                        Assert.That(addDialog.DialogResult, Is.EqualTo(DialogResult.None));
                    });
                }
                finally
                {
                    addDialog.Close();
                }
            }

            // Edit server dialog: invalid URL sets localized error and preserves typed name and URL.
            using (var editDialog = form.CreateEditServerDialog(server, out var editNameBox, out var editUrlBox))
            {
                editDialog.ShowInTaskbar = false;
                editDialog.StartPosition = FormStartPosition.Manual;
                editDialog.Location = new Point(-32000, -32000);
                editDialog.Show();
                try
                {
                    editNameBox.Text = "My Custom Name";
                    editUrlBox.Text = "ftp://invalid.example.com";
                    ((Button)editDialog.AcceptButton!).PerformClick();
                    var errorLabel = FindControlByName<Label>(editDialog, "InvalidUrlErrorLabel");
                    Assert.Multiple(() =>
                    {
                        Assert.That(errorLabel, Is.Not.Null);
                        Assert.That(errorLabel!.Visible, Is.True);
                        Assert.That(errorLabel.Text, Is.EqualTo(expectedError));
                        Assert.That(editNameBox.Text, Is.EqualTo("My Custom Name"));
                        Assert.That(editUrlBox.Text, Is.EqualTo("ftp://invalid.example.com"));
                        Assert.That(editDialog.DialogResult, Is.EqualTo(DialogResult.None));
                    });
                }
                finally
                {
                    editDialog.Close();
                }
            }
        }
        finally
        {
            form.Close();
        }
    }

    private static T? FindControlByName<T>(Control root, string name)
        where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T typed && string.Equals(child.Name, name, StringComparison.Ordinal))
            {
                return typed;
            }

            var nested = FindControlByName<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static string CollectControlTexts(Control root)
    {
        var texts = new List<string>();
        Collect(root, texts);
        return string.Join("\n", texts);

        static void Collect(Control c, List<string> acc)
        {
            if (!string.IsNullOrWhiteSpace(c.Text))
            {
                acc.Add(c.Text);
            }

            foreach (Control child in c.Controls)
            {
                Collect(child, acc);
            }
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
