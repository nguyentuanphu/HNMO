// <copyright file="ServerCatalogIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;

/// <summary>
/// Regression tests verifying i426 test isolation: <see cref="MainForm"/>, <see cref="ServerCatalog"/>,
/// and <see cref="DpapiCredentialStore"/> never read, load, create, or modify the real machine
/// <c>%LocalAppData%\HNMO\servers.json</c> during test runs.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public sealed class ServerCatalogIsolationTests
{
    /// <summary>
    /// Verifies that <see cref="MainForm"/> construction, <c>StageJoinRequest</c>, <c>Show</c>,
    /// update/repair execution, server edits, and server removal write only inside the isolated test directory
    /// and leave <see cref="ServerCatalog.GetRealDefaultPathForTests"/> completely untouched.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous test execution.</returns>
    [Test]
    public async Task MainForm_LifecycleJoinUpdateRepairEditRemove_NeverTouchesRealServerCatalogAsync()
    {
        var realCatalogPath = ServerCatalog.GetRealDefaultPathForTests();
        var realExistedBefore = File.Exists(realCatalogPath);
        var realBytesBefore = realExistedBefore ? File.ReadAllBytes(realCatalogPath) : null;
        var realLastWriteUtcBefore = realExistedBefore ? File.GetLastWriteTimeUtc(realCatalogPath) : (DateTime?)null;

        var isolatedRoot = Path.GetFullPath(TestUserDataIsolationFixture.ActiveIsolatedDirectory);
        var isolatedCatalogPath = Path.GetFullPath(ServerCatalog.DefaultPath);
        Assert.Multiple(() =>
        {
            Assert.That(
                isolatedCatalogPath.StartsWith(isolatedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                Is.True,
                $"Expected ServerCatalog.DefaultPath '{isolatedCatalogPath}' to be inside isolated root '{isolatedRoot}'.");
            Assert.That(
                string.Equals(isolatedCatalogPath, Path.GetFullPath(realCatalogPath), StringComparison.OrdinalIgnoreCase),
                Is.False,
                "Isolated ServerCatalog.DefaultPath must never equal the real catalog path.");
        });

        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-iso-client-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clientDir);
        using var http = new HttpClient(new NotFoundStubHandler());

        try
        {
            if (File.Exists(isolatedCatalogPath))
            {
                File.Delete(isolatedCatalogPath);
            }

            using (var defaultForm = new MainForm())
            {
                Assert.That(defaultForm.CatalogPathForTests, Is.EqualTo(isolatedCatalogPath));
                Assert.That(defaultForm.DisplayedServers, Is.Empty, "Test MainForm must not load real servers from the computer.");
            }

            var join = new JoinRequest(
                "isolated-join.test.invalid",
                44406,
                "Isolated Join Server",
                "s6",
                "https://isolated-join.test.invalid",
                "srv-iso-join");
            using (var joinForm = new MainForm(join, http, clientDir)
            {
                HubLatestUrl = null,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                SuppressMessageBoxesForTests = true,
            })
            {
                joinForm.Show();
                Application.DoEvents();

                Assert.That(joinForm.CatalogPathForTests, Is.EqualTo(isolatedCatalogPath));
                Assert.That(File.Exists(isolatedCatalogPath), Is.True, "StageJoinRequest should persist only to the isolated catalog.");
                var savedAfterJoin = ServerCatalog.Load();
                Assert.That(savedAfterJoin.Any(s => s.Name == "Isolated Join Server"), Is.True);

                joinForm.Close();
            }

            using (var workForm = new MainForm(null, http, clientDir)
            {
                HubLatestUrl = null,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                SuppressMessageBoxesForTests = true,
            })
            {
                var testServer = new SavedServerEntry
                {
                    ServerId = "srv-iso-work",
                    Name = "Iso Work Server",
                    Host = "iso-work.test.invalid",
                    Port = 44406,
                    WebsiteUrl = "https://iso-work.test.invalid",
                    Status = "offline",
                };
                workForm.SetTestServers(new[] { testServer });

                var updated = await workForm.RunClientUpdateForTestsAsync(testServer).ConfigureAwait(true);
                Assert.That(updated, Is.False);

                await workForm.RepairForTestsAsync().ConfigureAwait(true);

                Assert.That(workForm.ApplyEditServer(testServer, "Iso Edited Server", "https://iso-edited.test.invalid"), Is.True);
                Assert.That(ServerCatalog.Load().Any(s => s.Name == "Iso Edited Server"), Is.True);

                Assert.That(workForm.RemoveSavedServer(testServer), Is.True);
                Assert.That(ServerCatalog.Load(), Is.Empty);
            }
        }
        finally
        {
            if (File.Exists(isolatedCatalogPath))
            {
                File.Delete(isolatedCatalogPath);
            }

            if (Directory.Exists(clientDir))
            {
                Directory.Delete(clientDir, recursive: true);
            }
        }

        AssertRealFileUnchanged(realCatalogPath, realExistedBefore, realBytesBefore, realLastWriteUtcBefore);
    }

    /// <summary>
    /// Verifies that <see cref="MainForm"/> loads servers exclusively from the isolated catalog and honors
    /// <see cref="MainForm.SkipCatalogSaveForTests"/> across <c>ReceiveExternalJoinRequest</c>,
    /// <c>ApplyEditServer</c>, and <c>RemoveSavedServer</c>.
    /// </summary>
    [Test]
    public void MainForm_LoadsOnlyIsolatedCatalog_AndHonorsSkipCatalogSaveForTests()
    {
        var realCatalogPath = ServerCatalog.GetRealDefaultPathForTests();
        var realExistedBefore = File.Exists(realCatalogPath);
        var realBytesBefore = realExistedBefore ? File.ReadAllBytes(realCatalogPath) : null;
        var realLastWriteUtcBefore = realExistedBefore ? File.GetLastWriteTimeUtc(realCatalogPath) : (DateTime?)null;

        var isolatedCatalogPath = Path.GetFullPath(ServerCatalog.DefaultPath);
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-iso-skip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clientDir);
        using var http = new HttpClient(new NotFoundStubHandler());

        try
        {
            var seeded = new SavedServerEntry
            {
                ServerId = "srv-seeded-iso",
                Name = "Seeded Isolated Server",
                Host = "seeded-iso.test.invalid",
                Port = 44406,
                WebsiteUrl = "https://seeded-iso.test.invalid",
            };
            ServerCatalog.Save(new[] { seeded });

            using (var loadedForm = new MainForm(null, http, clientDir))
            {
                Assert.That(loadedForm.DisplayedServers.Select(s => s.ServerId), Is.EqualTo(new[] { "srv-seeded-iso" }));
            }

            File.Delete(isolatedCatalogPath);

            using (var skipForm = new MainForm(null, http, clientDir)
            {
                HubLatestUrl = null,
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
            })
            {
                var join = new JoinRequest("skip.test.invalid", 44406, "Skipped Join", "s6", "https://skip.test.invalid", "srv-skip");
                skipForm.ReceiveExternalJoinRequest(join);
                var entry = skipForm.SelectedServer!;
                Assert.That(skipForm.ApplyEditServer(entry, "Skipped Edit", "https://skip-edit.test.invalid"), Is.True);
                Assert.That(skipForm.RemoveSavedServer(entry), Is.True);
                Assert.That(File.Exists(isolatedCatalogPath), Is.False, "SkipCatalogSaveForTests must suppress catalog writes.");
            }
        }
        finally
        {
            if (File.Exists(isolatedCatalogPath))
            {
                File.Delete(isolatedCatalogPath);
            }

            if (Directory.Exists(clientDir))
            {
                Directory.Delete(clientDir, recursive: true);
            }
        }

        AssertRealFileUnchanged(realCatalogPath, realExistedBefore, realBytesBefore, realLastWriteUtcBefore);
    }

    [Test]
    public void LauncherPaths_SettingsAndCredentials_NeverTouchRealUserDirectory()
    {
        var realDir = Path.GetFullPath(ServerCatalog.GetRealUserDataDirectory());
        var realSettingsPath = Path.Combine(realDir, "launcher-settings.json");
        var realCredsPath = Path.Combine(realDir, "creds.json");
        var settingsExisted = File.Exists(realSettingsPath);
        var settingsBytes = settingsExisted ? File.ReadAllBytes(realSettingsPath) : null;
        var settingsWrite = settingsExisted ? File.GetLastWriteTimeUtc(realSettingsPath) : (DateTime?)null;
        var credsExisted = File.Exists(realCredsPath);
        var credsBytes = credsExisted ? File.ReadAllBytes(realCredsPath) : null;
        var credsWrite = credsExisted ? File.GetLastWriteTimeUtc(realCredsPath) : (DateTime?)null;

        var isolatedRoot = Path.GetFullPath(TestUserDataIsolationFixture.ActiveIsolatedDirectory);
        var resolvedUserDir = Path.GetFullPath(LauncherPaths.UserDataDirectory);
        Assert.That(resolvedUserDir, Is.EqualTo(isolatedRoot));
        Assert.That(Path.GetFullPath(LauncherPaths.LauncherSettingsPath).StartsWith(isolatedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), Is.True);
        Assert.That(Path.GetFullPath(LauncherPaths.CredentialsPath).StartsWith(isolatedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), Is.True);

        Core.ClientSettings.Save(new Core.ClientSettings { Language = "vi" }, LauncherPaths.LauncherSettingsPath);
        Assert.That(Core.ClientSettings.Load(LauncherPaths.LauncherSettingsPath).Language, Is.EqualTo("vi"));

        AssertRealFileUnchanged(realSettingsPath, settingsExisted, settingsBytes, settingsWrite);
        AssertRealFileUnchanged(realCredsPath, credsExisted, credsBytes, credsWrite);
    }

    private static void AssertRealFileUnchanged(
        string realCatalogPath,
        bool existedBefore,
        byte[]? bytesBefore,
        DateTime? lastWriteUtcBefore)
    {
        var existedAfter = File.Exists(realCatalogPath);
        Assert.That(existedAfter, Is.EqualTo(existedBefore), $"Real catalog '{realCatalogPath}' existence changed.");
        if (existedBefore)
        {
            Assert.That(File.ReadAllBytes(realCatalogPath), Is.EqualTo(bytesBefore), $"Real catalog '{realCatalogPath}' contents changed.");
            Assert.That(File.GetLastWriteTimeUtc(realCatalogPath), Is.EqualTo(lastWriteUtcBefore), $"Real catalog '{realCatalogPath}' timestamp changed.");
        }
    }

    private sealed class NotFoundStubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
