// <copyright file="ClientIntegrityAndAuthUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;

/// <summary>
/// Tests for integrity error formatting (#14), inline password-toggle placement (#15),
/// and hiding View all when a server has no news (D9).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public sealed class ClientIntegrityAndAuthUiTests
{
    /// <summary>
    /// Verifies that missing <c>Data/hnmo.pak.manifest.json.sig</c> names the file and states
    /// <c>unsigned test build</c> in both English and Vietnamese display messages.
    /// </summary>
    [Test]
    public async Task MissingPakSignature_NamesMissingFileAndStatesUnsignedTestBuildInEnAndViAsync()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_sig_msg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tmpDir, "Data"));
        try
        {
            var exePath = Path.Combine(tmpDir, GameExeLocator.DefaultFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(exePath)!);
            await File.WriteAllBytesAsync(exePath, new byte[] { 0x4D, 0x5A });
            await File.WriteAllBytesAsync(Path.Combine(tmpDir, "Data", "hnmo.pak"), new byte[] { 1, 2, 3, 4 });
            await File.WriteAllTextAsync(Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"), "{}");

            var verify = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, publicKeyPemOverride: null, requireSignatures: true);
            Assert.That(verify.IsValid, Is.False);
            Assert.That(verify.Message, Does.Contain("Data/hnmo.pak.manifest.json.sig"));
            Assert.That(verify.Message, Does.Contain("unsigned test build"));

            var enDisplay = PakRepairAndUpdater.FormatIntegrityFailureForDisplay(verify, "en");
            var viDisplay = PakRepairAndUpdater.FormatIntegrityFailureForDisplay(verify, "vi");
            Assert.That(enDisplay, Does.Contain("Data/hnmo.pak.manifest.json.sig"));
            Assert.That(enDisplay, Does.Contain("unsigned test build"));
            Assert.That(viDisplay, Does.Contain("Data/hnmo.pak.manifest.json.sig"));
            Assert.That(viDisplay, Does.Contain("unsigned test build"));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that "Use a password instead" is placed in the main launcher sign-in area
    /// and removed from the Support dialog.
    /// </summary>
    [Test]
    public void UsePasswordInstead_LivesInMainSignInAreaAndNotInSupportDialog()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SkipCatalogSaveForTests = true,
            SuppressMessageBoxesForTests = true,
        };
        form.Show();
        try
        {
            var playBoxTable = typeof(MainForm)
                .GetField("_playBoxTable", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(form) as TableLayoutPanel;
            var usePwdBtn = typeof(MainForm)
                .GetField("_usePasswordButton", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(form) as Button;

            Assert.That(playBoxTable, Is.Not.Null);
            Assert.That(usePwdBtn, Is.Not.Null);
            Assert.That(usePwdBtn!.Parent, Is.SameAs(playBoxTable));
            Assert.That(usePwdBtn.Text, Is.EqualTo(LauncherLocalization.Get("UsePasswordInstead", "en")));
            Assert.That(form.IsPasswordRowVisible, Is.False);

            usePwdBtn.PerformClick();
            Assert.That(form.IsPasswordRowVisible, Is.True);
            Assert.That(usePwdBtn.Text, Is.EqualTo(LauncherLocalization.Get("HidePasswordLogin", "en")));

            usePwdBtn.PerformClick();
            Assert.That(form.IsPasswordRowVisible, Is.False);
            Assert.That(usePwdBtn.Text, Is.EqualTo(LauncherLocalization.Get("UsePasswordInstead", "en")));

            using var supportDialog = form.CreateSupportDialog();
            var supportButtons = FindControls<Button>(supportDialog).Select(b => b.Text).ToArray();
            Assert.That(supportButtons, Has.None.Contains("Use a password instead"));
            Assert.That(supportButtons, Has.None.Contains("Dùng mật khẩu thay thế"));
            Assert.That(FindControls<TextBox>(supportDialog), Is.Empty);
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies that the "View all" news button is hidden when a server has no news
    /// and visible when at least one notice exists.
    /// </summary>
    [Test]
    public void ViewAllNewsButton_IsHiddenWhenServerHasNoNews_AndVisibleWhenNewsExists()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SkipCatalogSaveForTests = true,
            SuppressMessageBoxesForTests = true,
        };
        form.Show();
        try
        {
            var viewAllBtn = typeof(MainForm)
                .GetField("_viewAllNewsButton", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(form) as Button;
            Assert.That(viewAllBtn, Is.Not.Null);

            var emptyNewsServer = new SavedServerEntry
            {
                Name = "No News Server",
                Host = "127.0.0.1",
                Port = 49406,
                Status = "online",
                Notices = new List<ServerNoticeItem>(),
            };
            form.SetTestServers(new[] { emptyNewsServer });
            Assert.That(viewAllBtn!.Visible, Is.False);
            Assert.That(viewAllBtn.Enabled, Is.False);

            var withNewsServer = new SavedServerEntry
            {
                Name = "With News Server",
                Host = "127.0.0.1",
                Port = 49406,
                Status = "online",
                Notices = new List<ServerNoticeItem>
                {
                    new()
                    {
                        Kind = "Update",
                        KindVi = "Cập nhật",
                        Title = "Patch 1.0.8",
                        TitleVi = "Bản vá 1.0.8",
                        Summary = "Fixes applied.",
                        SummaryVi = "Đã sửa lỗi.",
                    },
                },
            };
            form.SetTestServers(new[] { withNewsServer });
            Assert.That(viewAllBtn.Visible, Is.True);
            Assert.That(viewAllBtn.Enabled, Is.True);
        }
        finally
        {
            form.Close();
        }
    }

    private static IEnumerable<TControl> FindControls<TControl>(Control root)
        where TControl : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is TControl typed)
            {
                yield return typed;
            }

            foreach (var nested in FindControls<TControl>(child))
            {
                yield return nested;
            }
        }
    }
}
