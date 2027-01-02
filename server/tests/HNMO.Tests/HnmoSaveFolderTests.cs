// <copyright file="HnmoSaveFolderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>
/// <see cref="HnmoSaveFolder"/>: every runtime state file lives in the HNMO folder's <c>save</c> folder, and the files
/// older versions wrote into the <c>server</c> folder are moved there once, merged, with copies in <c>save/old/</c>.
/// </summary>
[TestFixture]
public class HnmoSaveFolderTests
{
    /// <summary>The time of a start: 01:00 UTC, 12:00 in Sydney (summer time).</summary>
    private static readonly DateTime Now = new(2026, 11, 27, 1, 0, 0, DateTimeKind.Utc);

    private string _root = string.Empty;

    private string _server = string.Empty;

    private string _save = string.Empty;

    private HnmoSaveFolder _folder = null!;

    /// <summary>Creates an HNMO folder with an empty <c>server</c> and <c>save</c> folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-save-folder-{Guid.NewGuid():N}");
        this._server = Path.Combine(this._root, "server");
        this._save = Path.Combine(this._root, "save");
        Directory.CreateDirectory(this._server);
        Directory.CreateDirectory(this._save);
        this._folder = new HnmoSaveFolder(this._save, [this._server], this._server);
    }

    /// <summary>Deletes the folder.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    /// <summary>The configured paths of the plug-ins all lead into the save folder; an absolute path elsewhere stays.</summary>
    [Test]
    public void ConfiguredPathsLeadIntoTheSaveFolder()
    {
        var admin = Path.Combine(this._root, "elsewhere", "my-state.json");
        Assert.Multiple(() =>
        {
            Assert.That(this.Resolve("hnmo-state.json", "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-state.json")));
            Assert.That(this.Resolve("save/hnmo-state.json", "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-state.json")));
            Assert.That(this.Resolve("save/hnmo-escrow.json", "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-escrow.json")));
            Assert.That(this.Resolve("../save/onboarding.json", "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-state.json")));
            Assert.That(this.Resolve(Path.Combine(this._server, "save", "hnmo-state.json"), "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-state.json")));
            Assert.That(this.Resolve(Path.Combine(this._server, "gift-codes.json"), "s6"), Is.EqualTo(Path.Combine(this._save, "hnmo-state.json")));
            Assert.That(this.Resolve(admin, "s6"), Is.EqualTo(admin));
            Assert.That(this.Resolve(Path.Combine(this._server, "custom.json"), "s6"), Is.EqualTo(Path.Combine(this._server, "custom.json")), "an absolute path an admin chose stays");
            Assert.That(this._folder.MapPath("hnmo-worlds.json"), Is.EqualTo(Path.Combine(this._save, "hnmo-worlds.json")));
        });
    }

    /// <summary>In the tidy 1.1.0 layout (<c>&lt;root&gt;/app/server/</c>), default <c>../save/…</c> paths resolve into <c>&lt;root&gt;/save/</c>, not <c>&lt;root&gt;/app/save/</c>.</summary>
    [Test]
    public void TidyLayoutParentSavePathsLeadIntoRootSaveFolder()
    {
        var tidyRoot = Path.Combine(this._root, "tidy");
        var tidyServer = Path.Combine(tidyRoot, "app", "server");
        var tidySave = Path.Combine(tidyRoot, "save");
        Directory.CreateDirectory(tidyServer);
        Directory.CreateDirectory(tidySave);
        var tidyFolder = new HnmoSaveFolder(tidySave, [tidyServer], tidyServer);

        Assert.Multiple(() =>
        {
            Assert.That(
                HnmoStateStore.ResolveStateFilePath("../save/gift-codes.json", tidyFolder, "s6", splitSeasonSix: false),
                Is.EqualTo(Path.Combine(tidySave, "hnmo-state.json")));
            Assert.That(
                HnmoStateStore.ResolveStateFilePath("../save/hnmo-state.json", tidyFolder, "s6", splitSeasonSix: false),
                Is.EqualTo(Path.Combine(tidySave, "hnmo-state.json")));
            Assert.That(
                HnmoStateStore.ResolveStateFilePath("../save/onboarding.json", tidyFolder, "s9", splitSeasonSix: false),
                Is.EqualTo(Path.Combine(tidySave, "s9", "hnmo-state.json")));
            Assert.That(
                tidyFolder.MapPath("../save"),
                Is.EqualTo(tidySave));
            Assert.That(
                tidyFolder.MapPath("../save/custom-file.json"),
                Is.EqualTo(Path.Combine(tidySave, "custom-file.json")));
            Assert.That(
                Directory.Exists(Path.Combine(tidyRoot, "app", "save")),
                Is.False);
        });
    }

    /// <summary>Files that 1.0.9 wrote directly under <c>&lt;program&gt;/save/</c> are taken into <c>&lt;root&gt;/save/</c> once.</summary>
    [Test]
    public void MoveOldStateFilesTakesProgramSaveJsonFilesOnce()
    {
        var tidyRoot = Path.Combine(this._root, "tidy-migrate");
        var tidyServer = Path.Combine(tidyRoot, "app", "server");
        var tidyProgramSave = Path.Combine(tidyServer, "save");
        var tidySave = Path.Combine(tidyRoot, "save");
        Directory.CreateDirectory(tidyProgramSave);
        Directory.CreateDirectory(tidySave);

        string[] files =
        [
            "engagement-admin-settings.json",
            "custom-invasion-state-s6-1.json",
            "party-voice.json",
            "host-block-state.json",
        ];
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(tidyProgramSave, file), "{\"migrated\":true}");
        }

        var tidyFolder = new HnmoSaveFolder(tidySave, [tidyServer], tidyServer);
        var first = tidyFolder.MoveOldStateFiles("s6", Now);
        var second = tidyFolder.MoveOldStateFiles("s6", Now);

        Assert.Multiple(() =>
        {
            Assert.That(first, Has.Count.GreaterThanOrEqualTo(files.Length));
            Assert.That(second, Is.Empty);
            foreach (var file in files)
            {
                Assert.That(File.Exists(Path.Combine(tidySave, file)), Is.True, file);
                Assert.That(File.Exists(Path.Combine(tidySave, HnmoSaveFolder.OldDirectoryName, "server", "save", file)), Is.True, $"old copy of {file}");
            }
        });
    }

    /// <summary>Season 9 and the Arena keep their files in <c>save/s9/</c> and <c>save/arena/</c>.</summary>
    [Test]
    public void SeasonNineAndTheArenaKeepTheirOwnFolders()
    {
        Assert.Multiple(() =>
        {
            Assert.That(this.Resolve("hnmo-state.json", "s9"), Is.EqualTo(Path.Combine(this._save, "s9", "hnmo-state.json")));
            Assert.That(this.Resolve("save/hnmo-qol.json", "s9"), Is.EqualTo(Path.Combine(this._save, "s9", "hnmo-qol.json")));
            Assert.That(this.Resolve("hnmo-state.json", "arena"), Is.EqualTo(Path.Combine(this._save, "arena", "hnmo-state.json")));
            Assert.That(this.Resolve(this.Resolve("hnmo-state.json", "s9")!, "s9"), Is.EqualTo(Path.Combine(this._save, "s9", "hnmo-state.json")), "resolving twice changes nothing");
        });
    }

    /// <summary>A fresh install writes its state into the save folder and nothing into the server folder.</summary>
    [Test]
    public void AFreshInstallWritesIntoTheSaveFolder()
    {
        Assert.That(this._folder.MoveOldStateFiles("s6", Now), Is.Empty);

        var store = new HnmoStateStore(this.Resolve("hnmo-state.json", "s6")!);
        store.WriteSection("jewelBank", new { accounts = 1 }, new JsonSerializerOptions());

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(this._save, "hnmo-state.json")), Is.True);
            Assert.That(Directory.GetFiles(this._server, "*", SearchOption.AllDirectories), Is.Empty);
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved.json")), Is.False, "nothing was taken, so no marker");
        });
    }

    /// <summary>
    /// The state of an older version in <c>server/</c> and <c>server/save/</c> is taken into the save folder: sections
    /// only the old file has are taken, sections both have keep the save folder's, every original is copied to
    /// <c>save/old/</c> and stays where it is (for an older version after a rollback), a marker is written, and a
    /// second start changes nothing.
    /// </summary>
    [Test]
    public void AnOlderInstallIsTakenOnceAndNothingIsLost()
    {
        WriteState(Path.Combine(this._save, "hnmo-state.json"), new() { ["onboarding"] = "new", ["antiCheat"] = "save" });
        WriteState(Path.Combine(this._server, "hnmo-state.json"), new() { ["jewelBank"] = "server", ["onboarding"] = "old" });
        WriteState(Path.Combine(this._server, "save", "hnmo-state.json"), new() { ["gmPermissions"] = "server-save", ["jewelBank"] = "server-save" });
        WriteState(Path.Combine(this._server, "save", "hnmo-escrow.json"), new() { ["escrow"] = "contracts" });
        File.WriteAllText(Path.Combine(this._server, "hnmo-worlds.json"), """[{"id":1}]""");
        var serverFiles = Snapshot(this._server);

        var log = this._folder.MoveOldStateFiles("s6", Now);

        var merged = ReadState(Path.Combine(this._save, "hnmo-state.json"));
        var marker = JsonNode.Parse(File.ReadAllText(Path.Combine(this._save, "old", "server-moved.json")))!;
        Assert.Multiple(() =>
        {
            Assert.That(merged["onboarding"], Is.EqualTo("new"), "a section both have keeps the save folder's");
            Assert.That(merged["antiCheat"], Is.EqualTo("save"));
            Assert.That(merged["jewelBank"], Is.EqualTo("server"), "server/hnmo-state.json is merged before server/save/hnmo-state.json");
            Assert.That(merged["gmPermissions"], Is.EqualTo("server-save"));
            Assert.That(ReadState(Path.Combine(this._save, "hnmo-escrow.json"))["escrow"], Is.EqualTo("contracts"));
            Assert.That(File.ReadAllText(Path.Combine(this._save, "hnmo-worlds.json")), Is.EqualTo("""[{"id":1}]"""));
            Assert.That(Snapshot(this._server), Is.EqualTo(serverFiles), "the originals stay as they were");
            Assert.That(ReadState(Path.Combine(this._save, "old", "server", "hnmo-state.json"))["onboarding"], Is.EqualTo("old"));
            Assert.That(ReadState(Path.Combine(this._save, "old", "server", "save", "hnmo-state.json"))["jewelBank"], Is.EqualTo("server-save"));
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server", "save", "hnmo-escrow.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server", "hnmo-worlds.json")), Is.True);
            Assert.That(marker["movedAtUtc"]!.GetValue<string>(), Does.StartWith("2026-11-27T01:00:00"));
            Assert.That(marker["movedAtSydney"]!.GetValue<string>(), Is.EqualTo("2026-11-27 12:00:00"));
            Assert.That(marker["files"]!.AsArray(), Has.Count.EqualTo(4));
            Assert.That(log, Has.Some.Contains("Section 'jewelBank': taken from"));
            Assert.That(log, Has.Some.Contains("Section 'onboarding': kept the one of"));
            Assert.That(log, Has.Some.Contains("Section 'jewelBank': kept the one of"));
            Assert.That(log.Count(l => l.Contains("are no longer used", StringComparison.Ordinal)), Is.EqualTo(1));
        });

        var before = Snapshot(this._root);
        Assert.Multiple(() =>
        {
            Assert.That(this._folder.MoveOldStateFiles("s6", Now.AddHours(1)), Is.Empty);
            Assert.That(Snapshot(this._root), Is.EqualTo(before), "a second start changes nothing");
        });
    }

    /// <summary>
    /// After the marker, a server folder file an older version changed (after a rollback) is never merged again.
    /// </summary>
    [Test]
    public void AServerFileChangedAfterTheMarkerIsNotMergedAgain()
    {
        WriteState(Path.Combine(this._server, "hnmo-state.json"), new() { ["jewelBank"] = "server" });
        this._folder.MoveOldStateFiles("s6", Now);

        WriteState(Path.Combine(this._server, "hnmo-state.json"), new() { ["jewelBank"] = "rolled-back", ["missions"] = "rolled-back" });
        WriteState(Path.Combine(this._server, "save", "hnmo-qol.json"), new() { ["qol"] = "rolled-back" });

        Assert.Multiple(() =>
        {
            Assert.That(this._folder.MoveOldStateFiles("s6", Now.AddDays(1)), Is.Empty);
            Assert.That(ReadState(Path.Combine(this._save, "hnmo-state.json")), Is.EqualTo(new Dictionary<string, string> { ["jewelBank"] = "server" }));
            Assert.That(File.Exists(Path.Combine(this._save, "hnmo-qol.json")), Is.False);
        });
    }

    /// <summary>The database logs exported into <c>server/save/archives/</c> are copied to <c>save/archives/</c>.</summary>
    [Test]
    public void ExportedDatabaseLogsAreCopied()
    {
        var archives = Path.Combine(this._server, "save", "archives");
        Directory.CreateDirectory(archives);
        File.WriteAllText(Path.Combine(archives, "db-logs-2026-10-01.json.gz"), "old export");
        Directory.CreateDirectory(Path.Combine(this._save, "archives"));
        File.WriteAllText(Path.Combine(this._save, "archives", "db-logs-2026-11-01.json.gz"), "new export");
        File.WriteAllText(Path.Combine(archives, "db-logs-2026-11-01.json.gz"), "same name");

        this._folder.MoveOldStateFiles("s6", Now);

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(Path.Combine(this._save, "archives", "db-logs-2026-10-01.json.gz")), Is.EqualTo("old export"));
            Assert.That(File.ReadAllText(Path.Combine(this._save, "archives", "db-logs-2026-11-01.json.gz")), Is.EqualTo("new export"), "the save folder's file is kept");
            Assert.That(File.Exists(Path.Combine(archives, "db-logs-2026-10-01.json.gz")), Is.True);
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved.json")), Is.True);
        });
    }

    /// <summary>Season 9 and the Arena take their own folders only, into <c>save/s9/</c> and <c>save/arena/</c>, each with its own marker.</summary>
    [Test]
    public void SeasonNineAndTheArenaTakeTheirOwnFiles()
    {
        WriteState(Path.Combine(this._server, "hnmo-state.json"), new() { ["jewelBank"] = "s6" });
        WriteState(Path.Combine(this._server, "s9", "hnmo-state.json"), new() { ["jewelBank"] = "s9" });
        WriteState(Path.Combine(this._server, "save", "s9", "hnmo-qol.json"), new() { ["qol"] = "s9" });
        WriteState(Path.Combine(this._server, "arena", "hnmo-state.json"), new() { ["arena"] = "arena" });

        this._folder.MoveOldStateFiles("s9", Now);
        Assert.Multiple(() =>
        {
            Assert.That(ReadState(Path.Combine(this._save, "s9", "hnmo-state.json"))["jewelBank"], Is.EqualTo("s9"));
            Assert.That(ReadState(Path.Combine(this._save, "s9", "hnmo-qol.json"))["qol"], Is.EqualTo("s9"));
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server", "s9", "hnmo-state.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved-s9.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(this._save, "hnmo-state.json")), Is.False, "Season 6.3's file is left to its own program");
            Assert.That(File.Exists(Path.Combine(this._save, "arena", "hnmo-state.json")), Is.False);
        });

        this._folder.MoveOldStateFiles("arena", Now);
        this._folder.MoveOldStateFiles("s6", Now);
        Assert.Multiple(() =>
        {
            Assert.That(ReadState(Path.Combine(this._save, "arena", "hnmo-state.json"))["arena"], Is.EqualTo("arena"));
            Assert.That(ReadState(Path.Combine(this._save, "hnmo-state.json"))["jewelBank"], Is.EqualTo("s6"));
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved-arena.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved.json")), Is.True);
        });
    }

    /// <summary>A save folder inside the program folder (a build run from source) is not moved into itself.</summary>
    [Test]
    public void ASaveFolderInsideTheProgramFolderStays()
    {
        var inner = Path.Combine(this._server, "save");
        WriteState(Path.Combine(inner, "hnmo-state.json"), new() { ["jewelBank"] = "inner" });
        var folder = new HnmoSaveFolder(inner, [this._server], this._server);

        Assert.Multiple(() =>
        {
            Assert.That(folder.MoveOldStateFiles("s6", Now), Is.Empty);
            Assert.That(ReadState(Path.Combine(inner, "hnmo-state.json"))["jewelBank"], Is.EqualTo("inner"));
            Assert.That(folder.MapPath("save/hnmo-state.json"), Is.EqualTo(Path.Combine(inner, "hnmo-state.json")));
        });
    }

    /// <summary>When an old copy already exists in save/old/, a unique filename is used instead of overwriting.</summary>
    [Test]
    public void OldCopyUsesUniqueNameWhenDestinationExists()
    {
        var existingOld = Path.Combine(this._save, "old", "server", "hnmo-state.json");
        WriteState(existingOld, new() { ["jewelBank"] = "prior-old" });
        WriteState(Path.Combine(this._server, "hnmo-state.json"), new() { ["jewelBank"] = "new-old" });

        this._folder.MoveOldStateFiles("s6", Now);

        Assert.Multiple(() =>
        {
            Assert.That(ReadState(existingOld)["jewelBank"], Is.EqualTo("prior-old"));
            Assert.That(ReadState(Path.Combine(this._save, "old", "server", "hnmo-state.1.json"))["jewelBank"], Is.EqualTo("new-old"));
        });
    }

    /// <summary>A parse error during legacy merge aborts without writing the moved marker.</summary>
    [Test]
    public void ParseErrorAbortsWithoutWritingMarker()
    {
        WriteState(Path.Combine(this._save, "hnmo-state.json"), new() { ["onboarding"] = "save" });
        Directory.CreateDirectory(this._server);
        File.WriteAllText(Path.Combine(this._server, "hnmo-state.json"), "{ invalid json");

        var log = this._folder.MoveOldStateFiles("s6", Now);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(this._save, "old", "server-moved.json")), Is.False);
            Assert.That(log, Has.Some.Contains("Could not parse state file"));
        });
    }

    private static void WriteState(string path, Dictionary<string, string> sections)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var document = new JsonObject { ["version"] = 1, ["sections"] = new JsonObject(sections.Select(s => KeyValuePair.Create(s.Key, (JsonNode?)JsonValue.Create(s.Value)))) };
        File.WriteAllText(path, document.ToJsonString());
    }

    private static Dictionary<string, string> ReadState(string path) =>
        HnmoStateStore.TryReadSections(path)!.ToDictionary(s => s.Key, s => s.Value.GetString()!);

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

    /// <summary>Next to a Shared Host, Season 6.3 keeps its state in <c>save/s6</c>, where the split copies it; the Shared Host keeps the old file.</summary>
    [Test]
    public void SplitSeasonSixHasItsOwnStateFile()
    {
        var shared = this.Resolve(HnmoStateStore.StateFileName, HnmoSeasonInstance.SeasonSix)!;
        var split = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName, this._folder, HnmoSeasonInstance.SeasonSix, splitSeasonSix: true)!;
        Assert.Multiple(() =>
        {
            Assert.That(shared, Is.EqualTo(Path.Combine(this._folder.Directory, HnmoStateStore.StateFileName)));
            Assert.That(split, Is.EqualTo(Path.Combine(this._folder.Directory, "s6", HnmoStateStore.StateFileName)));
            Assert.That(HnmoStateStore.ResolveStateFilePath(split, this._folder, HnmoSeasonInstance.SeasonSix, splitSeasonSix: true), Is.EqualTo(split), "never twice");
            Assert.That(HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName, this._folder, HnmoSeasonInstance.SeasonNine, splitSeasonSix: true), Is.EqualTo(this.Resolve(HnmoStateStore.StateFileName, HnmoSeasonInstance.SeasonNine)));
        });
    }

    private string? Resolve(string path, string season) => HnmoStateStore.ResolveStateFilePath(path, this._folder, season);
}
