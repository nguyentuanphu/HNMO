// <copyright file="UxUndo23Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-23 tests for <see cref="PanelSaveHistory.LoadAuditDirectoryWithQuarantine"/>:
/// truncated JSON, empty file, unknown schema version, read-only fallback, and max-5 quarantine retention cap.
/// </summary>
[TestFixture]
public class UxUndo23Tests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-undo-23-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (!Directory.Exists(this._tempDir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(this._tempDir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this._tempDir, recursive: true);
    }

    [Test]
    public void TruncatedEmptyAndUnknownSchemaFiles_AreQuarantined_WhileValidSnapshotsStillLoad()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        using (history.Begin("/rates"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"Exp\":1}"), new PanelPlugInState(true, "{\"Exp\":2}"));
        }

        Assert.That(history.TryPersistAuditSummary(this._tempDir, "/rates", out _), Is.True);

        File.WriteAllText(Path.Combine(this._tempDir, "truncated.audit.json"), "[{\"Page\":\"/vip\"");
        File.WriteAllText(Path.Combine(this._tempDir, "empty.audit.json"), string.Empty);
        File.WriteAllText(
            Path.Combine(this._tempDir, "future-schema.audit.json"),
            "[{\"Page\":\"/seasons\",\"AtUtc\":\"2026-12-29T00:00:00Z\",\"SchemaVersion\":99,\"Changes\":[]}]");

        var result = PanelSaveHistory.LoadAuditDirectoryWithQuarantine(this._tempDir, new DateTime(2026, 12, 29, 19, 0, 0, DateTimeKind.Utc));

        Assert.That(result.Entries.Count, Is.EqualTo(1));
        Assert.That(result.Entries[0].Page, Is.EqualTo("/rates"));
        Assert.That(result.QuarantinedCount, Is.EqualTo(3));
        Assert.That(result.Warnings.Count, Is.EqualTo(3));
        Assert.That(result.Warnings.All(w => !string.IsNullOrWhiteSpace(w.WarningEn) && !string.IsNullOrWhiteSpace(w.WarningVi)), Is.True);
        Assert.That(Directory.GetFiles(this._tempDir, "*.corrupt.*.bak").Length, Is.EqualTo(3));
        Assert.That(File.Exists(Path.Combine(this._tempDir, "truncated.audit.json")), Is.False);
        Assert.That(File.Exists(Path.Combine(this._tempDir, "empty.audit.json")), Is.False);
        Assert.That(File.Exists(Path.Combine(this._tempDir, "future-schema.audit.json")), Is.False);
    }

    [Test]
    public void ReadOnlyCorruptFile_FallsBackGracefully_AndStillServesValidSnapshots()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        using (history.Begin("/vip"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"Tier\":1}"), new PanelPlugInState(true, "{\"Tier\":2}"));
        }

        Assert.That(history.TryPersistAuditSummary(this._tempDir, "/vip", out _), Is.True);

        var readOnlyCorrupt = Path.Combine(this._tempDir, "locked-corrupt.audit.json");
        File.WriteAllText(readOnlyCorrupt, "{bad json");
        File.SetAttributes(readOnlyCorrupt, FileAttributes.ReadOnly);

        var result = PanelSaveHistory.LoadAuditDirectoryWithQuarantine(this._tempDir);

        Assert.That(result.Entries.Count, Is.EqualTo(1));
        Assert.That(result.Entries[0].Page, Is.EqualTo("/vip"));
        Assert.That(result.QuarantinedCount, Is.EqualTo(0));
        Assert.That(result.Warnings.Count, Is.EqualTo(1));
        Assert.That(result.Warnings[0].QuarantinedPath, Is.Null);
        Assert.That(result.Warnings[0].WarningEn, Does.Contain("read-only").IgnoreCase);
        Assert.That(result.Warnings[0].WarningVi, Does.Contain("chỉ đọc").IgnoreCase);
    }

    [Test]
    public void QuarantineRetentionCap_KeepsAtMostFiveCorruptFiles()
    {
        for (var i = 1; i <= 7; i++)
        {
            var bak = Path.Combine(this._tempDir, $"old{i}.audit.json.corrupt.2026122918000000{i}-1.bak");
            File.WriteAllText(bak, "corrupt");
            File.SetLastWriteTimeUtc(bak, DateTime.UtcNow.AddMinutes(-10 + i));
        }

        File.WriteAllText(Path.Combine(this._tempDir, "new-bad.audit.json"), "{broken");

        var result = PanelSaveHistory.LoadAuditDirectoryWithQuarantine(this._tempDir);

        Assert.That(result.QuarantinedCount, Is.EqualTo(1));
        var remaining = Directory.GetFiles(this._tempDir, "*.corrupt.*.bak");
        Assert.That(remaining.Length, Is.EqualTo(PanelSaveHistory.MaxQuarantineFiles));
        Assert.That(remaining.Any(p => p.Contains("new-bad.audit.json.corrupt.")), Is.True);
    }
}
