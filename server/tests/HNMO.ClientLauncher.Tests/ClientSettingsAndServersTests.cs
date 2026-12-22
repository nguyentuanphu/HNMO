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

    /// <summary>Verifies that color depth loads from and persists to <c>config.ini</c> via <see cref="ConfigIniSettingsStore"/>.</summary>
    [Test]
    public void ClientSettingsDialog_PersistsColorDepthViaConfigIniSettingsStore()
    {
        var iniPath = Path.Combine(this._tempDir, "config.ini");
        File.WriteAllText(
            iniPath,
            "[Graphics]\nColorDepth=16\n[Window]\nWidth=1024\nHeight=768\nWindowed=1\n");

        using (var dialog = new ClientSettingsDialog("en", iniPath))
        {
            Assert.That(dialog.SelectedColorDepthIndexForTests, Is.EqualTo(0));
            dialog.SelectedColorDepthIndexForTests = 1;
            dialog.SaveForTests(saveRegistry: false);
        }

        var reloaded32 = ConfigIniSettingsStore.Load(iniPath);
        Assert.That(reloaded32.ColorDepth, Is.EqualTo(32));

        using (var dialog2 = new ClientSettingsDialog("en", iniPath))
        {
            Assert.That(dialog2.SelectedColorDepthIndexForTests, Is.EqualTo(1));
            dialog2.SelectedColorDepthIndexForTests = 0;
            dialog2.SaveForTests(saveRegistry: false);
        }

        var reloaded16 = ConfigIniSettingsStore.Load(iniPath);
        Assert.That(reloaded16.ColorDepth, Is.EqualTo(16));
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
            Assert.That(viTexts["ColorDepth16"], Is.EqualTo(LauncherLocalization.Get("ColorDepth16", "vi")));
            Assert.That(viTexts["ColorDepth32"], Is.EqualTo(LauncherLocalization.Get("ColorDepth32", "vi")));
            Assert.That(viTexts["Save"], Is.EqualTo(LauncherLocalization.Get("Ok", "vi")));
            Assert.That(viTexts["Cancel"], Is.EqualTo(LauncherLocalization.Get("Cancel", "vi")));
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
                Port = 44406,
                WebsiteUrl = "https://alpha.example.com",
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

            // Apply edit and verify persistence.
            var edited = form.ApplyEditServer(s1, "Alpha Renamed", "https://play.alpha.example.com:8443", catalogPath);
            Assert.That(edited, Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(s1.Name, Is.EqualTo("Alpha Renamed"));
                Assert.That(s1.Host, Is.EqualTo("play.alpha.example.com"));
                Assert.That(s1.WebsiteUrl, Is.EqualTo("https://play.alpha.example.com:8443"));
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
