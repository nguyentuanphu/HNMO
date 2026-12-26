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
