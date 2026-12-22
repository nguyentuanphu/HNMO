// <copyright file="BackupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Persistence.AdminAuth;

/// <summary>Tests the backup (section 3.6, JSN-03).</summary>
[TestFixture]
internal class BackupTests
{
    private static readonly string[] Prefixes =
    [
        "AdminUser_", "GameConfiguration_", "SystemConfiguration_", "ChatServerDefinition_", "ConnectServerDefinition_", "GameServerDefinition_",
        "ConfigurationUpdate_", "ConfigurationUpdateState_", "Account_", "GensMember_", "GensAbuse_", "CastleSiegeData_", "CrywolfData_",
    ];

    private static readonly Type[] Types =
    [
        typeof(GameConfiguration), typeof(SystemConfiguration), typeof(ChatServerDefinition), typeof(ConnectServerDefinition), typeof(GameServerDefinition),
        typeof(ConfigurationUpdate), typeof(ConfigurationUpdateState), typeof(Account), typeof(GensMember), typeof(GensAbuse), typeof(CastleSiegeData), typeof(CrywolfData),
    ];

    private InMemoryPersistenceContextProvider _provider = null!;
    private AdminUsers _users = null!;
    private BackupService _service = null!;

    /// <summary>Creates the service.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        this._users = new AdminUsers();
        this._service = new BackupService(this._provider, this._users);
    }

    /// <summary>JSN-03: each object has its own entry, in the order of the prefixes.</summary>
    /// <param name="includeAccounts">If set to <c>true</c>, the accounts are included.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Jsn03EntriesHaveTheirOrderAsync(bool includeAccounts)
    {
        await this._users.AddAsync(new AdminUser { Id = Guid.NewGuid() }).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        var expected = new List<string> { "AdminUser_" + this._users.Users.Single().Id + ".json" };
        for (var i = 0; i < Types.Length; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                var id = context.CreateNew(Types[i]).GetId();
                if (includeAccounts || Prefixes[i + 1] is not ("Account_" or "GensMember_" or "GensAbuse_"))
                {
                    expected.Add(Prefixes[i + 1] + id + ".json");
                }
            }
        }

        using var stream = await this.CreateAsync(includeAccounts).ConfigureAwait(false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.That(archive.Entries.Select(x => x.FullName), Is.EqualTo(expected));
    }

    /// <summary>JSN-03: an object which was written in an entry is only mentioned in the next ones.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EntriesShareTheirReferencesAsync()
    {
        this.CreateWorld();
        using var stream = await this.CreateAsync().ConfigureAwait(false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.That(Read("GameConfiguration_"), Does.Contain("Dark Knight"));
        Assert.That(Read("GameServerDefinition_"), Does.Contain("\"$ref\"").And.Not.Contain("Dark Knight"));

        string Read(string prefix)
        {
            using var reader = new StreamReader(archive.Entries.Single(x => x.FullName.StartsWith(prefix, StringComparison.Ordinal)).Open());
            return reader.ReadToEnd();
        }
    }

    /// <summary>What was saved can be brought into another store, with all connections.</summary>
    /// <remarks>Unconfirmed: how the objects get into the store.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackupIsRestoredAsync()
    {
        this.CreateWorld();
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "Owner", NormalizedLoginName = "OWNER", PasswordHash = Guid.NewGuid().ToString(), Role = "Operator, CashShop", LastAcceptedTotpStep = 7 };
        await this._users.AddAsync(user).ConfigureAwait(false);
        using var stream = await this.CreateAsync().ConfigureAwait(false);

        var provider = new InMemoryPersistenceContextProvider();
        var users = new AdminUsers();
        await new BackupService(provider, users).RestoreBackupAsync(stream).ConfigureAwait(false);
        Assert.That(stream.CanRead, Is.True, "The caller closes the stream.");
        var restored = users.Users.Single();
        Assert.That(
            (restored.Id, restored.LoginName, restored.NormalizedLoginName, restored.PasswordHash, restored.Role, restored.LastAcceptedTotpStep),
            Is.EqualTo((user.Id, user.LoginName, user.NormalizedLoginName, user.PasswordHash, user.Role, user.LastAcceptedTotpStep)));

        using var context = provider.CreateNewContext();
        var configuration = await SingleAsync<GameConfiguration>(context).ConfigureAwait(false);
        var server = await SingleAsync<GameServerDefinition>(context).ConfigureAwait(false);
        var account = await SingleAsync<Account>(context).ConfigureAwait(false);
        Assert.That(configuration.CharacterClasses.Single().Name.ToString(), Is.EqualTo("Dark Knight"));
        Assert.That(server.GameConfiguration, Is.SameAs(configuration));
        Assert.That(account.LoginName, Is.EqualTo("test"));
        Assert.That(account.Characters.Single().CharacterClass, Is.SameAs(configuration.CharacterClasses.Single()));
    }

    /// <summary>The order in the file doesn't matter, because the prefixes say what comes first. Other entries are left out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EntriesAreRestoredInTheOrderOfThePrefixesAsync()
    {
        var log = new List<string>();
        this._users.Added += _ => log.Add("AdminUser");
        using var stream = CreateArchive([
            .. Types.Select((x, i) => (Prefixes[i + 1] + "1.json", $$"""{"$id":"{{Guid.NewGuid()}}"}""")).Reverse(),
            ("Other_1.json", "no JSON"),
            ("account_1.json", "no JSON"),
            ("AdminUser_1.json", $$"""{"$id":"{{Guid.NewGuid()}}"}""")]);
        await new BackupService(new RecordingProvider(log), this._users).RestoreBackupAsync(stream).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { "AdminUser" }.Concat(Types.SelectMany(x => new[] { x.Name, "save" })).Append("close")));
    }

    /// <summary>Other than when a configuration is loaded, a quest which is too long is an error (section 4.2), and the configuration isn't stored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QuestWhichIsTooLongIsRefusedAsync()
    {
        using (var context = this._provider.CreateNewContext())
        {
            var configuration = context.CreateNew<GameConfiguration>();
            var monster = context.CreateNew<MonsterDefinition>();
            var quest = context.CreateNew<QuestDefinition>();
            for (var i = 0; i <= QuestDefinitionValidation.MaximumWireConditions; i++)
            {
                quest.RequiredItems.Add(context.CreateNew<QuestItemRequirement>());
            }

            monster.Quests.Add(quest);
            configuration.Monsters.Add(monster);
        }

        using var stream = await this.CreateAsync().ConfigureAwait(false);
        var provider = new InMemoryPersistenceContextProvider();
        Assert.That(async () => await new BackupService(provider, this._users).RestoreBackupAsync(stream).ConfigureAwait(false), Throws.InvalidOperationException);
        using var after = provider.CreateNewContext();
        Assert.That(await after.GetAsync<GameConfiguration>().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>An entry without an object is an error.</summary>
    /// <remarks>Unconfirmed.</remarks>
    /// <param name="name">The name of the entry.</param>
    [TestCase("AdminUser_1.json")]
    [TestCase("Account_1.json")]
    public void EntryWithoutAnObjectIsAnError(string name)
    {
        using var stream = CreateArchive((name, "null"));
        Assert.That(async () => await this._service.RestoreBackupAsync(stream).ConfigureAwait(false), Throws.TypeOf<InvalidDataException>());
    }

    /// <summary>An object which is in the store already stays as it is.</summary>
    /// <remarks>Unconfirmed: the spec doesn't mention a store which isn't empty.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task ObjectInTheStoreStaysAsync()
    {
        this.CreateWorld();
        using var stream = await this.CreateAsync().ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        var account = await SingleAsync<Account>(context).ConfigureAwait(false);
        account.LoginName = "later";
        await this._service.RestoreBackupAsync(stream).ConfigureAwait(false);
        Assert.That(await SingleAsync<Account>(context).ConfigureAwait(false), Is.SameAs(account));
        Assert.That(account.LoginName, Is.EqualTo("later"));
    }

    /// <summary>The caller can stop both at any time. What was opened is closed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CallersCanStopAsync()
    {
        this.CreateWorld();
        await this._users.AddAsync(new AdminUser { Id = Guid.NewGuid() }).ConfigureAwait(false);
        using var backup = await this.CreateAsync().ConfigureAwait(false);
        for (var step = 0; step < 3; step++)
        {
            var log = new List<string>();
            var provider = new RecordingProvider(log) { StopAt = step };
            var users = new AdminUsers { StopAt = step == 0 ? provider.Cancellation : null };
            await users.AddAsync(new AdminUser { Id = Guid.NewGuid() }).ConfigureAwait(false);
            using var stream = new MemoryStream();
            Assert.That(async () => await new BackupService(provider, users).CreateBackupAsync(stream, new BackupOptions(), provider.Cancellation.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(log.Count(x => x == "get"), Is.EqualTo(step), "The backup stops at once.");
            Assert.That(log.Contains("close"), Is.EqualTo(step > 0));

            log.Clear();
            provider = new RecordingProvider(log) { StopAt = step };
            users = new AdminUsers { StopAt = step == 0 ? provider.Cancellation : null };
            backup.Position = 0;
            Assert.That(async () => await new BackupService(provider, users).RestoreBackupAsync(backup, provider.Cancellation.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(log.Count(x => x == "save"), Is.EqualTo(step), "The restore stops at once.");
            Assert.That(log.Contains("close"), Is.True);
        }
    }

    /// <summary>Each step knows that the caller can stop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StepsKnowTheCallerAsync()
    {
        var provider = new RecordingProvider([]);
        var users = new AdminUsers();
        using var stream = new MemoryStream();
        await new BackupService(provider, users).CreateBackupAsync(stream, new BackupOptions(), provider.Cancellation.Token).ConfigureAwait(false);
        Assert.That(provider.Tokens, Has.Count.EqualTo(Types.Length).And.All.EqualTo(provider.Cancellation.Token));
        Assert.That(users.LastToken, Is.EqualTo(provider.Cancellation.Token));
        provider.Tokens.Clear();
        stream.Position = 0;
        await new BackupService(provider, users).RestoreBackupAsync(stream, provider.Cancellation.Token).ConfigureAwait(false);
        Assert.That(provider.Tokens, Has.Count.EqualTo(Types.Length).And.All.EqualTo(provider.Cancellation.Token));
    }

    /// <summary>A file which can't be read is another problem than one which isn't an archive.</summary>
    [Test]
    public void UnreadableFileIsAnError()
    {
        using var stream = new BrokenStream();
        Assert.That(() => this._service.ContainsRestorableData(stream), Throws.TypeOf<UnauthorizedAccessException>());
    }

    /// <summary>A store which refuses the objects is an error.</summary>
    /// <remarks>Unconfirmed.</remarks>
    [Test]
    public void RefusedSaveIsAnError()
    {
        using var stream = CreateArchive(("CrywolfData_1.json", $$"""{"$id":"{{Guid.NewGuid()}}"}"""));
        Assert.That(async () => await new BackupService(new RecordingProvider([], true), this._users).RestoreBackupAsync(stream).ConfigureAwait(false), Throws.InvalidOperationException);
    }

    /// <summary>JSN-03: one entry with any of the prefixes is enough, and the stream stands where it stood before.</summary>
    /// <param name="name">The name of the entry.</param>
    /// <param name="expected">The expected result.</param>
    [TestCaseSource(nameof(EntryNames))]
    public void Jsn03DataIsRecognized(string name, bool expected)
    {
        using var stream = CreateArchive(("Other.txt", string.Empty), (name, "no JSON"));
        stream.Position = 3;
        Assert.That(this._service.ContainsRestorableData(stream), Is.EqualTo(expected));
        Assert.That(stream.Position, Is.EqualTo(3));
    }

    /// <summary>What isn't an archive contains nothing.</summary>
    [Test]
    public void OtherFileContainsNothing()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 500))) { Position = 5 };
        Assert.That(this._service.ContainsRestorableData(stream), Is.False);
        Assert.That(stream.Position, Is.EqualTo(5));
        using var empty = new MemoryStream();
        Assert.That(this._service.ContainsRestorableData(empty), Is.False);
    }

    /// <summary>JSN-03: in memory, a backup can be made, but not restored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Jsn03MemoryRefusesToRestoreAsync()
    {
        this.CreateWorld();
        var service = new InMemoryBackupService(this._provider, this._users);
        using var stream = new MemoryStream();
        await service.CreateBackupAsync(stream, new BackupOptions()).ConfigureAwait(false);
        Assert.That(service.ContainsRestorableData(stream), Is.True);
        Assert.That(async () => await service.RestoreBackupAsync(stream).ConfigureAwait(false), Throws.TypeOf<NotSupportedException>());
    }

    /// <summary>The accounts are a part of the backup if nothing else is wanted.</summary>
    [Test]
    public void AccountsAreIncluded() => Assert.That(new BackupOptions().IncludeAccounts, Is.True);

    private static IEnumerable<TestCaseData> EntryNames()
        => Prefixes.Select(x => new TestCaseData(x + "1.json", true))
            .Concat(new[] { "adminuser_1.json", "AdminUser.json", "folder/AdminUser_1.json", "XAccount_1.json", "Admin\u00ADUser_1.json" }.Select(x => new TestCaseData(x, false)));

    private static MemoryStream CreateArchive(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static async Task<T> SingleAsync<T>(IContext context)
        where T : class
        => (await context.GetAsync<T>().ConfigureAwait(false)).Single();

    private async Task<MemoryStream> CreateAsync(bool includeAccounts = true)
    {
        var stream = new MemoryStream();
        await this._service.CreateBackupAsync(stream, new BackupOptions { IncludeAccounts = includeAccounts }).ConfigureAwait(false);
        Assert.That(stream.CanRead, Is.True, "The caller closes the stream.");
        stream.Position = 0;
        return stream;
    }

    private void CreateWorld()
    {
        using var context = this._provider.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var knight = context.CreateNew<CharacterClass>();
        knight.Name = "Dark Knight";
        configuration.CharacterClasses.Add(knight);
        context.CreateNew<GameServerDefinition>().GameConfiguration = configuration;
        var account = context.CreateNew<Account>();
        account.LoginName = "test";
        var character = context.CreateNew<Character>();
        character.CharacterClass = knight;
        account.Characters.Add(character);
    }

    private sealed class AdminUsers : IAdminUserRepository
    {
        public event Action<AdminUser>? Added;

        public List<AdminUser> Users { get; } = [];

        public CancellationTokenSource? StopAt { get; init; }

        public CancellationToken LastToken { get; private set; }

        public ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            this.Users.Add(user);
            this.Added?.Invoke(user);
            if (cancellationToken.CanBeCanceled)
            {
                this.StopAt?.Cancel();
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            this.LastToken = cancellationToken;
            this.StopAt?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IReadOnlyList<AdminUser>>(this.Users);
        }

        public ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask DeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingProvider(List<string> log, bool isBlocked = false) : InMemoryPersistenceContextProvider, IPersistenceContextProvider
    {
        private int _steps;

        public CancellationTokenSource Cancellation { get; } = new();

        public int StopAt { get; init; }

        public List<CancellationToken> Tokens { get; } = [];

        IContext IPersistenceContextProvider.CreateNewContext() => new Context((InMemoryRepositoryProvider)this.RepositoryProvider, this, log, isBlocked);

        private void Step(string name, CancellationToken cancellationToken)
        {
            this.Tokens.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            log.Add(name);
            if (++this._steps == this.StopAt)
            {
                this.Cancellation.Cancel();
            }
        }

        private sealed class Context(InMemoryRepositoryProvider provider, RecordingProvider owner, List<string> log, bool isBlocked) : InMemoryContext(provider), IContext
        {
            void IContext.Attach(object item)
            {
                log.Add(item.GetType().Name);
                this.Attach(item);
            }

            ValueTask<bool> IContext.SaveChangesAsync(CancellationToken cancellationToken)
            {
                owner.Step("save", cancellationToken);
                return ValueTask.FromResult(!isBlocked);
            }

            ValueTask<System.Collections.IEnumerable> IContext.GetAsync(Type type, CancellationToken cancellationToken)
            {
                owner.Step("get", cancellationToken);
                return ValueTask.FromResult<System.Collections.IEnumerable>(new[] { Activator.CreateInstance(type)! });
            }

            protected override void Dispose(bool disposing)
            {
                log.Add("close");
                base.Dispose(disposing);
            }
        }
    }

    private sealed class BrokenStream : MemoryStream
    {
        public BrokenStream()
            : base(new byte[100])
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new UnauthorizedAccessException();

        public override int Read(Span<byte> buffer) => throw new UnauthorizedAccessException();

        public override int ReadByte() => throw new UnauthorizedAccessException();
    }
}
