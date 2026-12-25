// <copyright file="RealmWorldProbeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence.EntityFramework;
using HNMO.Startup;

/// <summary>Which databases of a season count as an interrupted first start, and which of them are ever built.</summary>
[TestFixture]
public sealed class RealmWorldProbeTests
{
    /// <summary>An interrupted build is recognised at every step.</summary>
    /// <param name="hasTables">Whether there are tables.</param>
    /// <param name="hasHistory">Whether there is the table of the migrations.</param>
    /// <param name="hasConfiguration">Whether the first part of the world is there.</param>
    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public void AMarkedDatabaseWithoutPlayersIsInterrupted(bool hasTables, bool hasHistory, bool hasConfiguration)
    {
        var content = new RealmWorldContent(IsMarked: true, hasTables, hasHistory, hasConfiguration, HasPlugIns: false, HasPlayers: false);
        Assert.That(RealmWorldProbe.Classify(content), Is.EqualTo(RealmWorldState.Interrupted));
    }

    /// <summary>Whatever else is there: players, or a finished world, are never deleted or built over.</summary>
    [Test]
    public void PlayersAndFinishedWorldsAreNeverBuiltOver()
    {
        for (var bits = 0; bits < 64; bits++)
        {
            bool Has(int bit) => (bits & (1 << bit)) != 0;
            var content = new RealmWorldContent(IsMarked: Has(0), HasTables: Has(1), HasMigrationHistory: Has(2), HasConfiguration: Has(3), HasPlugIns: Has(4), HasPlayers: Has(5));
            if (!content.HasTables && (content.HasMigrationHistory || content.HasConfiguration || content.HasPlugIns || content.HasPlayers))
            {
                continue; // Rows without tables don't exist.
            }

            var isWorld = content.HasConfiguration && (content.HasPlugIns || !content.IsMarked);
            if (!content.HasPlayers && !isWorld)
            {
                continue;
            }

            var state = RealmWorldProbe.Classify(content);
            Assert.Multiple(() =>
            {
                Assert.That(state, Is.EqualTo(isWorld ? RealmWorldState.Finished : RealmWorldState.Unclear), content.ToString());
                Assert.That(RealmWorldProbe.MayBuildWorld(state), Is.False, content.ToString());
                Assert.That(Program.ShouldBuildRealmWorld(state, reinit: false, initWorld: true), Is.False, content.ToString());
            });
        }
    }

    /// <summary>Unmarked databases without a world: the server's own tables may be filled, unknown ones stay as they are.</summary>
    [Test]
    public void UnmarkedDatabasesWithoutAWorld()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RealmWorldProbe.Classify(default), Is.EqualTo(RealmWorldState.Empty));
            Assert.That(RealmWorldProbe.Classify(new RealmWorldContent(false, true, true, false, false, false)), Is.EqualTo(RealmWorldState.NotBuilt));
            Assert.That(RealmWorldProbe.Classify(new RealmWorldContent(false, true, false, false, false, false)), Is.EqualTo(RealmWorldState.Unclear));
        });
    }

    /// <summary>Only an interrupted build goes on without <c>--init-world</c>; <c>-reinit</c> stays the host's own decision.</summary>
    /// <param name="state">The state.</param>
    /// <param name="withoutFlag">Whether it's built without a flag.</param>
    /// <param name="withFlag">Whether it's built with <c>--init-world</c>.</param>
    [TestCase(RealmWorldState.Missing, false, true)]
    [TestCase(RealmWorldState.Empty, false, true)]
    [TestCase(RealmWorldState.NotBuilt, false, true)]
    [TestCase(RealmWorldState.Interrupted, true, true)]
    [TestCase(RealmWorldState.Finished, false, false)]
    [TestCase(RealmWorldState.Unclear, false, false)]
    public void OnlyUnfinishedWorldsAreBuilt(RealmWorldState state, bool withoutFlag, bool withFlag)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Program.ShouldBuildRealmWorld(state, reinit: false, initWorld: false), Is.EqualTo(withoutFlag));
            Assert.That(Program.ShouldBuildRealmWorld(state, reinit: false, initWorld: true), Is.EqualTo(withFlag));
            Assert.That(Program.ShouldBuildRealmWorld(state, reinit: true, initWorld: false), Is.True);
        });
    }

    /// <summary>The pattern which the launcher uses finds the copies which the server makes, and not those of another season.</summary>
    [Test]
    public void TheLauncherFindsTheCopiesOfTheServer()
    {
        foreach (var database in new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" })
        {
            var (staging, backup) = PostgresBootstrap.CreateSnapshotCopyNames(database);
            Assert.Multiple(() =>
            {
                Assert.That(backup, Does.Match(SnapshotCopyNames.GetOldCopyPattern(database)));
                Assert.That(staging, Does.Not.Match(SnapshotCopyNames.GetOldCopyPattern(database)));
                Assert.That(backup, Does.Not.Match(SnapshotCopyNames.GetOldCopyPattern(database + "_x")));
            });
        }
    }
}
