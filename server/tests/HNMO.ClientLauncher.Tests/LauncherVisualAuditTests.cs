// <copyright file="LauncherVisualAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Windows.Forms;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>
/// Verifies Server Launcher and Player Launcher visual contrast, focus visibility, and label sizing at 100% and 150% scale in EN and VI.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(System.Threading.ApartmentState.STA)]
[NonParallelizable]
public sealed class LauncherVisualAuditTests
{
    /// <summary>Primary button focus ring must contrast with its light mint background.</summary>
    [Test]
    public void HostWindowForm_PrimaryButtonFocusRing_HasVisibleContrast()
    {
        using var server = CreateHostWindowForm("en", out var tempDir);
        try
        {
            var adminBtn = FindFirstButton(server);
            Assert.That(adminBtn, Is.Not.Null);
            adminBtn!.Focus();
            Application.DoEvents();

            using var bmp = new Bitmap(adminBtn.Width, adminBtn.Height);
            adminBtn.DrawToBitmap(bmp, new Rectangle(0, 0, adminBtn.Width, adminBtn.Height));

            // Ring is drawn at Rectangle.Inflate(ClientRectangle, -2, -2) => pixel (2, Height/2).
            var ringPixel = bmp.GetPixel(2, adminBtn.Height / 2);
            var centerBg = adminBtn.BackColor;
            var diff = Math.Abs(ringPixel.R - centerBg.R) + Math.Abs(ringPixel.G - centerBg.G) + Math.Abs(ringPixel.B - centerBg.B);
            Assert.That(diff, Is.GreaterThan(150), $"Focus ring color {ringPixel} too close to button background {centerBg}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>SwitchRow titles in HostWindowForm must not clip at 100% or 150% in EN or VI.</summary>
    [TestCase("en", 100)]
    [TestCase("en", 150)]
    [TestCase("vi", 100)]
    [TestCase("vi", 150)]
    public void HostWindowForm_SwitchRowTitles_FitWithoutClipping(string lang, int pct)
    {
        using var server = CreateHostWindowForm(lang, out var tempDir);
        try
        {
            if (pct == 150)
            {
                server.Scale(new SizeF(1.5f, 1.5f));
            }

            server.PerformLayout();
            var checkedTitles = new List<string>();
            AssertSwitchLabelsFit(server, checkedTitles);
            Assert.That(checkedTitles, Is.Not.Empty);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Transparent CheckBox inside a dark panel must inherit the dark parent background for its focus ring.</summary>
    [Test]
    public void HostWindowForm_TransparentCheckBoxFocusRing_UsesParentBackground()
    {
        using var server = CreateHostWindowForm("en", out var tempDir);
        try
        {
            var box = FindFirstCheckBox(server);
            Assert.That(box, Is.Not.Null);
            for (Control? p = box; p is not null && p != server; p = p.Parent)
            {
                p.Visible = true;
            }

            box!.BackColor = Color.Transparent;
            box.Focus();
            Application.DoEvents();

            using var bmp = new Bitmap(box.Width, box.Height);
            box.DrawToBitmap(bmp, new Rectangle(0, 0, box.Width, box.Height));

            var ringPixel = bmp.GetPixel(2, box.Height / 2);
            // GreenAccent is light mint (G > 180), whereas PrimaryBtnFore is dark (G < 40).
            Assert.That(ringPixel.G, Is.GreaterThan(150), $"Expected light green focus ring on dark parent, got {ringPixel}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static CheckBox? FindFirstCheckBox(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is CheckBox box && box.Enabled)
            {
                return box;
            }

            if (c.HasChildren && FindFirstCheckBox(c) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Button? FindFirstButton(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Button btn && btn.Visible && btn.Enabled)
            {
                return btn;
            }

            if (c.HasChildren && FindFirstButton(c) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void AssertSwitchLabelsFit(Control root, List<string> checkedTitles)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Label lbl && (lbl.Text.Contains("Maintenance", StringComparison.Ordinal)
                || lbl.Text.Contains("Weekend", StringComparison.Ordinal)
                || lbl.Text.Contains("bảo trì", StringComparison.Ordinal)
                || lbl.Text.Contains("cuối tuần", StringComparison.Ordinal)))
            {
                var measured = TextRenderer.MeasureText(lbl.Text, lbl.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine);
                Assert.That(lbl.ClientSize.Width, Is.GreaterThanOrEqualTo(measured.Width), $"Label '{lbl.Text}' clipped: clientW={lbl.ClientSize.Width} < measuredW={measured.Width}");
                checkedTitles.Add(lbl.Text);
            }

            if (c.HasChildren)
            {
                AssertSwitchLabelsFit(c, checkedTitles);
            }
        }
    }

    private static HostWindowForm CreateHostWindowForm(string language, out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), "hnmo-tray-vis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var tray = (TrayAppContext)RuntimeHelpers.GetUninitializedObject(typeof(TrayAppContext));
        typeof(TrayAppContext).GetField("_rootDir", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tray, tempDir);
        typeof(TrayAppContext).GetField("<Settings>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(tray, new TraySettings { Language = language });

        var form = new HostWindowForm(tray);
        form.CreateControl();
        form.ShowInTaskbar = false;
        form.Location = new Point(-2000, -2000);
        form.Show();
        return form;
    }
}
#pragma warning restore CA1416
