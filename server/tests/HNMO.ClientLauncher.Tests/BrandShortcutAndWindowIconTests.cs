// <copyright file="BrandShortcutAndWindowIconTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Threading;
using NUnit.Framework;

/// <summary>
/// Tests for N78 Step 1: host brand window icon and opt-in Desktop shortcut creation.
/// </summary>
[TestFixture]
public sealed class BrandShortcutAndWindowIconTests
{
    /// <summary>Verifies shortcut filename sanitization mirrors BrandShortcutHelper rules.</summary>
    [Test]
    public void SanitizeShortcutFileName_StripsInvalidCharsAndAppendsLnk()
    {
        Assert.That(BrandShortcutService.SanitizeShortcutFileName("My:Host*MU?/Server<>|"), Is.EqualTo("MyHostMUServer.lnk"));
        Assert.That(BrandShortcutService.SanitizeShortcutFileName("  ...  "), Is.EqualTo("HNMO.lnk"));
        Assert.That(BrandShortcutService.SanitizeShortcutFileName(null), Is.EqualTo("HNMO.lnk"));
        Assert.That(BrandShortcutService.SanitizeShortcutFileName("Dragon MU.LNK"), Is.EqualTo("Dragon MU.LNK"));
    }

    /// <summary>Verifies ICO header validation rejects malformed or truncated payloads.</summary>
    [Test]
    public void ValidateIcoHeader_ValidatesIconDir()
    {
        Assert.That(BrandShortcutService.ValidateIcoHeader(ReadOnlySpan<byte>.Empty), Is.False);
        Assert.That(BrandShortcutService.ValidateIcoHeader([0, 0, 2, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), Is.False);
        Assert.That(BrandShortcutService.ValidateIcoHeader([0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), Is.False);
        Assert.That(BrandShortcutService.ValidateIcoHeader([0, 0, 1, 0, 1, 0, 0, 0, 0, 0]), Is.False);
    }

    /// <summary>Verifies PNG-in-ICO encoding produces a valid ICO file on disk.</summary>
    [Test]
    public void TryWriteBitmapAsIco_ProducesValidIcoFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-n78-ico-" + Guid.NewGuid().ToString("N"));
        try
        {
            var icoPath = Path.Combine(tempDir, "host.ico");
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Crimson);
            }

            Assert.That(BrandShortcutService.TryWriteBitmapAsIco(bmp, icoPath), Is.True);
            var bytes = File.ReadAllBytes(icoPath);
            Assert.That(BrandShortcutService.ValidateIcoHeader(bytes), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies shortcut plan uses brand ICO when valid and falls back to exe icon 0 otherwise.</summary>
    [Test]
    public void BuildDesktopShortcutPlan_SetsIconFallbackAndNeverModifiesExe()
    {
        var plan = BrandShortcutService.BuildDesktopShortcutPlan(
            "Host: Alpha",
            AtRoot("Games", "HNMO", "HNMO.exe"),
            AtRoot("Users", "Test", "Desktop"),
            AtRoot("Users", "Test", "AppData", "Local", "HNMO", "brand-icons", "alpha.ico"),
            "--relaunch-server alpha",
            "Host Alpha");

        Assert.That(plan, Is.Not.Null);
        Assert.That(plan!.ModifiesTargetExecutable, Is.False);
        Assert.That(plan.LnkFilePath, Is.EqualTo(AtRoot("Users", "Test", "Desktop", "Host Alpha.lnk")));
        Assert.That(plan.TargetExePath, Is.EqualTo(AtRoot("Games", "HNMO", "HNMO.exe")));
        Assert.That(plan.WorkingDirectory, Is.EqualTo(AtRoot("Games", "HNMO")));
        Assert.That(plan.Arguments, Is.EqualTo("--relaunch-server alpha"));
        Assert.That(plan.IconPath, Is.EqualTo(AtRoot("Users", "Test", "AppData", "Local", "HNMO", "brand-icons", "alpha.ico")));

        var fallback = BrandShortcutService.BuildDesktopShortcutPlan(
            "Host Beta",
            AtRoot("Games", "HNMO", "HNMO.exe"),
            AtRoot("Users", "Test", "Desktop"),
            AtRoot("Temp", "logo.png"),
            "--relaunch-server beta");

        Assert.That(fallback, Is.Not.Null);
        Assert.That(fallback!.IconPath, Is.EqualTo(AtRoot("Games", "HNMO", "HNMO.exe")));
        Assert.That(fallback.IconIndex, Is.EqualTo(0));
        Assert.That(BrandShortcutService.BuildDesktopShortcutPlan("X", "", AtRoot("Desktop"), null, null), Is.Null);
    }

    /// <summary>Verifies launch arguments select the host server and optional season.</summary>
    [Test]
    public void BuildServerLaunchArguments_IncludesServerKeyAndSeason()
    {
        var server = new SavedServerEntry
        {
            ServerId = "host alpha",
            Host = "play.alpha.example",
            Port = 44406,
            SelectedSeason = "s9",
        };

        var args = BrandShortcutService.BuildServerLaunchArguments(server);
        Assert.That(args, Does.Contain("--relaunch-server"));
        Assert.That(args, Does.Contain(server.Key));
        Assert.That(args, Does.EndWith("--relaunch-season s9"));
    }

    /// <summary>Verifies MainForm switches its window icon to a cached host logo, reverts without one, and leaves shortcut unchecked by default.</summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void MainForm_AppliesBrandWindowIconAndOptInShortcutStartsUnchecked()
    {
        using var logoLoader = new ServerLogoLoader();
        const string logoUrl = "https://host-alpha.example/logo.png";
        var logoBmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(logoBmp))
        {
            g.Clear(Color.RoyalBlue);
        }

        logoLoader.StoreInCache(logoUrl, logoBmp);

        using var form = new MainForm(null, logoLoader);
        Assert.That(form.DesktopShortcutCheckBoxForTests.Checked, Is.False);
        Assert.That(form.DesktopShortcutCheckBoxForTests.Text, Is.EqualTo("Put a shortcut on the desktop"));

        var brandedServer = new SavedServerEntry
        {
            ServerId = "alpha",
            Name = "Host Alpha",
            LogoUrl = logoUrl,
            Host = "play.alpha.example",
            Port = 44406,
        };
        form.ApplyHostServerBrandForTests(brandedServer);
        Assert.That(form.HasBrandWindowIconForTests, Is.True);

        var plainServer = new SavedServerEntry
        {
            ServerId = "beta",
            Name = "Host Beta",
            Host = "play.beta.example",
            Port = 44406,
        };
        form.ApplyHostServerBrandForTests(plainServer);
        Assert.That(form.HasBrandWindowIconForTests, Is.False);
    }

    /// <summary>Verifies IPC select message round-trips server key and optional season cleanly.</summary>
    [Test]
    public void SelectServerIpcMessage_RoundTrips()
    {
        var line = BrandShortcutService.FormatSelectServerIpcMessage("host alpha", "s9");
        Assert.That(BrandShortcutService.TryParseSelectServerIpcMessage(line, out var key, out var season), Is.True);
        Assert.That(key, Is.EqualTo("host alpha"));
        Assert.That(season, Is.EqualTo("s9"));

        var noSeason = BrandShortcutService.FormatSelectServerIpcMessage("beta", null);
        Assert.That(BrandShortcutService.TryParseSelectServerIpcMessage(noSeason, out key, out season), Is.True);
        Assert.That(key, Is.EqualTo("beta"));
        Assert.That(season, Is.Null);

        Assert.That(BrandShortcutService.TryParseSelectServerIpcMessage("hnmo://join?host=a", out _, out _), Is.False);
        Assert.That(BrandShortcutService.TryParseSelectServerIpcMessage("select:!!!invalid!!!|", out _, out _), Is.False);
    }

    /// <summary>Verifies two servers with the same display name get distinct shortcut paths and removing one never deletes the other.</summary>
    [Test]
    public void ResolveUniqueShortcutPath_AndRemove_PreserveOtherServerShortcut()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-n78-uniq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var primary = Path.Combine(tempDir, "Dragon MU.lnk");
            File.WriteAllText(primary, "stub");
            string? Reader(string path) => path == primary
                ? "--relaunch-server \"server-one\""
                : "--relaunch-server server-two";

            // Same server reuses primary path.
            Assert.That(
                BrandShortcutService.ResolveUniqueShortcutPath("Dragon MU", tempDir, "server-one", Reader),
                Is.EqualTo(primary));

            // Different server with identical display name gets a tagged path instead of overwriting.
            var secondPath = BrandShortcutService.ResolveUniqueShortcutPath("Dragon MU", tempDir, "server-two", Reader);
            Assert.That(secondPath, Is.Not.EqualTo(primary));
            Assert.That(secondPath, Does.Contain($"({BrandShortcutService.BuildShortServerTag("server-two")}).lnk"));

            File.WriteAllText(secondPath, "stub2");

            // Removing server-two leaves server-one untouched.
            Assert.That(BrandShortcutService.RemoveDesktopShortcut("Dragon MU", tempDir, "server-two", Reader), Is.True);
            Assert.That(File.Exists(secondPath), Is.False);
            Assert.That(File.Exists(primary), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static string AtRoot(params string[] parts) => Path.Combine([Path.GetPathRoot(Path.GetTempPath())!, .. parts]);
}
