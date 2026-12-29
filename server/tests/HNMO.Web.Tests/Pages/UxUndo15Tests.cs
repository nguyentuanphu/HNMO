// <copyright file="UxUndo15Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// UX-UNDO-15: Unit tests for <see cref="PanelSaveDiffFormatter"/> covering added/changed/removed keys,
/// secret redaction, deterministic ordering, and EN/VI labels.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo15Tests
{
    /// <summary>
    /// Verifies added, changed, and removed keys produce deterministic <c>Before -&gt; After</c> lines in EN and VI.
    /// </summary>
    [Test]
    public void FormatsAddedChangedAndRemovedKeysDeterministicallyInEnAndVi()
    {
        var before = "{\"RemovedKey\":\"old\",\"ChangedKey\":10,\"Unchanged\":true}";
        var after = "{\"ChangedKey\":25,\"AddedKey\":\"new\",\"Unchanged\":true}";

        var diff = PanelSaveDiffFormatter.FormatJson(before, after);
        Assert.That(diff.Select(d => d.Key), Is.EqualTo(new[] { "AddedKey", "ChangedKey", "RemovedKey" }));

        Assert.That(diff[0].Kind, Is.EqualTo(PanelSaveDiffFormatter.DiffKind.Added));
        Assert.That(diff[0].LineEn, Is.EqualTo("AddedKey: (none) -> \"new\""));
        Assert.That(diff[0].LineVi, Is.EqualTo("AddedKey: (không có) -> \"new\""));

        Assert.That(diff[1].Kind, Is.EqualTo(PanelSaveDiffFormatter.DiffKind.Changed));
        Assert.That(diff[1].LineEn, Is.EqualTo("ChangedKey: 10 -> 25"));

        Assert.That(diff[2].Kind, Is.EqualTo(PanelSaveDiffFormatter.DiffKind.Removed));
        Assert.That(diff[2].LineEn, Is.EqualTo("RemovedKey: \"old\" -> (none)"));
        Assert.That(diff[2].LineVi, Is.EqualTo("RemovedKey: \"old\" -> (không có)"));
    }

    /// <summary>
    /// Verifies password, token, connection string, and webhook secrets are strictly redacted as <c>[REDACTED]</c>.
    /// </summary>
    [Test]
    public void RedactsPasswordsTokensConnectionStringsAndWebhooks()
    {
        var before = "{\"DbPassword\":\"old-db-pass\",\"DiscordWebhookUrl\":\"https://discord.com/a\",\"Nested\":{\"ApiKey\":\"old-key\"},\"SafeRate\":1.0}";
        var after = "{\"DbPassword\":\"new-db-pass\",\"DiscordWebhookUrl\":\"https://discord.com/b\",\"Nested\":{\"ApiKey\":\"new-key\"},\"SafeRate\":2.5}";

        var diff = PanelSaveDiffFormatter.FormatJson(before, after);
        var joinedEn = string.Join('\n', diff.Select(d => d.LineEn));
        var joinedVi = string.Join('\n', diff.Select(d => d.LineVi));

        Assert.That(joinedEn, Does.Not.Contain("old-db-pass"));
        Assert.That(joinedEn, Does.Not.Contain("new-db-pass"));
        Assert.That(joinedEn, Does.Not.Contain("https://discord.com/"));
        Assert.That(joinedEn, Does.Not.Contain("old-key"));
        Assert.That(joinedEn, Does.Not.Contain("new-key"));
        Assert.That(joinedEn, Does.Contain("DbPassword: [REDACTED] -> [REDACTED]"));
        Assert.That(joinedEn, Does.Contain("Nested.ApiKey: [REDACTED] -> [REDACTED]"));
        Assert.That(joinedEn, Does.Contain("SafeRate: 1.0 -> 2.5"));
        Assert.That(joinedVi, Does.Contain("[REDACTED]"));
    }

    /// <summary>
    /// Verifies <see cref="PanelSaveDiffFormatter.Format"/> formats active-state toggles in EN and VI.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedActiveLine">Expected localized active-toggle line.</param>
    [TestCase("en", "Feature: On -> Off")]
    [TestCase("vi", "Tính năng: Bật -> Tắt")]
    public void FormatsFeatureActiveToggleInEnAndVi(string language, string expectedActiveLine)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var change = new PanelPlugInChange(
                Guid.NewGuid(),
                new PanelPlugInState(true, "{\"Limit\":5}"),
                new PanelPlugInState(false, "{\"Limit\":10}"));
            var diff = PanelSaveDiffFormatter.Format(change);
            Assert.That(diff[0].Kind, Is.EqualTo(PanelSaveDiffFormatter.DiffKind.ActiveChanged));
            Assert.That(diff[0].LocalizedLine, Is.EqualTo(expectedActiveLine));
            Assert.That(diff[1].LocalizedLine, Is.EqualTo("Limit: 5 -> 10"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
