// <copyright file="PlayerLauncherWayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using HNMO.ClientLauncher;
using NUnit.Framework;

[TestFixture]
[Apartment(ApartmentState.STA)]
public sealed class PlayerLauncherWayTests
{
    [Test]
    public void DetailsMissingWithPingRecovery_MarksOnlineWithDetailsNoteAndDisablesWebButtons()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-way-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var http = new HttpClient();
            using var form = new MainForm(null, http, dir);
            var entry = new SavedServerEntry
            {
                Name = "Test Server",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "http://127.0.0.1:18080",
                Status = "offline",
            };

            MainForm.ApplyRefreshOutcome(entry, pingMs: 12, live: null, fetchedLive: false, preserveStatusWhenInfoUnavailable: false);
            Assert.That(entry.Status, Is.EqualTo("online"));
            Assert.That(entry.WebsiteUnreachable, Is.True);

            form.BindServerForTests(entry);
            var snap = form.WaySnapshotForTests;
            Assert.That(snap.MetaText, Does.Contain("Online").And.Contain("couldn't load server details"));
            Assert.That(snap.SignInEnabled, Is.False);
            Assert.That(snap.PlayInBrowserEnabled, Is.False);

            // When neither website nor ping answers, the mark clears and status returns to offline.
            MainForm.ApplyRefreshOutcome(entry, pingMs: null, live: null, fetchedLive: false, preserveStatusWhenInfoUnavailable: false);
            Assert.That(entry.Status, Is.EqualTo("offline"));
            Assert.That(entry.WebsiteUnreachable, Is.False);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>The button for phones appears only while the server told an address; the addresses aren't saved.</summary>
    [Test]
    public void ThePhoneButtonAppearsOnlyWithAnAddress()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-way-phone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var http = new HttpClient();
            using var form = new MainForm(null, http, dir);
            var entry = new SavedServerEntry { Name = "Test Server", Host = "play.example", WebsiteUrl = "http://play.example:8080", Status = "online" };
            form.BindServerForTests(entry);
            Assert.That(form.IsPhoneButtonShown, Is.False);

            using var info = System.Text.Json.JsonDocument.Parse("""
                { "phonePlay": [
                  { "kind": "home", "url": "http://10.0.0.5:8080/", "qrPng": "AQID" },
                  { "kind": "tailscale", "url": "http://100.64.0.9:8080/", "qrPng": "AQID" },
                  { "kind": "home", "url": "http://10.0.0.6:8080/", "qrPng": "AQID" },
                  { "kind": "other", "url": "http://10.0.0.5:8080/", "qrPng": "AQID" },
                  { "kind": "home", "url": "ftp://play.example/", "qrPng": "AQID" },
                  { "kind": "home", "url": "http://localhost:8080/", "qrPng": "AQID" },
                  { "kind": "home", "url": "http://10.0.0.5:8080/", "qrPng": "?" },
                  7 ] }
                """);
            var addresses = HNMO.ClientLauncher.Core.PhonePlayAddress.Read(info.RootElement);
            Assert.That(addresses.ConvertAll(a => (a.Kind, a.Url)), Is.EqualTo(new[] { ("home", "http://10.0.0.5:8080/"), ("tailscale", "http://100.64.0.9:8080/") }));

            ServerCatalog.ApplyLauncherInfo(entry, new SavedServerEntry { Name = "Test Server", Status = "online", PhonePlay = addresses });
            form.BindServerForTests(entry);
            Assert.That(form.IsPhoneButtonShown, Is.True);
            Assert.That(System.Text.Json.JsonSerializer.Serialize(entry), Does.Not.Contain("100.64.0.9"));
            using (var dialog = form.CreatePhoneDialog(entry))
            {
                Assert.That(dialog.Controls.Count, Is.EqualTo(1), "a picture which can't be read doesn't stop the window");
            }

            entry.Status = "offline";
            form.BindServerForTests(entry);
            Assert.That(form.IsPhoneButtonShown, Is.False);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void NoServerChosen_ShowsNeutralFirstStartState()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-way-none-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var http = new HttpClient();
            using var form = new MainForm(null, http, dir);
            form.BindServerForTests(null);
            var snap = form.WaySnapshotForTests;
            Assert.That(snap.OfflineHintVisible, Is.False);
            Assert.That(snap.SignInEnabled, Is.False);
            Assert.That(snap.PlayInBrowserEnabled, Is.False);
            Assert.That(snap.MetaText, Is.Empty);
            Assert.That(snap.DescriptionText, Does.Contain("server"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
