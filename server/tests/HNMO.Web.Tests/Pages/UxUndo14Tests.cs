// <copyright file="UxUndo14Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// UX-UNDO-14: Cross-page Undo/Restore consistency, audit-trail secret hygiene,
/// and concurrent-edit conflict protection tests across Undo-enabled AdminPanel pages.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo14Tests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Verifies that at least 45 AdminPanel pages wire Undo/Restore (<c>SaveBar DefaultsOf</c> or <c>SettingsTools</c>)
    /// and that <see cref="SettingsTools"/> renders consistent EN/VI Undo labels.
    /// </summary>
    [Test]
    public void UndoEnabledPagesCountExceedsFortyAndUsesConsistentEnViLabels()
    {
        var pagesDir = FindAdminPanelPagesDirectory();
        var razorFiles = Directory.GetFiles(pagesDir, "*.razor", SearchOption.TopDirectoryOnly);
        var undoEnabledPages = razorFiles.Where(file =>
        {
            var text = File.ReadAllText(file);
            return Regex.IsMatch(text, @"<SaveBar[^>]*DefaultsOf\s*=|<SettingsTools\b");
        }).ToList();

        Assert.That(undoEnabledPages.Count, Is.GreaterThanOrEqualTo(45));

        foreach (var (lang, expectedUndo, expectedYes) in new[]
        {
            ("en", "Undo the last save", "Yes, undo"),
            ("vi", "Hoàn tác lần lưu cuối", "Có, hoàn tác"),
        })
        {
            using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, QolPlugIn, QolConfiguration>(
                _ => new() { MiningCooldownSeconds = 20 },
                lang);
            var cut = page.Render<QolSettings>("#qol-wait");
            cut.Find("#qol-wait").Change("45");
            page.Save(cut, "#qol-save");

            var undoButton = cut.WaitForElement("#settings-undo", Timeout);
            Assert.That(undoButton.TextContent, Does.Contain(expectedUndo));
            undoButton.Click();
            var yesButton = cut.WaitForElement("#settings-tools-yes", Timeout);
            Assert.That(yesButton.TextContent.Trim(), Is.EqualTo(expectedYes));
        }
    }

    /// <summary>
    /// Verifies that saving and restoring a plug-in with webhook/secret fields records clean audit metadata
    /// with setting names only and zero raw secrets or passwords.
    /// </summary>
    [Test]
    public void RestoreAuditSummaryRecordsSettingNamesWithoutLeakingRawSecrets()
    {
        const string secretWebhook = WebhookSecretProtection.ProtectedPrefix + "top-secret-token";
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, EventAlertsPlugIn, EventAlertsConfiguration>(
            file =>
            {
                var (publicKey, privateKey) = EventAlertStore.Open(file).RegenerateVapidKeys();
                return new()
                {
                    FileName = file,
                    LeadTimeMinutes = 9,
                    VapidPublicKey = publicKey,
                    VapidPrivateKey = privateKey,
                    DiscordWebhookUrl = secretWebhook,
                };
            },
            "en");

        var cut = page.Render<EventAlerts>("#eaLead");
        cut.Find("#eaLead").Change("15");
        page.Save(cut, "#event-alerts-save");

        var auditJson = page.History.ExportAuditSummaryJson(string.Empty);
        Assert.That(auditJson, Does.Contain("LeadTimeMinutes"));
        Assert.That(auditJson, Does.Contain("DiscordWebhookUrl"));
        Assert.That(auditJson, Does.Contain("VapidPrivateKey"));
        Assert.That(auditJson, Does.Contain("[REDACTED]"));
        Assert.That(auditJson, Does.Not.Contain("top-secret-token"));
        Assert.That(auditJson, Does.Not.Contain(page.Saved.VapidPrivateKey!));

        cut.WaitForElement("#settings-undo", Timeout).Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That(page.Saved.LeadTimeMinutes, Is.EqualTo(9));
    }

    /// <summary>
    /// Verifies that Undo/Restore never overwrites concurrent edits made after the snapshot was captured,
    /// showing a localized conflict warning in both EN and VI.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedConflictText">Expected localized conflict substring.</param>
    [TestCase("en", "changed after that")]
    [TestCase("vi", "đã được sửa sau đó")]
    public void ConcurrentEditRefusesRestoreWithoutOverwritingInEnAndVi(string language, string expectedConflictText)
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, QolPlugIn, QolConfiguration>(
            _ => new() { MiningCooldownSeconds = 20 },
            language);

        var cut = page.Render<QolSettings>("#qol-wait");
        cut.Find("#qol-wait").Change("45");
        page.Save(cut, "#qol-save");

        cut.WaitForElement("#settings-undo", Timeout).Click();
        cut.WaitForElement("#settings-tools-yes", Timeout);

        // Concurrent edit happens after snapshot & preview were opened.
        page.PlugIn.SetConfiguration(new QolConfiguration { MiningCooldownSeconds = 99 }, null);
        var concurrentConfig = page.PlugIn.CustomConfiguration;

        cut.Find("#settings-tools-yes").Click();
        var message = cut.WaitForElement("#settings-tools-message", Timeout).TextContent;
        Assert.That(message, Does.Contain(expectedConflictText));
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(concurrentConfig));
    }

    private static string FindAdminPanelPagesDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "server", "src", "Web", "AdminPanel", "Pages");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate server/src/Web/AdminPanel/Pages directory.");
    }
}
