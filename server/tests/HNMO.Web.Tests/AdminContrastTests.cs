// <copyright file="AdminContrastTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

/// <summary>Verifies WCAG 2.1 contrast ratios across Admin Panel (light/dark), Server Launcher, and Player Launcher palettes.</summary>
[TestFixture]
public class AdminContrastTests
{
    [Test]
    public void AdminThemeCss_LightAndDark_MeetContrastRequirements()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var css = File.ReadAllText(Path.Combine(serverRoot, "src", "Web", "Shared", "wwwroot", "css", "theme.css"));

        var light = ParseThemeVars(css, @":root,\s*\[data-bs-theme=light\]\s*\{([^}]+)\}");
        Assert.That(Ratio(light["--hn-text"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(light["--hn-text-muted"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(light["--hn-text-faint"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(light["--hn-brand"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(light["--hn-border"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(3.0));
        Assert.That(Ratio(light["--hn-border-strong"], light["--hn-surface"]), Is.GreaterThanOrEqualTo(3.0));

        var dark = ParseThemeVars(css, @"\[data-bs-theme=dark\]\s*\{([^}]+)\}");
        Assert.That(Ratio(dark["--hn-text"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(dark["--hn-text-muted"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(dark["--hn-text-faint"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(dark["--hn-brand"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(dark["--hn-border"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(3.0));
        Assert.That(Ratio(dark["--hn-border-strong"], dark["--hn-surface"]), Is.GreaterThanOrEqualTo(3.0));
    }

    [Test]
    public void PlayerLauncherDefaultPalette_BordersAndText_MeetContrastRequirements()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var src = File.ReadAllText(Path.Combine(serverRoot, "src", "ClientLauncher.Core", "LauncherBrandPalette.cs"));

        var bgCard = ParseBrandRgb(src, "DefaultBgCard");
        var bgInner = ParseBrandRgb(src, "DefaultBgInner");
        var borderMuted = ParseBrandRgb(src, "DefaultBorderMuted");
        var textPrimary = ParseBrandRgb(src, "DefaultTextPrimary");
        var textMuted = ParseBrandRgb(src, "DefaultTextMuted");

        Assert.That(Ratio(textPrimary, bgCard), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(textMuted, bgCard), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(textMuted, bgInner), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(Ratio(borderMuted, bgCard), Is.GreaterThanOrEqualTo(3.0));
        Assert.That(Ratio(borderMuted, bgInner), Is.GreaterThanOrEqualTo(3.0));
    }

    [Test]
    public void ServerLauncherPalettes_BordersAndText_MeetContrastRequirements()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", "..", ".."));
        var ui = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "hostwindow", "Ui.cs"));
        var buttonBorder = Regex.Match(ui, @"ButtonBorder\s*=\s*Brush\.Parse\(""(#[^""]+)""\)").Groups[1].Value;
        var line = Regex.Match(ui, @"Line\s*=\s*Brush\.Parse\(""(#[^""]+)""\)").Groups[1].Value;
        var card = Regex.Match(ui, @"Card\s*=\s*Brush\.Parse\(""(#[^""]+)""\)").Groups[1].Value;
        var buttonBack = Regex.Match(ui, @"ButtonBack\s*=\s*Brush\.Parse\(""(#[^""]+)""\)").Groups[1].Value;

        Assert.That(Ratio(buttonBorder, buttonBack), Is.GreaterThanOrEqualTo(3.0));
        Assert.That(Ratio(buttonBorder, card), Is.GreaterThanOrEqualTo(3.0));
        Assert.That(Ratio(line, card), Is.GreaterThanOrEqualTo(3.0));
    }

    private static (int R, int G, int B) ParseBrandRgb(string src, string name)
    {
        var m = Regex.Match(src, $@"{name}\s*=\s*new\(0x([0-9a-fA-F]{{2}}),\s*0x([0-9a-fA-F]{{2}}),\s*0x([0-9a-fA-F]{{2}})\)");
        return (Convert.ToInt32(m.Groups[1].Value, 16), Convert.ToInt32(m.Groups[2].Value, 16), Convert.ToInt32(m.Groups[3].Value, 16));
    }

    private static Dictionary<string, string> ParseThemeVars(string css, string pattern)
    {
        var block = Regex.Match(css, pattern).Groups[1].Value;
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(block, @"(--hn-[a-z-]+)\s*:\s*(#[0-9a-fA-F]{6})"))
        {
            dict[m.Groups[1].Value] = m.Groups[2].Value;
        }

        return dict;
    }

    private static double Ratio(string hexA, string hexB) => Ratio(ParseHex(hexA), ParseHex(hexB));

    private static (int R, int G, int B) ParseHex(string hex)
    {
        var n = Convert.ToInt32(hex.TrimStart('#'), 16);
        return ((n >> 16) & 255, (n >> 8) & 255, n & 255);
    }

    private static double Ratio((int R, int G, int B) a, (int R, int G, int B) b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double Luminance((int R, int G, int B) c)
    {
        static double Channel(int v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
