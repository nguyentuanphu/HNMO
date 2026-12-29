// <copyright file="UxUndo18Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// UX-UNDO-18: Unit tests for <see cref="UndoAuditLogExporter"/> covering CSV formula-injection neutralization,
/// strict secret/password redaction, and deterministic JSON/CSV output.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo18Tests
{
    /// <summary>
    /// Verifies CSV cells starting with <c>= + - @</c> (including after whitespace) are neutralized with a leading quote.
    /// </summary>
    /// <param name="dangerous">Dangerous formula input.</param>
    [TestCase("=CMD('calc')")]
    [TestCase("+1+1")]
    [TestCase("-2+3")]
    [TestCase("@SUM(A1:A2)")]
    [TestCase("  =HYPERLINK(\"http://evil\")")]
    public void CsvExportNeutralizesFormulaInjectionPrefixes(string dangerous)
    {
        var escaped = UndoAuditLogExporter.EscapeCsvCell(dangerous);
        Assert.That(escaped, Does.StartWith("\"'"));
    }

    /// <summary>
    /// Verifies both JSON and CSV exports redact passwords, tokens, connection strings, and webhooks,
    /// and produce identical deterministic output across repeated calls.
    /// </summary>
    [Test]
    public void JsonAndCsvExportsRedactSecretsAndAreDeterministic()
    {
        var t1 = new DateTime(2026, 12, 29, 17, 15, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 12, 29, 17, 16, 0, DateTimeKind.Utc);
        var pluginId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var events = new[]
        {
            new UndoAuditLogExporter.UndoAuditEvent(
                t2,
                "host-settings",
                "restore",
                pluginId,
                "{\"DbPassword\":\"new-pass\",\"SafeRate\":2}",
                "{\"DbPassword\":\"old-pass\",\"SafeRate\":1}",
                "=ADMIN_EVIL"),
            new UndoAuditLogExporter.UndoAuditEvent(
                t1,
                "host-settings",
                "save",
                pluginId,
                "{\"DbPassword\":\"old-pass\",\"DiscordWebhookUrl\":\"https://discord.com/secret\",\"SafeRate\":1}",
                "{\"DbPassword\":\"new-pass\",\"DiscordWebhookUrl\":\"https://discord.com/secret2\",\"SafeRate\":2}",
                "host"),
        };

        var json1 = UndoAuditLogExporter.ExportJson(events);
        var json2 = UndoAuditLogExporter.ExportJson(events.Reverse());
        Assert.That(json1, Is.EqualTo(json2));
        Assert.That(json1, Does.Not.Contain("old-pass"));
        Assert.That(json1, Does.Not.Contain("new-pass"));
        Assert.That(json1, Does.Not.Contain("https://discord.com/"));
        Assert.That(json1, Does.Contain("[REDACTED]"));

        var csv1 = UndoAuditLogExporter.ExportCsv(events);
        var csv2 = UndoAuditLogExporter.ExportCsv(events.Reverse());
        Assert.That(csv1, Is.EqualTo(csv2));
        Assert.That(csv1, Does.Contain("\"'=ADMIN_EVIL\""));
        Assert.That(csv1, Does.Not.Contain("old-pass"));
        Assert.That(csv1, Does.Not.Contain("new-pass"));
    }
}
