// <copyright file="HnmoStateStoreSharedFileTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Tests that several programs can keep their sections in one state file (<c>save/hnmo-state.json</c> is written by
/// Season 6.3 and by the panels of all other seasons). Two stores over one file stand for two programs.
/// </summary>
[TestFixture]
public class HnmoStateStoreSharedFileTests
{
    private static readonly JsonSerializerOptions Options = JsonSerializerOptions.Default;

    private string _directory = null!;

    private string _file = null!;

    /// <summary>Creates a fresh save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._directory = Path.Combine(Path.GetTempPath(), $"hnmo-shared-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._directory);
        this._file = Path.Combine(this._directory, HnmoStateStore.StateFileName);
    }

    /// <summary>Removes the save folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._directory, true);

    /// <summary>A save of one program keeps what the other one saved since, in both directions, and both see it.</summary>
    [Test]
    public void SavesOfTwoProgramsKeepEachOther()
    {
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("guilds", 1, Options);
        var seasonNine = new HnmoStateStore(this._file);

        seasonSix.WriteSection("guilds", 2, Options);
        seasonNine.WriteSection("hostPhoneReach", "nine", Options);
        this.AssertFile(("guilds", "2"), ("hostPhoneReach", "\"nine\""));

        seasonSix.WriteSection("missions", 3, Options);
        this.AssertFile(("guilds", "2"), ("hostPhoneReach", "\"nine\""), ("missions", "3"));

        Assert.Multiple(() =>
        {
            Assert.That(seasonSix.ReadSection<string>("hostPhoneReach", Options), Is.EqualTo("nine"));
            Assert.That(seasonNine.ReadSection<int>("guilds", Options), Is.EqualTo(2));
            Assert.That(seasonNine.HasSection("missions"), Is.True, "What another program saved is seen without a save of one's own.");
        });
    }

    /// <summary>Values of the same length, written right after each other, leave the file's length (and often its time) the same.</summary>
    [Test]
    public void ChangesOfTheSameLengthAreSeen()
    {
        var one = new HnmoStateStore(this._file);
        var other = new HnmoStateStore(this._file);
        for (var i = 100; i < 400; i++)
        {
            one.WriteSection("one", i, Options);
            Assert.That(other.ReadSection<int>("one", Options), Is.EqualTo(i));
            other.WriteSection("other", i, Options);
            Assert.That(one.ReadSection<int>("other", Options), Is.EqualTo(i));
            this.AssertFile(("one", $"{i}"), ("other", $"{i}"));
        }
    }

    /// <summary>A section which one program removed isn't brought back by the other one's memory.</summary>
    [Test]
    public void RemovedSectionStaysRemoved()
    {
        var one = new HnmoStateStore(this._file);
        one.WriteSection("guilds", 1, Options);
        one.WriteSection("obsolete", 1, Options);
        var other = new HnmoStateStore(this._file);

        one.RemoveSection("obsolete");
        other.WriteSection("missions", 2, Options);
        this.AssertFile(("guilds", "1"), ("missions", "2"));
        Assert.That(other.HasSection("obsolete"), Is.False);

        // A program can also remove a section which it hasn't seen before.
        one.WriteSection("late", 1, Options);
        other.RemoveSection("late");
        this.AssertFile(("guilds", "1"), ("missions", "2"));
        Assert.That(one.HasSection("late"), Is.False);
    }

    /// <summary>Sections which are added only when missing don't replace those which another program added.</summary>
    [Test]
    public void MissingSectionsAreCheckedInTheFile()
    {
        var one = new HnmoStateStore(this._file);
        var other = new HnmoStateStore(this._file);
        one.WriteSection("guilds", 1, Options);

        var added = other.AddMissingSections(new Dictionary<string, JsonElement> { ["guilds"] = JsonSerializer.SerializeToElement(9), ["missions"] = JsonSerializer.SerializeToElement(2) });

        Assert.That(added, Is.EqualTo(new[] { "missions" }));
        this.AssertFile(("guilds", "1"), ("missions", "2"));
    }

    /// <summary>Two real programs which write at the same time lose nothing, neither their own sections nor a common one.</summary>
    [Test]
    public void TwoProcessesWritingAtTheSameTimeLoseNothing()
    {
        const int rounds = 200;
        new HnmoStateStore(this._file).WriteSection("kept", 7, Options);

        var barrier = Path.Combine(this._directory, "go");
        using var one = this.StartProbe("state-count", this._file, "one", $"{rounds}", barrier);
        using var other = this.StartProbe("state-count", this._file, "other", $"{rounds}", barrier);
        this.WaitUntilReady(barrier, 2);
        File.WriteAllText(barrier, string.Empty);

        AssertFinished(one);
        AssertFinished(other);
        this.AssertFile(("kept", "7"), ("one", $"{rounds}"), ("other", $"{rounds}"), ("shared", $"{2 * rounds}"));
    }

    /// <summary>While another program holds the lock, a save fails and changes nothing; reading goes on.</summary>
    [Test]
    public void SaveFailsWhileAnotherProgramHoldsTheLock()
    {
        var store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromMilliseconds(200) };
        store.WriteSection("guilds", 1, Options);
        var before = File.ReadAllBytes(this._file);

        var barrier = Path.Combine(this._directory, "release");
        using (var holder = this.StartProbe("state-lock", this._file, barrier))
        {
            this.WaitUntilReady(barrier, 1);
            var more = new Dictionary<string, JsonElement> { ["guilds"] = JsonSerializer.SerializeToElement(9), ["missions"] = JsonSerializer.SerializeToElement(9) };
            Assert.Multiple(() =>
            {
                Assert.That(() => store.WriteSection("guilds", 2, Options), Throws.InstanceOf<IOException>());
                Assert.That(() => store.UpdateSection<int>("guilds", count => count + 1, Options), Throws.InstanceOf<IOException>());
                Assert.That(() => store.RemoveSection("guilds"), Throws.InstanceOf<IOException>());
                Assert.That(() => store.AddMissingSections(more, overwriteExisting: true), Throws.InstanceOf<IOException>());
                Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1), "The change must not stay in the memory.");
                Assert.That(store.HasSection("missions"), Is.False);
                Assert.That(File.ReadAllBytes(this._file), Is.EqualTo(before));
            });

            File.WriteAllText(barrier, string.Empty);
            AssertFinished(holder);
        }

        store.WriteSection("guilds", 3, Options);
        this.AssertFile(("guilds", "3"));
    }

    /// <summary>A file which gets damaged while the program runs is written again from its memory; the backup isn't replaced by it.</summary>
    [Test]
    public void DamagedFileIsWrittenAgainFromTheMemory()
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("guilds", 1, Options);
        store.WriteSection("missions", 2, Options);
        File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"guilds\":");

        Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1));
        store.WriteSection("news", 3, Options);

        this.AssertFile(("guilds", "1"), ("missions", "2"), ("news", "3"));
        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(this._file + ".broken"), Is.True);
            Assert.That(HnmoStateStore.TryReadSections(this._file + ".bak"), Is.Not.Null, "The damaged file must not replace the good backup.");
        });
    }

    /// <summary>An empty file (as after a power cut) and a deleted one don't empty the state either.</summary>
    /// <param name="deleted">Whether the file is deleted instead of emptied.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void EmptyOrDeletedFileIsWrittenAgainFromTheMemory(bool deleted)
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("guilds", 1, Options);
        if (deleted)
        {
            File.Delete(this._file);
        }
        else
        {
            File.WriteAllBytes(this._file, []);
        }

        Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1));
        store.WriteSection("news", 3, Options);
        this.AssertFile(("guilds", "1"), ("news", "3"));
    }

    /// <summary>
    /// When the file gets damaged or lost while several programs run, a program which read it long ago must not bring its
    /// old state back: it repairs the file from the backup, and the program which saved last adds what only it still knows.
    /// </summary>
    /// <param name="deleted">Whether the file is deleted instead of damaged.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ProgramWithOldMemoryDoesNotBringOldStateBack(bool deleted)
    {
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("bank", 1, Options);
        seasonSix.WriteSection("obsolete", 1, Options);
        seasonSix.WriteSection("host", "old", Options);
        var seasonNine = new HnmoStateStore(this._file);
        for (var i = 2; i <= 100; i++)
        {
            seasonSix.WriteSection("bank", i, Options);
        }

        seasonSix.RemoveSection("obsolete");
        seasonSix.WriteSection("bank", 101, Options);
        this.Damage(deleted);

        seasonNine.WriteSection("host", "nine", Options);
        this.AssertFile(("bank", "100"), ("host", "\"nine\""));
        seasonNine.WriteSection("host", "nine again", Options);

        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(101), "Season 6.3 saved this last, and only it still knows it.");
        Assert.That(seasonSix.ReadSection<string>("host", Options), Is.EqualTo("nine again"));
        seasonSix.WriteSection("news", 5, Options);
        this.AssertFile(("bank", "101"), ("host", "\"nine again\""), ("news", "5"));

        // From then on everything is as usual, for both.
        seasonNine.WriteSection("bank", 7, Options);
        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(7));
        seasonSix.WriteSection("bank", 8, Options);
        Assert.That(seasonNine.ReadSection<int>("bank", Options), Is.EqualTo(8));
        this.AssertFile(("bank", "8"), ("host", "\"nine again\""), ("news", "5"));
    }

    /// <summary>A program which starts while the file is damaged or lost repairs it; a running one keeps its last save.</summary>
    /// <param name="deleted">Whether the file is deleted instead of damaged.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ProgramStartingWithDamagedFileDoesNotTakeAwayTheLastSave(bool deleted)
    {
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("bank", 4, Options);
        seasonSix.WriteSection("bank", 5, Options);
        this.Damage(deleted);

        var seasonNine = new HnmoStateStore(this._file);
        Assert.That(seasonNine.ReadSection<int>("bank", Options), Is.EqualTo(4), "The backup has the save before the last one.");
        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(5));
        seasonSix.WriteSection("news", 1, Options);
        Assert.That(seasonNine.ReadSection<int>("bank", Options), Is.EqualTo(5));
    }

    /// <summary>
    /// The file's time says which save is newer. Two saves can fall into one tick of the clock (seen on Windows), and the
    /// clock can be set back: the last save must look newer then, too.
    /// </summary>
    /// <param name="secondsAhead">How far the time of the save before is ahead of the clock.</param>
    [TestCase(0.05)]
    [TestCase(3600)]
    public void LastSaveIsTheNewestAlsoWhenTheClockIsNot(double secondsAhead)
    {
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("bank", 4, Options);
        var before = DateTime.UtcNow.AddSeconds(secondsAhead);
        File.SetLastWriteTimeUtc(this._file, before);
        seasonSix.WriteSection("bank", 5, Options);
        Assert.That(File.GetLastWriteTimeUtc(this._file), Is.GreaterThan(before.AddTicks(-(before.Ticks % TimeSpan.TicksPerMillisecond))));
        this.Damage(deleted: true);

        var seasonNine = new HnmoStateStore(this._file);
        Assert.That(seasonNine.ReadSection<int>("bank", Options), Is.EqualTo(4), "The backup has the save before the last one.");
        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(5));
        seasonSix.WriteSection("news", 1, Options);
        Assert.That(seasonNine.ReadSection<int>("bank", Options), Is.EqualTo(5));
    }

    /// <summary>
    /// On Windows a file which another program holds open can't be replaced: after a short wait the save fails with a clear
    /// message, nothing is changed, and the next one works.
    /// </summary>
    [Test]
    [Platform(Include = "Win")]
    public void FileHeldOpenRefusesTheSaveWithAClearMessage()
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("bank", 1, Options);
        using (new FileStream(this._file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.That(() => store.WriteSection("bank", 2, Options), Throws.InstanceOf<IOException>().With.Message.Contains(Path.GetFileName(this._file)));
            Assert.That(store.ReadSection<int>("bank", Options), Is.EqualTo(1));
        }

        store.WriteSection("bank", 3, Options);
        this.AssertFile(("bank", "3"));
    }

    /// <summary>A program which starts without the file and its backup knows nothing: the running one keeps all.</summary>
    /// <param name="deleted">Whether the file is deleted instead of damaged.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ProgramStartingWithoutAnyStateDoesNotEmptyTheRunningOne(bool deleted)
    {
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("bank", 4, Options);
        seasonSix.WriteSection("guilds", 5, Options);
        this.Damage(deleted);
        File.Delete(this._file + ".bak");

        new HnmoStateStore(this._file).WriteSection("host", "nine", Options);

        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(4));
        seasonSix.WriteSection("news", 1, Options);
        this.AssertFile(("bank", "4"), ("guilds", "5"), ("host", "\"nine\""), ("news", "1"));
    }

    /// <summary>While the backup can't be read, a program with an old memory must not repair the file: the backup may be newer.</summary>
    [Test]
    public void FileIsNotRepairedWhileTheBackupCannotBeRead()
    {
        var seasonNine = new HnmoStateStore(this._file);
        seasonNine.WriteSection("bank", 1, Options);
        var seasonSix = new HnmoStateStore(this._file);
        seasonSix.WriteSection("bank", 8, Options);
        seasonSix.WriteSection("bank", 9, Options);
        this.Damage(deleted: false);

        // A folder in the backup's place can't be read as a file on any system.
        var aside = this._file + ".aside";
        File.Move(this._file + ".bak", aside);
        Directory.CreateDirectory(this._file + ".bak");
        Assert.That(() => seasonNine.WriteSection("host", 1, Options), Throws.InstanceOf<IOException>());
        var starting = new HnmoStateStore(this._file);
        Assert.That(() => starting.WriteSection("host", 1, Options), Throws.InstanceOf<IOException>());

        Directory.Delete(this._file + ".bak");
        File.Move(aside, this._file + ".bak");
        starting.WriteSection("host", 2, Options);
        this.AssertFile(("bank", "8"), ("host", "2"));
        Assert.That(seasonSix.ReadSection<int>("bank", Options), Is.EqualTo(9));
    }

    /// <summary>A file which was read while another program wrote it in place looks damaged once, not for good.</summary>
    [Test]
    public void HalfReadFileIsReadAgain()
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("bank", 1, Options);
        var good = "{\"version\":1,\"sections\":{\"bank\":2}}";
        File.WriteAllText(this._file, new string(' ', good.Length));
        var time = DateTime.UtcNow.AddSeconds(-1);
        File.SetLastWriteTimeUtc(this._file, time);
        Assert.That(store.ReadSection<int>("bank", Options), Is.EqualTo(1));

        File.WriteAllText(this._file, good);
        File.SetLastWriteTimeUtc(this._file, time);
        store.WriteSection("news", 1, Options);
        this.AssertFile(("bank", "2"), ("news", "1"));
    }

    /// <summary>Two plug-ins which a host set to one custom file keep their sections while the program runs, as before.</summary>
    [Test]
    public void SectionsOfOneCustomFileStayInTheMemory()
    {
        var store = new HnmoStateStore(Path.Combine(this._directory, "custom.json"), "guilds");
        store.WriteSection("guilds", 1, Options);
        store.WriteSection("missions", 2, Options);
        store.WriteSection("guilds", 3, Options);

        Assert.That(store.ReadSection<int>("missions", Options), Is.EqualTo(2));
        Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(3));
    }

    /// <summary>A file which can't be opened isn't replaced: it may hold newer sections of another program.</summary>
    [Test]
    [Platform("Win", Reason = "Only Windows refuses to open a file which another program holds.")]
    public void FileHeldByAnotherProgramIsNotReplaced()
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("guilds", 1, Options);
        using (new FileStream(this._file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1));
            Assert.That(() => store.WriteSection("guilds", 2, Options), Throws.InstanceOf<IOException>());
            Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1));
        }

        store.WriteSection("guilds", 3, Options);
        this.AssertFile(("guilds", "3"));
    }

    /// <summary>A file of an older version has no stamp; it is read, and the first save adds one.</summary>
    [Test]
    public void FileOfAnOlderVersionIsTakenOver()
    {
        File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"guilds\":1}}");
        var one = new HnmoStateStore(this._file);
        File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"guilds\":2}}");
        one.WriteSection("news", 3, Options);

        this.AssertFile(("guilds", "2"), ("news", "3"));
        Assert.That(File.ReadAllText(this._file), Does.StartWith("{\"version\":1,\"stamp\":\""));
    }

    /// <summary>Legacy files which are found while another program holds the lock are used, saved with the next save, and moved later.</summary>
    [Test]
    public void LegacyFilesAreNotLostWhileTheLockIsHeld()
    {
        var legacy = Path.Combine(this._directory, "guilds.json");
        File.WriteAllText(legacy, "{\"a\":1}");
        HnmoStateStore store;
        using (SharedStateFile.Lock(this._file))
        {
            store = new HnmoStateStore(this._file);
        }

        Assert.That(store.HasSection("guilds"), Is.True);
        Assert.That(File.Exists(legacy), Is.True, "It isn't in the state file yet.");

        new HnmoStateStore(this._file + ".other").WriteSection("unrelated", 1, Options);
        File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"missions\":2}}");
        store.WriteSection("news", 3, Options);
        this.AssertFile(("guilds", "{\"a\":1}"), ("missions", "2"), ("news", "3"));

        _ = new HnmoStateStore(this._file);
        Assert.That(File.Exists(legacy), Is.False);
        Assert.That(File.Exists(Path.Combine(this._directory, "old", "guilds.json")), Is.True);
    }

    /// <summary>
    /// Records which moved into the database are taken out of the file; when that can't be saved now, the program starts all
    /// the same and the next save does it. Left in the file, they would be moved again once the database has none.
    /// </summary>
    [Test]
    public void MovedRecordsLeaveTheFileWithTheNextSaveWhenItIsLocked()
    {
        var store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromMilliseconds(100) };
        store.WriteSection("guilds", 1, Options);
        store.WriteSection("missions", 1, Options);
        using (SharedStateFile.Lock(this._file))
        {
            store.WriteSectionAfterMove("guilds", 2, Options);
            store.RemoveSectionAfterMove("missions");
            Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(2));
            Assert.That(store.HasSection("missions"), Is.False);
        }

        new HnmoStateStore(this._file).WriteSection("phoneReach", 3, Options);
        Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(2), "A save of another program doesn't bring it back.");

        store.WriteSection("news", 4, Options);
        this.AssertFile(("guilds", "2"), ("news", "4"), ("phoneReach", "3"));
    }

    /// <summary>
    /// An old file taken in while the lock was busy is moved away with the first save. Left there, it would be taken in
    /// again at the next start, although its records are in the database since (old whispers were delivered twice).
    /// </summary>
    [Test]
    public void LegacyFileIsNotTakenInTwiceAfterALockedStart()
    {
        var legacy = Path.Combine(this._directory, "missions.json");
        File.WriteAllText(legacy, "{\"a\":1}");
        HnmoStateStore store;
        using (SharedStateFile.Lock(this._file))
        {
            store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromMilliseconds(100) };
            store.RemoveSectionAfterMove("missions");
        }

        store.WriteSection("news", 3, Options);
        Assert.That(File.Exists(legacy), Is.False);
        Assert.That(new HnmoStateStore(this._file).HasSection("missions"), Is.False);
    }

    /// <summary>Old files which can't be written into the state file or moved away now don't stop the program; the next save does it.</summary>
    /// <param name="blocked">What stands in the way.</param>
    [TestCase("hnmo-state.json.bak")]
    [TestCase("old")]
    public void StartGoesOnWhenLegacyFilesCannotBeMovedNow(string blocked)
    {
        File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"news\":1}}");
        var legacy = Path.Combine(this._directory, "guilds.json");
        File.WriteAllText(legacy, "{\"a\":1}");
        var obstacle = Path.Combine(this._directory, blocked);
        if (blocked == "old")
        {
            File.WriteAllText(obstacle, "a file in the place of the folder");
        }
        else
        {
            Directory.CreateDirectory(obstacle);
        }

        var store = new HnmoStateStore(this._file);
        Assert.That(store.HasSection("guilds"), Is.True);

        if (blocked == "old")
        {
            File.Delete(obstacle);
        }
        else
        {
            Directory.Delete(obstacle);
        }

        store.WriteSection("news", 2, Options);
        this.AssertFile(("guilds", "{\"a\":1}"), ("news", "2"));
        Assert.That(File.Exists(legacy), Is.False);
    }

    /// <summary>A removal which waits for the next save is saved when the section is removed once more.</summary>
    [Test]
    public void RemovingAgainSavesTheWaitingRemoval()
    {
        var store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromMilliseconds(100) };
        store.WriteSection("missions", 1, Options);
        store.WriteSection("news", 1, Options);
        using (SharedStateFile.Lock(this._file))
        {
            store.RemoveSectionAfterMove("missions");
        }

        store.RemoveSection("missions");
        this.AssertFile(("news", "1"));
    }

    /// <summary>A repair which wasn't written changes nothing: the same file, back again, doesn't undo a waiting removal.</summary>
    [Test]
    public void RepairWhichWasNotWrittenIsForgotten()
    {
        var store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromMilliseconds(100) };
        store.WriteSection("missions", 1, Options);
        store.WriteSection("news", 1, Options);
        using (SharedStateFile.Lock(this._file))
        {
            store.RemoveSectionAfterMove("missions");
        }

        var aside = this._file + ".aside";
        File.Move(this._file, aside);
        store.AddMissingSections(new Dictionary<string, JsonElement> { ["news"] = JsonSerializer.SerializeToElement(9) });
        File.Move(aside, this._file);

        Assert.That(store.HasSection("missions"), Is.False);
        store.WriteSection("news", 2, Options);
        this.AssertFile(("news", "2"));
    }

    /// <summary>A unified state file without sections is damaged, not an old file of one plug-in: nothing gets lost by it.</summary>
    /// <param name="running">Whether the program already runs when the file changes.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void StateFileWithoutSectionsIsDamaged(bool running)
    {
        var store = new HnmoStateStore(this._file, "guilds");
        store.WriteSection("guilds", 1, Options);
        store.WriteSection("news", 1, Options);
        store.WriteSection("missions", 1, Options);
        var backup = File.ReadAllText(this._file + ".bak");
        File.WriteAllText(this._file, "{}");
        if (!running)
        {
            store = new HnmoStateStore(this._file, "guilds");
            Assert.That(store.ReadSection<int>("guilds", Options), Is.EqualTo(1));
            Assert.That(store.ReadSection<int>("news", Options), Is.EqualTo(1));
            return;
        }

        store.WriteSection("news", 2, Options);
        this.AssertFile(("guilds", "1"), ("missions", "1"), ("news", "2"));
        Assert.That(File.ReadAllText(this._file + ".bak"), Is.EqualTo(backup));
    }

    /// <summary>With a lock which stays busy, only the first change waits the whole time.</summary>
    [Test]
    public void StuckLockIsWaitedForOnce()
    {
        var store = new HnmoStateStore(this._file) { LockWait = TimeSpan.FromSeconds(2) };
        store.WriteSection("news", 1, Options);
        using (SharedStateFile.Lock(this._file))
        {
            var time = Stopwatch.StartNew();
            for (var i = 0; i < 5; i++)
            {
                store.WriteSectionAfterMove("news", 2, Options);
            }

            Assert.That(time.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        }

        store.WriteSection("guilds", 1, Options);
        this.AssertFile(("guilds", "1"), ("news", "2"));
    }

    /// <summary>Paused features stay paused while the file is damaged or gone, for the game servers and for the website.</summary>
    /// <param name="deleted">Whether the file is deleted, otherwise damaged.</param>
    /// <param name="running">Whether the pause was read before; otherwise only the backup tells it.</param>
    [Test]
    public void PausedFeaturesStayPausedWithoutAGoodFile([Values] bool deleted, [Values] bool running)
    {
        var store = new HnmoStateStore(this._file);
        store.WriteSection("hostFeaturePauses", new { PauseFeatures = new[] { "discord" } }, Options);
        store.WriteSection("news", 1, Options);
        if (running)
        {
            Assert.That(LastGoodStateSection.Read(this._file, "hostFeaturePauses"), Is.Not.Null);
            File.Delete(this._file + ".bak");
        }

        this.Damage(deleted);
        var section = LastGoodStateSection.Read(this._file, "hostFeaturePauses");
        Assert.That(section?.GetProperty("PauseFeatures")[0].GetString(), Is.EqualTo("discord"));

        store.RemoveSection("hostFeaturePauses");
        Assert.That(LastGoodStateSection.Read(this._file, "hostFeaturePauses"), Is.Null, "A good file without the section counts.");
    }

    /// <summary>A store which couldn't be opened is opened anew the next time.</summary>
    [Test]
    public void GiftCodesOpenAgainWhenTheLockIsFree()
    {
        var path = Path.Combine(this._directory, "gift-codes.json");
        using (SharedStateFile.Lock(this._file))
        {
            Assert.That(() => HNMO.GameLogic.PlugIns.GiftCodes.GiftCodeStore.Open(path), Throws.InstanceOf<IOException>());
        }

        Assert.That(HNMO.GameLogic.PlugIns.GiftCodes.GiftCodeStore.Open(path).Data.IdentitySalt, Is.Not.Empty);
    }

    private static void AssertFinished(Process process)
    {
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The other program took too long.");
        }

        Assert.That(process.ExitCode, Is.Zero, error.Result);
    }

    private void Damage(bool deleted)
    {
        if (deleted)
        {
            File.Delete(this._file);
        }
        else
        {
            File.WriteAllText(this._file, "{\"version\":1,\"sections\":{\"bank\":");
        }
    }

    private void AssertFile(params (string Key, string Json)[] expected)
    {
        var sections = HnmoStateStore.TryReadSections(this._file);
        Assert.That(sections, Is.Not.Null);
        Assert.That(
            sections!.Select(section => $"{section.Key}={section.Value.GetRawText()}").Order(StringComparer.Ordinal),
            Is.EqualTo(expected.Select(section => $"{section.Key}={section.Json}").Order(StringComparer.Ordinal)));
    }

    private Process StartProbe(params string[] arguments)
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.FolderProbe", "bin", Path.GetFileName(baseDirectory), "HNMO.FolderProbe.dll"));
        Assert.That(probe, Does.Exist, "The probe program is not built.");

        var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardError = true, UseShellExecute = false };
        startInfo.ArgumentList.Add(probe);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["HNMO_DEVELOPER_HUB"] = "off";
        return Process.Start(startInfo)!;
    }

    private void WaitUntilReady(string barrier, int programs) =>
        Assert.That(
            SpinWait.SpinUntil(() => Directory.GetFiles(this._directory, Path.GetFileName(barrier) + ".ready.*").Length == programs, TimeSpan.FromMinutes(1)),
            Is.True,
            "The other programs didn't start.");
}
