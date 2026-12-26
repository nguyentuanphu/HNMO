// <copyright file="LauncherBrandPaletteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
extern alias launcherCore;

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.Runtime.Versioning;
using NUnit.Framework;
using BrandRgb = launcherCore::HNMO.ClientLauncher.Core.BrandRgb;
using LauncherBrandPalette = launcherCore::HNMO.ClientLauncher.Core.LauncherBrandPalette;

/// <summary>
/// Verifies shared <see cref="LauncherBrandPalette"/> resolution, WCAG 4.5:1 text contrast enforcement,
/// per-color HNMO fallback, and live theme switching across servers in <see cref="MainForm"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(System.Threading.ApartmentState.STA)]
[NonParallelizable]
public sealed class LauncherBrandPaletteTests
{
    /// <summary>No brand sent falls back to the green HNMO palette and keeps credit visible.</summary>
    [Test]
    public void NoBrand_UsesDefaultHnmoPalette()
    {
        var palette = LauncherBrandPalette.FromBrand(null, null, null, null);
        Assert.That(palette, Is.SameAs(LauncherBrandPalette.Default));

        using var form = CreateOffscreenForm();
        var server = MakeServer("plain", "Plain Server", status: "online");
        form.ApplyHostServerBrandForTests(server);

        Assert.That(form.ActiveBrandPalette, Is.SameAs(LauncherBrandPalette.Default));
        Assert.That(form.BackColor, Is.EqualTo(Color.FromArgb(17, 22, 19)));
        Assert.That(form.IsCreditFooterVisible, Is.True);
    }

    /// <summary>A missing or invalid color falls back to the HNMO default for that color only.</summary>
    [Test]
    public void MissingOrInvalidColor_FallsBackPerColorOnly()
    {
        var palette = LauncherBrandPalette.FromBrand("#3B82F6", "not-a-hex", null, "#F8FAFC");

        Assert.That(palette.Accent, Is.EqualTo(new BrandRgb(0x3B, 0x82, 0xF6)));
        Assert.That(palette.BgWindow, Is.EqualTo(LauncherBrandPalette.Default.BgWindow));
        Assert.That(palette.BgCard, Is.EqualTo(LauncherBrandPalette.Default.BgCard));
        Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgCard), Is.GreaterThanOrEqualTo(4.5));
    }

    /// <summary>Light, dark, and bad-contrast brands all produce readable text (>= 4.5:1).</summary>
    [TestCase("#1E56A0", "#F3F6FA", "#FFFFFF", "#1A202C", TestName = "LightBrand_ReadableContrast")]
    [TestCase("#C084FC", "#12101A", "#1C1829", "#F3EFFA", TestName = "DarkBrand_ReadableContrast")]
    [TestCase("#FFEB3B", "#FFFFFF", "#F8FAFC", "#E2E8F0", TestName = "BadContrastLightBrand_CorrectedToReadable")]
    [TestCase("#1E293B", "#0F172A", "#111827", "#1F2937", TestName = "BadContrastDarkBrand_CorrectedToReadable")]
    public void BrandPalette_EnforcesMinimumContrast(string accent, string bg, string panel, string text)
    {
        var palette = LauncherBrandPalette.FromBrand(accent, bg, panel, text);

        Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextOnWindow, palette.BgWindow), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgCard), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgInner), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextMuted, palette.BgCard), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(LauncherBrandPalette.ContrastRatio(palette.AccentInk, palette.Accent), Is.GreaterThanOrEqualTo(4.5));
    }

    /// <summary>Every grey (#000000..#FFFFFF) and middle red/green/blue reaches >= 4.5:1 text contrast.</summary>
    [Test]
    public void AllGreysAndMiddleColors_MeetMinimumContrast()
    {
        for (var g = 0; g <= 255; g++)
        {
            var hex = $"#{g:X2}{g:X2}{g:X2}";
            var palette = LauncherBrandPalette.FromBrand(hex, hex, hex, hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextOnWindow, palette.BgWindow), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgCard), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgInner), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgButton), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextMuted, palette.BgCard), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.AccentInk, palette.Accent), Is.GreaterThanOrEqualTo(4.5), hex);
        }

        foreach (var hex in new[] { "#993333", "#B04040", "#339933", "#40A040", "#333399", "#4060C0", "#757575" })
        {
            var palette = LauncherBrandPalette.FromBrand(hex, hex, hex, hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextOnWindow, palette.BgWindow), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgCard), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgInner), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.TextPrimary, palette.BgButton), Is.GreaterThanOrEqualTo(4.5), hex);
            Assert.That(LauncherBrandPalette.ContrastRatio(palette.AccentInk, palette.Accent), Is.GreaterThanOrEqualTo(4.5), hex);
        }
    }

    /// <summary>Selecting different servers switches the launcher's active colors while keeping credit visible.</summary>
    [Test]
    public void SwitchingServers_UpdatesMainFormColors()
    {
        using var form = CreateOffscreenForm();
        var lightServer = MakeServer("light", "Light Realm", "#1E56A0", "#F3F6FA", "#FFFFFF", "#1A202C");
        var darkServer = MakeServer("dark", "Dark Realm", "#C084FC", "#12101A", "#1C1829", "#F3EFFA");

        form.SetServersForTest([lightServer, darkServer], selectedIndex: 0);
        Assert.That(form.BackColor, Is.EqualTo(Color.FromArgb(0xF3, 0xF6, 0xFA)));
        Assert.That(form.IsCreditFooterVisible, Is.True);

        form.SelectServer(darkServer, refreshDetails: false);
        Assert.That(form.BackColor, Is.EqualTo(Color.FromArgb(0x12, 0x10, 0x1A)));
        Assert.That(form.IsCreditFooterVisible, Is.True);

        if (System.Environment.GetEnvironmentVariable("HNMO_RENDER_BRAND_SHOTS") is { Length: > 0 } shotDir)
        {
            System.IO.Directory.CreateDirectory(shotDir);
            var hnmo = MakeServer("hnmo", "HNMO", status: "online");
            var cases = new (string File, SavedServerEntry Entry)[]
            {
                ("launcher-brand-hnmo-vi.png", hnmo),
                ("launcher-brand-light-vi.png", lightServer),
                ("launcher-brand-dark-vi.png", darkServer),
            };
            foreach (var (file, entry) in cases)
            {
                using var shotForm = CreateOffscreenForm();
                shotForm.SetLanguage("vi");
                shotForm.ApplyHostServerBrandForTests(entry);
                System.Windows.Forms.Application.DoEvents();
                using var bmp = new Bitmap(shotForm.Width, shotForm.Height);
                shotForm.DrawToBitmap(bmp, new Rectangle(0, 0, shotForm.Width, shotForm.Height));
                bmp.Save(System.IO.Path.Combine(shotDir, file), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }

    private static MainForm CreateOffscreenForm()
    {
        var form = new MainForm();
        form.CreateControl();
        form.ShowInTaskbar = false;
        form.Location = new Point(-2000, -2000);
        form.Show();
        return form;
    }

    private static SavedServerEntry MakeServer(
        string id,
        string name,
        string? accent = null,
        string? bg = null,
        string? panel = null,
        string? text = null,
        string status = "online")
        => new()
        {
            ServerId = id,
            Name = name,
            Host = $"{id}.example.com",
            Port = 44406,
            Status = status,
            AccentColor = accent,
            BackgroundColor = bg,
            PanelColor = panel,
            TextColor = text,
            Seasons =
            [
                new ServerSeasonOption { Id = "s6", Name = "Season 6.3", Badge = "S6.3", Port = 44406, Online = true },
                new ServerSeasonOption { Id = "classic", Name = "Classic 0.97d", Badge = "0.97d", Port = 44706, Online = true },
            ],
        };
}
