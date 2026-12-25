// <copyright file="BrandAndCreditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Windows.Forms;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>
/// Failing-first tests verifying shared host branding, preserved realm labels (Season 6.3 / Season 9 / Arena / 0.97d),
/// and permanent unhideable <c>Powered by HNMO, developed by HenryN</c> credit + developer disclaimer on both
/// <see cref="MainForm"/> (Desktop Launcher) and <see cref="HostWindowForm"/> (Host Control Window).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(System.Threading.ApartmentState.STA)]
[NonParallelizable]
public sealed class BrandAndCreditTests
{
    private static readonly string[] ExpectedRealms = ["Season 6.3", "Season 9", "Arena", "0.97d"];

    /// <summary>Launcher shows selected server brand, preserves realm names, and keeps EN/VI credit + disclaimer visible.</summary>
    [Test]
    public void MainForm_DisplaysHostBrandAndPermanentUnhideableCreditAndDisclaimer()
    {
        using var form = new MainForm();
        form.CreateControl();
        form.ShowInTaskbar = false;
        form.Location = new Point(-2000, -2000);
        form.Show();
        var server = new SavedServerEntry
        {
            ServerId = "dragon-mu",
            Name = "Dragon MU",
            Host = "play.dragonmu.example",
            Port = 44406,
            Status = "online",
            Seasons =
            [
                new ServerSeasonOption { Id = "s6", Name = "Season 6.3", Port = 44406, Online = true },
                new ServerSeasonOption { Id = "s9", Name = "Season 9", Port = 44506, Online = true },
                new ServerSeasonOption { Id = "arena", Name = "Arena", Port = 44606, Online = true },
                new ServerSeasonOption { Id = "classic", Name = "Classic 0.97d", Port = 44706, Online = true },
            ],
        };

        form.ApplyHostServerBrandForTests(server);

        Assert.That(form.Text, Does.Contain("Dragon MU"));
        Assert.That(form.IsCreditFooterVisible, Is.True);
        Assert.That(form.CreditFooterText, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(form.CreditFooterText, Does.Contain("HNMO Developments only develops the software"));

        var realmTexts = form.RealmChipTextsForTests;
        foreach (var expected in ExpectedRealms)
        {
            Assert.That(realmTexts, Has.Some.Contains(expected), expected);
        }

        form.SetLanguage("vi");
        Assert.That(form.IsCreditFooterVisible, Is.True);
        Assert.That(form.CreditFooterText, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(form.CreditFooterText, Does.Contain("HNMO Developments chỉ phát triển phần mềm"));
    }

    /// <summary>Host Window displays unified host name from summary and keeps EN/VI credit + disclaimer permanently visible.</summary>
    [Test]
    public void HostWindowForm_DisplaysHostBrandAndPermanentUnhideableCreditAndDisclaimer()
    {
        using var formEn = CreateHostWindowForm("en", out var tempEn);
        using var formVi = CreateHostWindowForm("vi", out var tempVi);
        try
        {
            using var doc = JsonDocument.Parse(
                """
                {
                  "gameName": "Dragon MU",
                  "version": "1.0.8",
                  "database": true,
                  "webGame": true,
                  "realmStatuses": [
                    { "season": "s6", "name": "Season 6.3", "state": "ready" },
                    { "season": "s9", "name": "Season 9", "state": "ready" },
                    { "season": "arena", "name": "Arena", "state": "off" }
                  ],
                  "snapshots": [],
                  "addresses": { "lanUrl": "http://127.0.0.1:8080/" }
                }
                """);
            formEn.ApplySummary(doc.RootElement);
            formVi.ApplySummary(doc.RootElement);

            Assert.That(formEn.Text, Does.Contain("Dragon MU"));
            var title = typeof(HostWindowForm).GetField("_serverTitleLabel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(formEn) as Label;
            Assert.That(title?.Text, Is.EqualTo("Dragon MU"));

            Assert.That(formEn.IsCreditFooterVisible, Is.True);
            Assert.That(formEn.CreditFooterText, Does.Contain("Powered by HNMO, developed by HenryN"));
            Assert.That(formEn.CreditFooterText, Does.Contain("HNMO Developments only develops the software"));

            Assert.That(formVi.IsCreditFooterVisible, Is.True);
            Assert.That(formVi.CreditFooterText, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
            Assert.That(formVi.CreditFooterText, Does.Contain("HNMO Developments chỉ phát triển phần mềm"));
        }
        finally
        {
            if (Directory.Exists(tempEn))
            {
                Directory.Delete(tempEn, recursive: true);
            }

            if (Directory.Exists(tempVi))
            {
                Directory.Delete(tempVi, recursive: true);
            }
        }
    }

    private static HostWindowForm CreateHostWindowForm(string language, out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), "hnmo-tray-brand-" + Guid.NewGuid().ToString("N"));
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
