// <copyright file="UxUndo21Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;
using System.IO;

/// <summary>
/// UX-UNDO-21 tests for <see cref="PanelSaveHistory.TryPersistAuditSummary"/>:
/// atomic write &amp; stale temp-file recovery, directory byte-cap pruning, and read-only failure handling.
/// </summary>
[TestFixture]
public class UxUndo21Tests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-undo-21-" + Guid.NewGuid().ToString("N"));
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
    public void AtomicPersist_WritesValidSnapshot_AndCleansUpStaleTempFiles()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        using (history.Begin("/rates"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"Exp\":1}"), new PanelPlugInState(true, "{\"Exp\":2}"));
        }

        var staleTmp = Path.Combine(this._tempDir, ".rates.audit.json.abandoned.tmp");
        File.WriteAllText(staleTmp, "{\"corrupt");

        var ok = history.TryPersistAuditSummary(this._tempDir, "/rates", out var result);

        Assert.That(ok, Is.True);
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.TargetPath, Is.Not.Null);
        Assert.That(File.Exists(result.TargetPath!), Is.True);
        Assert.That(File.Exists(staleTmp), Is.False);

        var persisted = File.ReadAllText(result.TargetPath!);
        var parsedOk = PanelSaveHistory.TryParseAuditSummaryJson(persisted, out var entries, out _, out _);
        Assert.That(parsedOk, Is.True);
        Assert.That(entries.Count, Is.EqualTo(1));
    }

    [Test]
    public void ByteCapEnforcement_PrunesOldestSnapshots_ToStayWithinQuota()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        using (history.Begin("/vip"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"Tier\":1}"), new PanelPlugInState(true, "{\"Tier\":2}"));
        }

        var oldFile1 = Path.Combine(this._tempDir, "old1.audit.json");
        var oldFile2 = Path.Combine(this._tempDir, "old2.audit.json");
        File.WriteAllText(oldFile1, new string('a', 300));
        File.SetLastWriteTimeUtc(oldFile1, DateTime.UtcNow.AddMinutes(-20));
        File.WriteAllText(oldFile2, new string('b', 300));
        File.SetLastWriteTimeUtc(oldFile2, DateTime.UtcNow.AddMinutes(-10));

        var incomingSize = history.ExportAuditSummaryJson("/vip").Length;
        var cap = incomingSize + 350; // Fits vip + one 300-byte file, must prune oldest (old1).

        var ok = history.TryPersistAuditSummary(this._tempDir, "/vip", out var result, maxDirectoryBytes: cap);

        Assert.That(ok, Is.True);
        Assert.That(result.PrunedFilesCount, Is.EqualTo(1));
        Assert.That(File.Exists(oldFile1), Is.False);
        Assert.That(File.Exists(oldFile2), Is.True);
        Assert.That(File.Exists(result.TargetPath!), Is.True);
    }

    [Test]
    public void ReadOnlyTarget_FailsCleanly_WithoutCorruptingExistingSnapshot()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        using (history.Begin("/seasons"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"S\":1}"), new PanelPlugInState(true, "{\"S\":2}"));
        }

        Assert.That(history.TryPersistAuditSummary(this._tempDir, "/seasons", out var initialResult), Is.True);
        var originalContent = File.ReadAllText(initialResult.TargetPath!);
        File.SetAttributes(initialResult.TargetPath!, FileAttributes.ReadOnly);

        using (history.Begin("/seasons"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"S\":2}"), new PanelPlugInState(true, "{\"S\":3}"));
        }

        var ok = history.TryPersistAuditSummary(this._tempDir, "/seasons", out var failResult);

        Assert.That(ok, Is.False);
        Assert.That(failResult.Succeeded, Is.False);
        Assert.That(failResult.ErrorEn, Does.Contain("read-only").IgnoreCase);
        Assert.That(failResult.ErrorVi, Does.Contain("chỉ đọc").IgnoreCase);
        Assert.That(File.ReadAllText(initialResult.TargetPath!), Is.EqualTo(originalContent));
        Assert.That(Directory.GetFiles(this._tempDir, ".*.tmp"), Is.Empty);
    }

    [Test]
    public void PayloadExceedingQuota_FailsCleanly_WithoutCorruptingExistingSnapshot()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        using (history.Begin("/events"))
        {
            history.Record(pluginId, new PanelPlugInState(true, "{\"E\":1}"), new PanelPlugInState(true, "{\"E\":2}"));
        }

        Assert.That(history.TryPersistAuditSummary(this._tempDir, "/events", out var initialResult), Is.True);
        var originalContent = File.ReadAllText(initialResult.TargetPath!);

        var ok = history.TryPersistAuditSummary(this._tempDir, "/events", out var failResult, maxDirectoryBytes: 10);

        Assert.That(ok, Is.False);
        Assert.That(failResult.Succeeded, Is.False);
        Assert.That(failResult.ErrorEn, Does.Contain("quota").IgnoreCase);
        Assert.That(failResult.ErrorVi, Does.Contain("giới hạn").IgnoreCase);
        Assert.That(File.ReadAllText(initialResult.TargetPath!), Is.EqualTo(originalContent));
    }
}
