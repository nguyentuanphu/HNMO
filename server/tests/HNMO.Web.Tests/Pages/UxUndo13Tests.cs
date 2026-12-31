// <copyright file="UxUndo13Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// UX-UNDO-13: Tests for <see cref="PanelSaveHistory"/> retention cap, corrupt-JSON recovery,
/// and secret exclusion from snapshot audit metadata.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo13Tests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Saving 1,000 times on a single page retains at most <see cref="PanelSaveHistory.MaxSnapshotsPerPage"/> snapshots.
    /// </summary>
    [Test]
    public void RetentionCapBoundsPerPageSnapshotsAfterThousandSaves()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.NewGuid();

        for (var i = 0; i < 1000; i++)
        {
            using (history.Begin("qol-settings"))
            {
                history.Record(
                    pluginId,
                    new PanelPlugInState(true, $"{{\"Step\":{i}}}"),
                    new PanelPlugInState(true, $"{{\"Step\":{i + 1}}}"));
            }
        }

        var retained = history.HistoryOf("qol-settings");
        Assert.That(retained, Has.Count.EqualTo(PanelSaveHistory.MaxSnapshotsPerPage));
        Assert.That(retained[0].Changes[0].Before.Settings, Does.Contain("990"));
        Assert.That(history.LastOf("qol-settings")?.Changes[0].After.Settings, Does.Contain("1000"));
    }

    /// <summary>
    /// Truncated or corrupt snapshot JSON is recovered gracefully without throwing.
    /// </summary>
    /// <param name="rawJson">The malformed JSON input.</param>
    [TestCase("")]
    [TestCase("{truncated")]
    [TestCase("null")]
    public void CorruptAuditSummaryJsonRecoversGracefullyWithEnViWarnings(string rawJson)
    {
        var ok = PanelSaveHistory.TryParseAuditSummaryJson(rawJson, out var entries, out var warningEn, out var warningVi);
        Assert.That(ok, Is.False);
        Assert.That(entries, Is.Empty);
        Assert.That(warningEn, Is.Not.Null.And.Not.Empty);
        Assert.That(warningVi, Is.Not.Null.And.Not.Empty);
    }

    /// <summary>
    /// Corrupt <see cref="SettingsCopyFile"/> never crashes <see cref="SettingsTools"/> and shows clean EN/VI warning.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedFragment">Expected localized warning substring.</param>
    [TestCase("en", "truncated or corrupt")]
    [TestCase("vi", "cắt cụt hoặc hỏng")]
    public void CorruptSnapshotFileShowsWarningOnAdminPageWithoutCrashing(string language, string expectedFragment)
    {
        var copyPath = Path.Combine(Path.GetTempPath(), $"hnmo-corrupt-copy-{Guid.NewGuid():N}.json");
        File.WriteAllText(copyPath, "{\"Page\":\"qol-settings\",\"PlugIns\":{");
        try
        {
            using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, QolPlugIn, QolConfiguration>(
                _ => new() { MiningCooldownSeconds = 20 },
                language);
            page.Context.Services.AddSingleton(new SettingsCopyFile(copyPath));

            var cut = page.Render<QolSettings>("#settings-tools-corrupt-warning");
            var warning = cut.WaitForElement("#settings-tools-corrupt-warning", Timeout);
            Assert.That(warning.TextContent, Does.Contain(expectedFragment));
        }
        finally
        {
            if (File.Exists(copyPath))
            {
                File.Delete(copyPath);
            }
        }
    }

    /// <summary>
    /// Raw database passwords, connection strings, tokens, and webhook secrets are stripped from snapshot metadata.
    /// </summary>
    [Test]
    public void AuditSummaryExcludesRawPasswordsAndSecrets()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.NewGuid();
        using (history.Begin("host-settings"))
        {
            history.Record(
                pluginId,
                new PanelPlugInState(true, "{\"DbPassword\":\"super-secret-db-pass\",\"ConnectionString\":\"Host=db;Password=abc\",\"ApiKey\":\"key-123\",\"DiscordWebhookUrl\":\"https://discord.com/api/webhooks/1/secret\",\"SafeOption\":42}"),
                new PanelPlugInState(true, "{\"DbPassword\":\"new-secret-db-pass\",\"ConnectionString\":\"Host=db;Password=xyz\",\"ApiKey\":\"key-456\",\"DiscordWebhookUrl\":\"https://discord.com/api/webhooks/2/secret\",\"SafeOption\":99}"));
        }

        var auditJson = history.ExportAuditSummaryJson("host-settings");
        Assert.That(auditJson, Does.Not.Contain("super-secret-db-pass"));
        Assert.That(auditJson, Does.Not.Contain("new-secret-db-pass"));
        Assert.That(auditJson, Does.Not.Contain("Host=db;Password="));
        Assert.That(auditJson, Does.Not.Contain("key-123"));
        Assert.That(auditJson, Does.Not.Contain("https://discord.com/api/webhooks/"));
        Assert.That(auditJson, Does.Contain("[REDACTED]"));
        Assert.That(auditJson, Does.Contain("42"));
        Assert.That(auditJson, Does.Contain("99"));
    }
}
