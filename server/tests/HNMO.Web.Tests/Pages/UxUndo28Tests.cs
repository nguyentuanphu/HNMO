// <copyright file="UxUndo28Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-28 tests for <see cref="PanelHistoryArchiveService"/>:
/// round-trip gzipped export/import, tampered-checksum rejection, and secret/connection-string redaction.
/// </summary>
[TestFixture]
public class UxUndo28Tests
{
    [Test]
    public void RoundTripGzippedExportAndImport_PreservesPinnedSnapshotsDeterministically()
    {
        var t0 = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
        var snapshots = new List<PanelHistoryArchiveService.ArchiveSnapshotEntry>
        {
            new(
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                "Shops",
                t0.AddMinutes(5),
                "host",
                "{\"Tax\":0.1}",
                IsPinned: false),
            new(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                "Rates",
                t0,
                "host",
                "{\"ExpMultiplier\":3.0}",
                IsPinned: true,
                PinLabel: "Before Launch Day Rates"),
        };

        var bytesA = PanelHistoryArchiveService.ExportArchiveBytes(snapshots);
        var bytesB = PanelHistoryArchiveService.ExportArchiveBytes(snapshots.AsEnumerable().Reverse());
        Assert.That(bytesA, Is.EqualTo(bytesB));

        var importResult = PanelHistoryArchiveService.TryImportArchiveBytes(bytesA);
        Assert.That(importResult.Succeeded, Is.True);
        Assert.That(importResult.ImportedSnapshots.Count, Is.EqualTo(2));
        Assert.That(importResult.ImportedSnapshots[0].Section, Is.EqualTo("Rates"));
        Assert.That(importResult.ImportedSnapshots[0].IsPinned, Is.True);
        Assert.That(importResult.ImportedSnapshots[0].PinLabel, Is.EqualTo("Before Launch Day Rates"));
        Assert.That(importResult.MessageEn, Does.Contain("2"));
        Assert.That(importResult.MessageVi, Does.Contain("2"));
    }

    [Test]
    public void TamperedChecksum_IsRejectedFailClosed_WithEnAndViErrors()
    {
        var snapshots = new[]
        {
            new PanelHistoryArchiveService.ArchiveSnapshotEntry(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                "Rates",
                new DateTime(2026, 12, 29, 16, 0, 0, DateTimeKind.Utc),
                "host",
                "{\"ExpMultiplier\":2.0}",
                IsPinned: true,
                PinLabel: "Launch"),
        };

        var json = PanelHistoryArchiveService.ExportArchiveJson(snapshots);
        var tampered = json.Replace("2.0", "999.0", StringComparison.Ordinal);

        var result = PanelHistoryArchiveService.TryImportArchiveJson(tampered);

        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.ImportedSnapshots, Is.Empty);
        Assert.That(result.MessageEn, Does.Contain("checksum").IgnoreCase);
        Assert.That(result.MessageVi, Does.Contain("checksum").IgnoreCase);
    }

    [Test]
    public void ExportArchive_RedactsSecretsPasswordsAndConnectionStrings()
    {
        var snapshots = new[]
        {
            new PanelHistoryArchiveService.ArchiveSnapshotEntry(
                Guid.Parse("44444444-4444-4444-4444-444444444444"),
                "HostSettings",
                new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc),
                "host",
                "{\"ConnectionString\":\"Host=db;Password=super-secret\",\"ApiKey\":\"sk_live_999\",\"GamePort\":55901}"),
        };

        var json = PanelHistoryArchiveService.ExportArchiveJson(snapshots);

        Assert.That(json, Does.Not.Contain("super-secret"));
        Assert.That(json, Does.Not.Contain("sk_live_999"));
        Assert.That(json, Does.Contain("[REDACTED]"));
        Assert.That(json, Does.Contain("55901"));
    }
}
