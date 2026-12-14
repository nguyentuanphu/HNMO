// <copyright file="C4LauncherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;

/// <summary>
/// Unit tests for C4 launcher features (hnmo://join, DPAPI Remember me, LAN discovery, pak repair, problem report).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class C4LauncherTests
{
    [Test]
    public void TryParseJoinUri_SupportsLocalhostLanAndTailscaleAndRejectsInvalid()
    {
        Assert.That(
            UriSchemeRegistrar.TryParseJoinUri(
                "hnmo://join?host=100.64.12.34&port=44506&name=HNMO%20S9&season=s9&url=https://s9.ts.net&serverId=abc123",
                out var req),
            Is.True);
        Assert.That(req, Is.Not.Null);
        Assert.That(req!.Host, Is.EqualTo("100.64.12.34"));
        Assert.That(req.Port, Is.EqualTo(44506));
        Assert.That(req.Name, Is.EqualTo("HNMO S9"));
        Assert.That(req.Season, Is.EqualTo("s9"));
        Assert.That(req.WebsiteUrl, Is.EqualTo("https://s9.ts.net"));
        Assert.That(req.ServerId, Is.EqualTo("abc123"));

        Assert.That(UriSchemeRegistrar.TryParseJoinUri("https://example.com", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?port=44406", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=localhost&port=99999", out _), Is.False);
    }

    [Test]
    public void DpapiCredentialStore_EncryptsOnDiskAndRoundTrips()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_dpapi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var credsPath = Path.Combine(tmpDir, "creds.json");
            var store = new DpapiCredentialStore(credsPath);
            store.Save("srv1", "player1", "SecretPass!123");

            var rawDisk = File.ReadAllText(credsPath, Encoding.UTF8);
            Assert.That(rawDisk, Does.Not.Contain("SecretPass!123"));

            Assert.That(store.TryLoad("srv1", out var user, out var pass), Is.True);
            Assert.That(user, Is.EqualTo("player1"));
            Assert.That(pass, Is.EqualTo("SecretPass!123"));

            store.Clear("srv1");
            Assert.That(store.TryLoad("srv1", out _, out _), Is.False);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void LanServerDiscovery_TryParseBeacon_ParsesValidAndRejectsInvalid()
    {
        var json = "{\"serverId\":\"s1\",\"name\":\"LAN Realm\",\"connectPort\":44406,\"webPort\":8080,\"status\":\"online\",\"playersOnline\":5,\"version\":\"1.0.7\"}";
        Assert.That(LanServerDiscovery.TryParseBeacon(json, "192.168.1.42", out var entry), Is.True);
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.Host, Is.EqualTo("192.168.1.42"));
        Assert.That(entry.WebsiteUrl, Is.EqualTo("http://192.168.1.42:8080"));
        Assert.That(entry.IsLanDiscovered, Is.True);

        Assert.That(LanServerDiscovery.TryParseBeacon("{\"foo\":1}", "192.168.1.42", out _), Is.False);
    }

    [Test]
    public void PakRepairAndUpdater_VerifiesValidAndDetectsTamperedPak()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_pak_repair_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tmpDir, "game"));
        Directory.CreateDirectory(Path.Combine(tmpDir, "Data"));
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "exe");
            var pakPath = Path.Combine(tmpDir, "Data", "hnmo.pak");
            File.WriteAllText(pakPath, "HNMOPAK1-DATA");
            var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(pakPath))).ToLowerInvariant();
            File.WriteAllText(
                Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"),
                $"{{\"pakSha256\":\"{sha}\"}}");

            var ok = PakRepairAndUpdater.VerifyLocalFiles(tmpDir);
            Assert.That(ok.IsValid, Is.True);

            // Tamper with hnmo.pak -> must fail
            File.WriteAllText(pakPath, "TAMPERED");
            var bad = PakRepairAndUpdater.VerifyLocalFiles(tmpDir);
            Assert.That(bad.IsValid, Is.False);
            Assert.That(bad.MissingOrCorruptFiles, Does.Contain(Path.Combine("Data", "hnmo.pak")));

            Assert.That(PakRepairAndUpdater.NeedsUpdateForServer("1.0.7", "1.0.8"), Is.True);
            Assert.That(PakRepairAndUpdater.FormatUpdatePrompt("1.0.8", "en"), Is.EqualTo("This server runs 1.0.8. Update and play"));
            Assert.That(PakRepairAndUpdater.FormatUpdatePrompt("1.0.8", "vi"), Does.Contain("1.0.8"));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_CreatesZipWithLogsAndPcInfo()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, "HNMO-error.log"), "sample log line");
            File.WriteAllText(Path.Combine(tmpDir, "version.txt"), "1.0.7");
            var zipPath = Path.Combine(tmpDir, "out.zip");

            ProblemReporter.CreateReportZip(tmpDir, zipPath);
            Assert.That(File.Exists(zipPath), Is.True);

            using var archive = ZipFile.OpenRead(zipPath);
            Assert.That(archive.GetEntry("HNMO-error.log"), Is.Not.Null);
            Assert.That(archive.GetEntry("version.txt"), Is.Not.Null);
            Assert.That(archive.GetEntry("pc-info.txt"), Is.Not.Null);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }
}
