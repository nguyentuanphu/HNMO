// <copyright file="DataUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests.Updates;

using System.IO;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for the updates of the data. Most cases come from the specification.</summary>
[TestFixture]
internal sealed class DataUpdateTests : IProgress<(Guid CurrentUpdatingKey, bool IsCompleted)>
{
    private static readonly JsonElement Cases = JsonDocument.Parse(ReadFile("cases.json")).RootElement;

    private InMemoryPersistenceContextProvider _storage = null!;
    private PlugInManager _plugIns = null!;
    private DataUpdateService _service = null!;
    private List<string> _log = null!;

    /// <summary>Makes an empty database.</summary>
    [SetUp]
    public void SetUp()
    {
        this._log = [];
        this._storage = new();
        this._plugIns = new(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        this._service = new(SaveRecorder.Create<IPersistenceContextProvider>(this._storage, this._log), this._plugIns);
        this._service.UpdatesInstalled += () =>
        {
            this._log.Add("event:UpdatesInstalled");
            return default;
        };
    }

    /// <inheritdoc />
    public void Report((Guid CurrentUpdatingKey, bool IsCompleted) value) => this._log.Add($"progress:({value.CurrentUpdatingKey}, {(value.IsCompleted ? "true" : "false")})");

    /// <summary>Which updates can be installed, in which order, and which error there is.</summary>
    /// <param name="id">The case.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(GetCases), new object[] { "OrderByDependencies" })]
    [TestCaseSource(nameof(GetCases), new object[] { "DetermineAvailableUpdatesAsync" })]
    [TestCaseSource(nameof(GetCases), new object[] { "DetermineMandatoryUpdatesAsync" })]
    public async Task OrderAsync(string id)
    {
        var (input, expected) = GetCase(id);
        await this.StoreAsync("season6", input).ConfigureAwait(false);
        this.Register(ReadUpdates(input, "pending").Concat(ReadUpdates(input, "availableStrategies")));
        var mandatoryOnly = expected.TryGetProperty("mandatoryKeys", out var keys);
        if (!mandatoryOnly && !expected.TryGetProperty("availableKeys", out keys))
        {
            keys = expected.GetProperty("orderedKeys");
        }

        if (GetError(expected) is { } error)
        {
            Assert.That(async () => await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), error);
            return;
        }

        var result = mandatoryOnly ? await this._service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false) : await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false);
        Assert.That(result.Select(x => x.Key), Is.EqualTo(keys.EnumerateArray().Select(x => x.GetGuid())));
    }

    /// <summary>Of several notes about an update the highest version and the last time count.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InstalledUpdatesAsync()
    {
        var (input, expected) = GetCase("DSV-12");
        await this.StoreAsync("season6", input).ConfigureAwait(false);
        var result = await this._service.GetInstalledUpdatesAsync().ConfigureAwait(false);
        var installed = expected.GetProperty("installedUpdates").EnumerateObject().ToDictionary(x => Guid.Parse(x.Name), x => (x.Value.GetProperty("version").GetInt32(), x.Value.GetProperty("installedAt").GetDateTime()));
        Assert.That(result, Is.EquivalentTo(installed));
    }

    /// <summary>What a new database runs, notes and leaves open.</summary>
    /// <param name="id">The case.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(GetCases), new object[] { "InstallAsync" })]
    public async Task NewDatabaseAsync(string id)
    {
        var (input, expected) = GetCase(id);
        using var context = this._storage.CreateNewContext();
        var updates = ReadUpdates(input, "updates").ToList();
        if (GetError(expected) is { } error)
        {
            Assert.That(async () => await NewDatabaseUpdates.InstallAsync(context, new(), updates).ConfigureAwait(false), error);
            return;
        }

        await NewDatabaseUpdates.InstallAsync(context, new(), updates).ConfigureAwait(false);
        var notes = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList();
        Assert.That(this._log, Is.EqualTo(expected.GetProperty("executedKeys").EnumerateArray().Select(x => $"apply:{x.GetGuid()}")));
        Assert.That(notes.Select(x => (x.Key, x.Version)), Is.EquivalentTo(expected.GetProperty("markedInstalledKeysWithVersion").EnumerateObject().Select(x => (Guid.Parse(x.Name), x.Value.GetInt32()))));
        Assert.That(notes.Select(x => x.InstalledAt), Has.None.Null);
    }

    /// <summary>What happens when updates are installed.</summary>
    /// <param name="id">The case.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(GetCases), new object[] { "ApplyUpdatesAsync" })]
    public async Task ApplyAsync(string id)
    {
        var (input, expected) = GetCase(id);
        await this.StoreAsync(null, input, false).ConfigureAwait(false);
        var updates = ReadUpdates(input, "updates").ToList();
        var error = GetError(expected);
        Assert.That(() => this._service.ApplyUpdatesAsync(updates, this), error ?? Throws.Nothing);
        if (expected.TryGetProperty("callSequence", out var calls))
        {
            Assert.That(this._log.Select(x => x == "save" ? "saveChanges" : x), Is.EqualTo(calls.EnumerateArray().Select(x => x.GetString())));
        }

        var blocked = expected.TryGetProperty("blockedUpdates", out var all) ? all.EnumerateArray().Select(x => (x.GetProperty("updateName").GetString(), x.GetProperty("report").GetString(), x.GetProperty("message").GetString())).ToList() : null;
        Assert.That(this._service.BlockedUpdates, Has.Count.EqualTo(blocked?.Count ?? (expected.TryGetProperty("blockedUpdatesCount", out var count) ? count.GetInt32() : 0)));
        if (blocked is not null)
        {
            Assert.That(this._service.BlockedUpdates.Select(x => (x.UpdateName, x.Report, x.Message)), Is.EqualTo(blocked));
        }

        if (expected.TryGetProperty("installedKeysAfterRun", out var installed) || expected.TryGetProperty("v1ParityInstalledKeys", out installed))
        {
            Assert.That((await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(installed.EnumerateArray().Select(x => x.GetGuid())));
        }

        var expectedStateKey = error is null && this._log.Contains("save") ? "season6" : null;
        Assert.That((await this.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).SingleOrDefault()?.InitializationKey, Is.EqualTo(expectedStateKey));
    }

    /// <summary>Without updates only the end is told, and the last blocked ones are forgotten.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingToInstallAsync()
    {
        await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        await this._service.ApplyUpdatesAsync([new FakeUpdate(Guid.NewGuid(), []) { Error = new ConfigurationUpdateBlockedException("A", "B") }], this).ConfigureAwait(false);
        var before = this._service.BlockedUpdates;
        this._log.Clear();
        await this._service.ApplyUpdatesAsync([], this).ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(new[] { $"progress:({Guid.Empty}, true)", "event:UpdatesInstalled" }));
        Assert.That((before.Count, this._service.BlockedUpdates.Count), Is.EqualTo((1, 0)));
    }

    /// <summary>The check and the update get the stored configuration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CheckGetsTheConfigurationAsync()
    {
        await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        var update = new FakeUpdateWithCheck(Guid.NewGuid(), []);
        await this._service.ApplyUpdatesAsync([update], this).ConfigureAwait(false);
        Assert.That(update.Checked?.Configuration, Is.SameAs((await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single()));
        Assert.That(update.Checked?.Provider, Is.InstanceOf<SaveRecorder>());
    }

    /// <summary>What is wrong ends the installation before something happens.</summary>
    /// <param name="mistake">The mistake.</param>
    /// <param name="error">The type of the error.</param>
    /// <returns>The task.</returns>
    [TestCase("no configuration", typeof(InvalidOperationException))]
    [TestCase("same key", typeof(ArgumentException))]
    [TestCase("missing", typeof(MissingUpdateDependencyException))]
    public async Task ImpossibleAsync(string mistake, Type error)
    {
        if (mistake != "no configuration")
        {
            await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        }

        var key = Guid.NewGuid();
        FakeUpdate[] updates = [new(key, this._log), new(mistake == "same key" ? key : Guid.NewGuid(), this._log) { DependsOn = mistake == "missing" ? [Guid.NewGuid()] : [] }];
        Assert.That(() => this._service.ApplyUpdatesAsync(updates, this), Throws.TypeOf(error));
        Assert.That(this._log, Is.Empty);
    }

    /// <summary>When an update can't be saved, the others don't run.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedSaveAsync()
    {
        await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        this._service = new(SaveRecorder.Create<IPersistenceContextProvider>(this._storage, this._log, false), this._plugIns);
        var key = Guid.NewGuid();
        Assert.That(() => this._service.ApplyUpdatesAsync([new FakeUpdate(key, this._log), new FakeUpdate(Guid.NewGuid(), this._log) { UpdatedAt = DateTime.MaxValue }], this), Throws.InvalidOperationException);
        Assert.That(this._log, Is.EqualTo(new[] { $"progress:({key}, false)", $"apply:{key}", "save" }));
    }

    /// <summary>The version of the game is stored, or follows from the oldest known client.</summary>
    /// <param name="stored">The stored key, or - if there is no state, or ? if it's empty.</param>
    /// <param name="clients">The clients.</param>
    /// <param name="expected">The key, or the error.</param>
    /// <returns>The task.</returns>
    [TestCase("0.97d", "6.3", "0.97d")]
    [TestCase("SEASON6", "0.97", "season6")]
    [TestCase("-", "106.3 6.3", "season6")]
    [TestCase("-", "106.3 0.97", "0.97d")]
    [TestCase("-", "0.95", "0.95d")]
    [TestCase("-", "0.75", "0.75")]
    [TestCase("?", "6.3 0.75", "0.75")]
    [TestCase("?", "0.96 6.3", "season6")]
    [TestCase("-", "", "!No data installed")]
    [TestCase("?", "106.3 6.4", "!Unknown client version: Client 6.4.")]
    public async Task VersionOfTheGameAsync(string stored, string clients, string expected)
    {
        using (var context = this._storage.CreateNewContext())
        {
            if (stored != "-")
            {
                context.CreateNew<ConfigurationUpdateState>().InitializationKey = stored == "?" ? null : stored;
            }

            foreach (var parts in clients.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('.')))
            {
                var client = context.CreateNew<GameClientDefinition>();
                (client.Season, client.Episode, client.Description) = (byte.Parse(parts[0]), byte.Parse(parts[1]), $"Client {parts[0]}.{parts[1]}");
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        if (expected[0] == '!')
        {
            Assert.That(async () => await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), Throws.TypeOf<InvalidOperationException>().With.Message.EqualTo(expected[1..]));
            return;
        }

        string[] keys = ["season6", "0.97d", "0.95d", "0.75"];
        this.Register(keys.Select(x => new FakeUpdate(Guid.NewGuid(), this._log) { DataInitializationKey = x }));
        Assert.That((await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).Select(x => x.DataInitializationKey), Is.EqualTo(new[] { expected }));
    }

    /// <summary>A database from another server can have notes of updates which aren't there. They stay, and are no error.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownNotesStayAsync()
    {
        var update = new FakeUpdate(Guid.NewGuid(), this._log) { DataInitializationKey = "season6" };
        this.Register([update]);
        var unknown = Guid.NewGuid();
        using (var context = this._storage.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            context.CreateNew<ConfigurationUpdateState>().InitializationKey = "season6";
            var note = context.CreateNew<ConfigurationUpdate>();
            (note.Key, note.Version, note.InstalledAt) = (unknown, 3, DateTime.UnixEpoch);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var pending = await this._service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(pending, Is.EqualTo(new[] { update }));
        await this._service.ApplyUpdatesAsync(pending, this).ConfigureAwait(false);
        var notes = await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false);
        Assert.That(notes.Select(x => (x.Key, x.Version)), Is.EquivalentTo(new[] { (unknown, 3), (update.Key, 1) }));
        Assert.That(await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>An update which only has what it must have gets the usual values, too.</summary>
    [Test]
    public void UsualValuesWithoutBase()
    {
        IConfigurationUpdatePlugIn update = new SmallUpdate();
        Assert.That((update.UpdatedAt, update.RunsOnNewDatabase, update.Version, update.DependsOn.Count()), Is.EqualTo((DateTime.UnixEpoch, false, 1, 0)));
    }

    /// <summary>The base writes what was installed into the note which is there, or into a new one.</summary>
    /// <param name="installedBefore">The version before, if there is a note.</param>
    /// <param name="isInstalled">Whether the note says that it's installed.</param>
    /// <returns>The task.</returns>
    [TestCase(1, true)]
    [TestCase(1, false)]
    [TestCase(null, false)]
    public async Task NoteOfTheBaseAsync(int? installedBefore, bool isInstalled)
    {
        var update = new UpdateForSeasonSix();
        using var context = this._storage.CreateNewContext();
        context.CreateNew<ConfigurationUpdate>().Key = Guid.NewGuid();
        if (installedBefore is { } version)
        {
            var old = context.CreateNew<ConfigurationUpdate>();
            (old.Key, old.Version, old.InstalledAt) = (update.Key, version, isInstalled ? new DateTime(2026, 8, 8, 0, 0, 0, DateTimeKind.Utc) : null);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        var start = DateTime.UtcNow;
        await update.ApplyUpdateAsync(context, context.CreateNew<GameConfiguration>()).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        var note = (await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(x => x.Key == new Guid("0C40D2A2-96BE-4703-BE10-D0F6A0C2A8C2") && x.InstalledAt is not null);
        Assert.Multiple(() =>
        {
            Assert.That(update.InstalledVersion, Is.EqualTo(isInstalled ? installedBefore : null));
            Assert.That((note.Version, note.CreatedAt, note.UpdatedAt), Is.EqualTo((2, update.CreatedAt, update.UpdatedAt)));
            Assert.That((note.Name.Value, note.Description.Value), Is.EqualTo((update.Name, "There were settings: False")));
            Assert.That(note.InstalledAt, Is.InRange(start, DateTime.UtcNow));
        });
    }

    /// <summary>OQ-4: blocking an update transitively skips its dependents while allowing independent updates to run.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlockedDependencySkipsTransitiveDependentsAsync()
    {
        await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        var a = new FakeUpdate(Guid.NewGuid(), this._log) { Name = "A", UpdatedAt = DateTime.UnixEpoch.AddDays(1), Error = new ConfigurationUpdateBlockedException("A", "reason") };
        var b = new FakeUpdate(Guid.NewGuid(), this._log) { Name = "B", UpdatedAt = DateTime.UnixEpoch.AddDays(2), DependsOn = [a.Key] };
        var c = new FakeUpdate(Guid.NewGuid(), this._log) { Name = "C", UpdatedAt = DateTime.UnixEpoch.AddDays(3), DependsOn = [b.Key] };
        var d = new FakeUpdate(Guid.NewGuid(), this._log) { Name = "D", UpdatedAt = DateTime.UnixEpoch.AddDays(4) };

        await this._service.ApplyUpdatesAsync([c, d, b, a], this).ConfigureAwait(false);

        Assert.That(this._service.BlockedUpdates.Select(x => x.UpdateName), Is.EqualTo(new[] { "A", "B", "C" }));
        Assert.That((await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(new[] { d.Key }));
    }

    /// <summary>OQ-5: each update iteration receives its own fresh context so partial failures never share context state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachUpdateRunsInFreshContextAsync()
    {
        await this.StoreAsync("season6", default, false).ConfigureAwait(false);
        var seenContexts = new List<IContext>();
        var first = new RecordingUpdate(Guid.NewGuid(), DateTime.UnixEpoch.AddDays(1), ctx =>
        {
            seenContexts.Add(ctx);
            throw new ConfigurationUpdateBlockedException("First", "blocked");
        });
        var second = new RecordingUpdate(Guid.NewGuid(), DateTime.UnixEpoch.AddDays(2), ctx =>
        {
            seenContexts.Add(ctx);
            var note = ctx.CreateNew<ConfigurationUpdate>();
            (note.Key, note.Version, note.InstalledAt) = (Guid.NewGuid(), 1, DateTime.UtcNow);
        });

        await this._service.ApplyUpdatesAsync([first, second], this).ConfigureAwait(false);

        Assert.That(seenContexts, Has.Count.EqualTo(2));
        Assert.That(seenContexts[0], Is.Not.SameAs(seenContexts[1]));
        Assert.That(this._service.BlockedUpdates, Has.Count.EqualTo(1));
    }

    /// <summary>OQ-6: UpdatePlugInBase selects the highest-version row whose InstalledAt is set, ignoring uninstalled rows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BaseSelectsHighestInstalledVersionIgnoringUninstalledAsync()
    {
        var update = new UpdateForSeasonSix();
        using var context = this._storage.CreateNewContext();
        var v1 = context.CreateNew<ConfigurationUpdate>();
        (v1.Key, v1.Version, v1.InstalledAt) = (update.Key, 1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var v3 = context.CreateNew<ConfigurationUpdate>();
        (v3.Key, v3.Version, v3.InstalledAt) = (update.Key, 3, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        var v5Uninstalled = context.CreateNew<ConfigurationUpdate>();
        (v5Uninstalled.Key, v5Uninstalled.Version, v5Uninstalled.InstalledAt) = (update.Key, 5, null);
        await context.SaveChangesAsync().ConfigureAwait(false);

        await update.ApplyUpdateAsync(context, context.CreateNew<GameConfiguration>()).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var rows = (await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Where(x => x.Key == update.Key).ToList();
        Assert.That(update.InstalledVersion, Is.EqualTo(3));
        Assert.That(rows, Has.Count.EqualTo(3));
        Assert.That(rows.Count(x => x.InstalledAt is null && x.Version == 5), Is.EqualTo(1));
    }

    /// <summary>OQ-7: when multiple ConfigurationUpdateState rows exist, selection is deterministically ordered by Id.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultipleUpdateStatesSelectLowestIdDeterministicallyAsync()
    {
        var lowId = new Guid("00000000-0000-0000-0000-000000000001");
        var highId = new Guid("00000000-0000-0000-0000-000000000002");
        using (var context = this._storage.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            var high = (ConfigurationUpdateState)context.CreateNewWithId(typeof(ConfigurationUpdateState), highId);
            high.InitializationKey = "0.97d";
            var low = (ConfigurationUpdateState)context.CreateNewWithId(typeof(ConfigurationUpdateState), lowId);
            low.InitializationKey = "season6";
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var available = new FakeUpdate(Guid.NewGuid(), this._log) { DataInitializationKey = "season6" };
        this.Register([available]);
        Assert.That((await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(new[] { available.Key }));
    }

    /// <summary>An update has these values if it says nothing else.</summary>
    [Test]
    public void UsualValues()
    {
        var update = new UpdateForClassic();
        Assert.That((update.UpdatedAt, update.RunsOnNewDatabase, update.Version, update.DependsOn.Count(), update.Key), Is.EqualTo((update.CreatedAt, false, 1, 0, new Guid("0C40D2A2-96BE-4703-BE10-D0F6A0C2A8C3"))));
        UpdateDependency any = update.Key;
        UpdateDependency second = (update.Key, 2);
        Assert.That((any, second), Is.EqualTo((new UpdateDependency(update.Key, null), new UpdateDependency(update.Key, 2))));
    }

    /// <summary>An attribute is only added once.</summary>
    [Test]
    public void AttributeIsAddedOnce()
    {
        using var context = this._storage.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var there = (AttributeDefinition)context.CreateNewWithId(typeof(AttributeDefinition), new Guid("11111111-1111-1111-1111-111111111111"));
        configuration.Attributes.Add(there);
        var added = new AttributeDefinition(new Guid("22222222-2222-2222-2222-222222222222"), "NewStat", "NewDesc") { MaximumValue = 250.5f };
        var update = new UpdateForSeasonSix();
        Assert.That((update.Add(context, configuration, there), update.Add(context, configuration, added), update.Add(context, configuration, added)), Is.EqualTo((false, true, false)));
        Assert.That(configuration.Attributes, Has.Count.EqualTo(2));
        var stored = configuration.Attributes.Last();
        Assert.That(stored, Is.Not.SameAs(added));
        Assert.That((stored.Id, stored.Designation, stored.Description, stored.MaximumValue), Is.EqualTo((added.Id, "NewStat", "NewDesc", 250.5f)));
    }

    /// <summary>All updates of the present server come in the same order as there, on each realm.</summary>
    /// <param name="line">The line of the realm.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OrderOfTheRealmsAsync([Range(0, 5)] int line)
    {
        var realm = ReadLines("orders.csv")[line].Split(';');
        var all = ReadLines("updates.csv").Select(x => x.Split(';')).Select(x => new FakeUpdate(Guid.Parse(x[0]), this._log)
        {
            DataInitializationKey = x[1],
            Version = int.Parse(x[2]),
            IsMandatory = bool.Parse(x[3]),
            RunsOnNewDatabase = x[4] == "isSeasonNine" ? bool.Parse(realm[2]) : bool.Parse(x[4]),
            UpdatedAt = DateTime.Parse(x[5]).ToUniversalTime(),
            DependsOn = [.. x[6].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(y => new UpdateDependency(Guid.Parse(y)))],
        }).ToList();
        Assert.That(all, Has.Count.EqualTo(271));
        await this.StoreAsync(realm[1], default, false).ConfigureAwait(false);
        this.Register(all.AsEnumerable().Reverse());
        Assert.That((await this._service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(Keys(5)));
        Assert.That((await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(Keys(6)));

        using var context = this._storage.CreateNewContext();
        var updates = all.Where(x => x.DataInitializationKey == realm[1]).ToList();
        await NewDatabaseUpdates.InstallAsync(context, new(), updates).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._log, Is.EqualTo(Keys(3).Select(x => $"apply:{x}")));
        Assert.That((await this._service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).Select(x => x.Key), Is.EqualTo(Keys(4)));
        Assert.That((await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Count, Is.EqualTo(updates.Count));

        List<Guid> Keys(int column) => [.. realm[column].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => all[int.Parse(x)].Key)];
    }

    private static IEnumerable<string> GetCases(string operation) => Cases.EnumerateArray().Where(x => x.GetProperty("operation").GetString() == operation).Select(x => x.GetProperty("id").GetString()!);

    private static (JsonElement Input, JsonElement Expected) GetCase(string id)
    {
        var result = Cases.EnumerateArray().Single(x => x.GetProperty("id").GetString() == id);
        return (result.GetProperty("input"), result.GetProperty("expected"));
    }

    private static NUnit.Framework.Constraints.IResolveConstraint? GetError(JsonElement expected)
        => expected.TryGetProperty("exception", out var error) && error.ValueKind == JsonValueKind.Object
            ? Throws.Exception.With.Property("Message").EqualTo(error.GetProperty("message").GetString()).And.Matches<Exception>(x => x.GetType().Name == error.GetProperty("type").GetString())
            : null;

    private static string ReadFile(string name)
    {
        using var reader = new StreamReader(typeof(DataUpdateTests).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private static List<string> ReadLines(string name) => [.. ReadFile(name).Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0 && x[0] != '#')];

    private IEnumerable<FakeUpdate> ReadUpdates(JsonElement input, string name)
    {
        foreach (var item in input.TryGetProperty(name, out var list) ? list.EnumerateArray() : default)
        {
            var updateName = Get(item, "name")?.GetString() ?? "Update";
            var check = Get(item, "preflightBlocksWithReport")?.GetString() is { } report ? new ConfigurationUpdateBlockedException(updateName, report) : null;
            var key = item.GetProperty("key").GetGuid();
            var isMandatory = Get(item, "isMandatory")?.GetBoolean() ?? true;
            var error = Get(item, "throwsInvalidOperation")?.GetString() is { } message ? new InvalidOperationException(message) : null;
            var version = Get(item, "version")!.Value.GetInt32();
            var runsOnNewDatabase = Get(item, "runsOnNewDatabase")?.GetBoolean() ?? false;
            var game = Get(item, "dataInitializationKey")?.GetString() ?? "season6";
            var updatedAt = item.GetProperty("updatedAt").GetDateTime();
            UpdateDependency[] needed = [.. item.GetProperty("dependsOn").EnumerateArray().Select(x => new UpdateDependency(x.GetProperty("key").GetGuid(), Get(x, "minVersion")?.GetInt32()))];
            yield return check is not null || Get(item, "implementsPreflight")?.GetBoolean() == true
                ? new FakeUpdateWithCheck(key, this._log) { Name = updateName, CheckError = check, IsMandatory = isMandatory, Version = version, UpdatedAt = updatedAt, DependsOn = needed, DataInitializationKey = game }
                : new FakeUpdate(key, this._log) { Name = updateName, Error = error, IsMandatory = isMandatory, Version = version, UpdatedAt = updatedAt, DependsOn = needed, DataInitializationKey = game, RunsOnNewDatabase = runsOnNewDatabase };
        }

        static JsonElement? Get(JsonElement item, string property) => item.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
    }

    private void Register(IEnumerable<IConfigurationUpdatePlugIn> updates)
    {
        foreach (var update in updates)
        {
            this._plugIns.RegisterPlugInAtPlugInPoint(update);
        }
    }

    private async Task StoreAsync(string? key, JsonElement input, bool withNotes = true)
    {
        using var context = this._storage.CreateNewContext();
        context.CreateNew<GameConfiguration>();
        if (key is not null)
        {
            context.CreateNew<ConfigurationUpdateState>().InitializationKey = key;
        }

        if (withNotes)
        {
            var rows = input.TryGetProperty("configurationUpdateRows", out var list)
                ? list.EnumerateArray().Select(x => (x.GetProperty("key").GetGuid(), x.GetProperty("version").GetInt32(), x.GetProperty("installedAt").ValueKind == JsonValueKind.Null ? (DateTime?)null : x.GetProperty("installedAt").GetDateTime()))
                : input.TryGetProperty("installedVersions", out var versions) ? versions.EnumerateObject().Select(x => (Guid.Parse(x.Name), x.Value.GetInt32(), (DateTime?)DateTime.UnixEpoch)) : [];
            foreach (var row in rows)
            {
                var note = context.CreateNew<ConfigurationUpdate>();
                (note.Key, note.Version, note.InstalledAt) = row;
            }
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task<List<T>> GetAsync<T>()
        where T : class
    {
        using var context = this._storage.CreateNewContext();
        return [.. await context.GetAsync<T>().ConfigureAwait(false)];
    }

    private sealed class RecordingUpdate(Guid key, DateTime updatedAt, Action<IContext> onApply) : IConfigurationUpdatePlugIn
    {
        public Guid Key => key;

        public string DataInitializationKey => "season6";

        public string Name => "Recording";

        public string Description => "Test";

        public bool IsMandatory => true;

        public DateTime CreatedAt => updatedAt;

        public DateTime UpdatedAt => updatedAt;

        public ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration)
        {
            onApply(context);
            return default;
        }
    }

    private sealed class SmallUpdate : IConfigurationUpdatePlugIn
    {
        public Guid Key => Guid.Empty;

        public string DataInitializationKey => string.Empty;

        public string Name => string.Empty;

        public string Description => string.Empty;

        public bool IsMandatory => false;

        public DateTime CreatedAt => DateTime.UnixEpoch;

        public ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration) => default;
    }
}
