// <copyright file="Chunk5FileHnmoStateStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests cross-process file locking, monotonic section timestamps, and corrupt-file quarantine in <see cref="FileHnmoStateStore"/>.</summary>
[TestFixture]
internal sealed class Chunk5FileHnmoStateStoreTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates a fresh temp directory for each test.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-state-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Removes the temp directory after each test.</summary>
    [TearDown]
    public void CleanupTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Update waits for an external exclusive lock on the .lock file before completing without losing state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrossProcessFileLockSerializesExternalHolderAsync()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var lockPath = FileHnmoStateStore.GetLockPath(statePath);
        var store = new FileHnmoStateStore();

        var externalLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var updateTask = Task.Run(() => store.Update<CounterState>(statePath, "counter", s => new CounterState { Count = (s?.Count ?? 0) + 1 }));

        await Task.Delay(60).ConfigureAwait(false);
        Assert.That(updateTask.IsCompleted, Is.False);

        await externalLock.DisposeAsync().ConfigureAwait(false);
        var result = await updateTask.ConfigureAwait(false);
        Assert.That(result.Count, Is.EqualTo(1));
        Assert.That(store.Read<CounterState>(statePath, "counter")?.Count, Is.EqualTo(1));
    }

    /// <summary>Monotonic timestamps reject stale writes and preserve newer state while advancing strictly on normal updates.</summary>
    [Test]
    public void MonotonicSectionTimestampsRejectStaleWrites()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new FileHnmoStateStore();

        Assert.That(store.TryUpdateWithTimestamp<CounterState>(statePath, "counter", 100, _ => new CounterState { Count = 10 }), Is.True);
        Assert.That(store.GetSectionTimestampUtcTicks(statePath, "counter"), Is.EqualTo(100));

        // Older timestamp is rejected without overwriting Count = 10.
        Assert.That(store.TryUpdateWithTimestamp<CounterState>(statePath, "counter", 99, _ => new CounterState { Count = 1 }), Is.False);
        Assert.That(store.Read<CounterState>(statePath, "counter")?.Count, Is.EqualTo(10));

        // Newer timestamp succeeds.
        Assert.That(store.TryUpdateWithTimestamp<CounterState>(statePath, "counter", 200, _ => new CounterState { Count = 20 }), Is.True);
        Assert.That(store.Read<CounterState>(statePath, "counter")?.Count, Is.EqualTo(20));

        // Regular Update advances strictly past 200.
        store.Update<CounterState>(statePath, "counter", _ => new CounterState { Count = 21 });
        Assert.That(store.GetSectionTimestampUtcTicks(statePath, "counter"), Is.GreaterThan(200));
    }

    /// <summary>Corrupt JSON is quarantined under .corrupt-* (excluded from valid backups) and restored from the rolling valid .bak copy.</summary>
    [Test]
    public void CorruptFileIsQuarantinedAndRestoredFromValidBackup()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new FileHnmoStateStore();

        // First write creates primary; second write creates rolling .bak with Count = 1 and updates primary to Count = 2.
        store.Update<CounterState>(statePath, "counter", _ => new CounterState { Count = 1 });
        store.Update<CounterState>(statePath, "counter", _ => new CounterState { Count = 2 });
        Assert.That(File.Exists(FileHnmoStateStore.GetBackupPath(statePath)), Is.True);

        // Corrupt the primary file.
        File.WriteAllText(statePath, "{ invalid json !!!");

        // Reading quarantines the corrupt file and restores from .bak (Count = 1).
        var recovered = store.Read<CounterState>(statePath, "counter");
        Assert.That(recovered?.Count, Is.EqualTo(1));

        var quarantined = store.ListQuarantinedFiles(statePath);
        Assert.That(quarantined, Has.Count.EqualTo(1));
        Assert.That(FileHnmoStateStore.IsQuarantinedStateFile(quarantined[0]), Is.True);
        Assert.That(FileHnmoStateStore.IsQuarantinedStateFile(statePath + ".tmp"), Is.True);
        Assert.That(FileHnmoStateStore.IsQuarantinedStateFile(statePath + ".lock"), Is.True);
        Assert.That(FileHnmoStateStore.IsQuarantinedStateFile(statePath), Is.False);
    }

    /// <summary>FileHnmoStateStore shares the unified HnmoStateStore engine and isolates per-realm save/ paths.</summary>
    [Test]
    public void UnifiedStoreIsolatesPerRealmSavePaths()
    {
        Assert.That(FileHnmoStateStore.Instance, Is.SameAs(HnmoStateStore.Shared));

        var s9 = new HnmoStateStore("s9");
        var classic = new HnmoStateStore("classic");
        var s6 = new HnmoStateStore("s6");

        var s9Path = s9.ResolvePath("hnmo-state.json");
        var classicPath = classic.ResolvePath("hnmo-state.json");
        var s6Path = s6.ResolvePath("hnmo-state.json");

        Assert.That(s9Path, Does.Contain(Path.Combine("save", "s9", "hnmo-state.json")));
        Assert.That(classicPath, Does.Contain(Path.Combine("save", "classic", "hnmo-state.json")));
        Assert.That(s9Path, Is.Not.EqualTo(classicPath));
        Assert.That(s9Path, Is.Not.EqualTo(s6Path));
        Assert.That(classicPath, Is.Not.EqualTo(s6Path));
    }

    /// <summary>Updating a typed section preserves unknown sibling sections and unknown JSON fields inside the section.</summary>
    [Test]
    public void UpdatePreservesUnknownFieldsAndSiblingSections()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        File.WriteAllText(
            statePath,
            """
            {
              "counter": { "count": 5, "unknownField": "keep-me", "nestedUnknown": { "flag": true } },
              "unknownSibling": { "note": "untouched" }
            }
            """);

        var store = new HnmoStateStore();
        store.Update<CounterState>(statePath, "counter", s => new CounterState { Count = (s?.Count ?? 0) + 1 });

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(statePath))!.AsObject();
        Assert.That(root["counter"]!["count"]!.GetValue<int>(), Is.EqualTo(6));
        Assert.That(root["counter"]!["unknownField"]!.GetValue<string>(), Is.EqualTo("keep-me"));
        Assert.That(root["counter"]!["nestedUnknown"]!["flag"]!.GetValue<bool>(), Is.True);
        Assert.That(root["unknownSibling"]!["note"]!.GetValue<string>(), Is.EqualTo("untouched"));
    }

    /// <summary>A transient IOException / sharing violation does not quarantine a valid state file.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TransientIoExceptionDoesNotQuarantineValidFileAsync()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new HnmoStateStore();
        store.Update<CounterState>(statePath, "counter", _ => new CounterState { Count = 42 });

        await using (var exclusiveHandle = new FileStream(statePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => store.Read<CounterState>(statePath, "counter"));
        }

        Assert.That(File.Exists(statePath), Is.True);
        Assert.That(store.ListQuarantinedFiles(statePath), Is.Empty);
        Assert.That(store.Read<CounterState>(statePath, "counter")?.Count, Is.EqualTo(42));
    }

    private sealed class CounterState
    {
        public int Count { get; set; }
    }
}
