// <copyright file="AdminPanelOperationsRound2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>Tests for <see cref="MaintenanceDuplicateItemOccurrence"/> and <see cref="StoredPlugInSettings"/>.</summary>
[TestFixture]
public sealed class AdminPanelOperationsRound2Tests
{
    private sealed class SampleSettings
    {
        public string Title { get; set; } = string.Empty;

        public List<int> Numbers { get; set; } = [];
    }

    [Test]
    public void DuplicateJudgeOrdersCleanPlayerCopyFirstAndMarksBannedOrLaterCopiesSuspicious()
    {
        var serial = Guid.NewGuid();
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var id3 = Guid.NewGuid();
        var id4 = Guid.NewGuid();

        var rows = new[]
        {
            new DuplicateItemRow(serial, id1, null, "inventory", "BadChar", "banned_acc", "Sword", 13),
            new DuplicateItemRow(serial, id2, Guid.NewGuid(), "vault", "GoodChar", "clean_acc", "Sword", 13),
            new DuplicateItemRow(serial, id3, Guid.NewGuid(), "inventory", "GoodChar2", "clean_acc2", "Sword", 13),
            new DuplicateItemRow(serial, id4, null, "held", null, null, "Sword", 13),
        };

        var judged = MaintenanceDuplicateItemOccurrence.Judge(
            rows,
            new HashSet<string> { "bot_acc" },
            new HashSet<string> { "banned_acc" });

        Assert.Multiple(() =>
        {
            Assert.That(judged[0].ItemId, Is.EqualTo(id2));
            Assert.That(judged[0].CanStay, Is.True);
            Assert.That(judged[0].IsSuspicious, Is.False);
            Assert.That(judged[0].IsRemovable, Is.True);

            Assert.That(judged[1].ItemId, Is.EqualTo(id3));
            Assert.That(judged[1].IsSuspicious, Is.True);
            Assert.That(judged[1].IsRemovable, Is.True);

            var bannedCopy = judged.First(x => x.ItemId == id1);
            Assert.That(bannedCopy.IsOwnerBanned, Is.True);
            Assert.That(bannedCopy.CanStay, Is.False);
            Assert.That(bannedCopy.IsSuspicious, Is.True);
            Assert.That(bannedCopy.IsRemovable, Is.True);

            var looseCopy = judged.First(x => x.ItemId == id4);
            Assert.That(looseCopy.Place, Is.EqualTo("loose"));
            Assert.That(looseCopy.IsInAccount, Is.False);
            Assert.That(looseCopy.IsSuspicious, Is.False);
            Assert.That(looseCopy.IsRemovable, Is.False);
        });
    }

    [Test]
    public void StoredPlugInSettingsReadsNullBlankAndStripsEmptyIdAndValuesMarkers()
    {
        Assert.That(StoredPlugInSettings.Read<SampleSettings>(null), Is.Null);
        Assert.That(StoredPlugInSettings.Read<SampleSettings>(new PlugInConfiguration { CustomConfiguration = "   " }), Is.Null);

        var saved = new PlugInConfiguration
        {
            CustomConfiguration = """{"$id":"","Title":"Test","Numbers":{"$id":"","$values":[1,2,3]}}""",
        };
        var parsed = StoredPlugInSettings.Read<SampleSettings>(saved);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.Not.Null);
            Assert.That(parsed!.Title, Is.EqualTo("Test"));
            Assert.That(parsed.Numbers, Is.EqualTo(new[] { 1, 2, 3 }));
        });
    }
}
