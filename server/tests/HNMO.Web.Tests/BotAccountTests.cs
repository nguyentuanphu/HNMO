// <copyright file="BotAccountTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.AdminPanel.Services.BotAccounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using NUnit.Framework;
using NUnit.Framework.Constraints;

/// <summary>
/// Tests of the test with real accounts. The whole test needs a running server: see <see cref="WholeTestAsync"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BotAccountTests
{
    private string _directory = null!;

    /// <summary>Gives every test registers of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._directory = Path.Combine(Path.GetTempPath(), "hnmo-bot-accounts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._directory);
        TestAccountRegistry.RegistryPathForTests = () => Path.Combine(this._directory, "test-accounts.json");
    }

    /// <summary>Removes the registers.</summary>
    [TearDown]
    public void TearDown()
    {
        TestAccountRegistry.RegistryPathForTests = null;
        Directory.Delete(this._directory, true);
    }

    /// <summary>
    /// The whole test against a running server with a disposable database. Set <c>HNMO_TEST_GAME_PORT</c> to the port of
    /// its connect server, <c>HNMO_TEST_GAME_DATABASE</c> to the connection string of its season and, if that isn't Season
    /// 6.3, <c>HNMO_TEST_SHARED_DATABASE</c> to the one with the accounts.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeTestAsync()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("HNMO_TEST_GAME_PORT"), CultureInfo.InvariantCulture, out var port)
            || Environment.GetEnvironmentVariable("HNMO_TEST_GAME_DATABASE") is not { Length: > 0 } database)
        {
            Assert.Ignore("Set HNMO_TEST_GAME_PORT and HNMO_TEST_GAME_DATABASE to run the test against a running server.");
            return;
        }

        var shared = Environment.GetEnvironmentVariable("HNMO_TEST_SHARED_DATABASE") is { Length: > 0 } value ? value : database;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var cancellationToken = timeout.Token;
        using var settings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(database));
        var persistence = new PersistenceContextProvider(new NullLoggerFactory(), null);
        var configuration = (GameConfiguration)await new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), persistence).GetOwnerAsync();
        var store = new BotAccountStore(
            persistence,
            shared == database ? null : new PostgresSharedAccountStore(shared),
            loginServer: null,
            new PostgresFinalAccountDeletion(shared, new NullLogger<PostgresFinalAccountDeletion>()),
            this.RegisterPath);

        var test = new BotAccountTest(store, configuration, port, new NullLogger<BotAccountTest>());
        await test.RunAsync(cancellationToken);

        foreach (var result in test.Results)
        {
            NUnit.Framework.TestContext.Out.WriteLine($"{result.Step}: {result.IsGood} {result.Time.TotalSeconds:N1} s {result.English}");
        }

        Assert.That(test.IsGood, Is.True);
        Assert.That(store.GetRegistered(), Is.Empty);
        Assert.That(TestAccountRegistry.List(), Is.Empty);
        foreach (var connectionString in new[] { database, shared }.Distinct())
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand($"""SELECT (SELECT count(*) FROM data."Account" WHERE "EMail" LIKE '%{BotAccountStore.Mark}') + (SELECT count(*) FROM data."Character" WHERE "AccountId" IS NULL)""", connection);
            Assert.That(await command.ExecuteScalarAsync(cancellationToken), Is.EqualTo(0L), "nothing of the accounts is left");
        }
    }

    /// <summary>What the game sends about an item is read as the same item which is saved.</summary>
    [Test]
    public async Task AnItemIsReadAsItIsSavedAsync()
    {
        var (persistence, configuration) = await CreateSeasonAsync();
        using var context = persistence.CreateNewPlayerContext(configuration);
        var serializer = new ItemSerializerExtended();
        var count = 0;
        foreach (var definition in configuration.Items)
        {
            var item = context.CreateNew<Item>();
            item.Definition = definition;
            item.ItemSlot = 20;
            item.Level = (byte)Math.Min(3, (int)definition.MaximumItemLevel);
            item.SocketCount = definition.MaximumSockets;
            item.SetFullDurability();
            foreach (var option in definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).DistinctBy(o => o.OptionType))
            {
                var link = context.CreateNew<ItemOptionLink>();
                link.ItemOption = option;
                link.Level = 1;
                item.ItemOptions.Add(link);
            }

            var data = new byte[serializer.NeededSpace + 1];
            var written = serializer.SerializeItem(data, item);
            Assert.That(BotAccountItem.Read(20, data, out var length), Is.EqualTo(BotAccountItem.From(item)), definition.ToString());
            Assert.That(length, Is.EqualTo(written), definition.ToString());
            count++;
        }

        Assert.That(count, Is.GreaterThan(500));
    }

    /// <summary>Only accounts of the own register are removed, and none which somebody else has under such a name.</summary>
    [Test]
    public async Task OnlyItsOwnAccountsAreRemovedAsync()
    {
        var (persistence, configuration) = await CreateSeasonAsync();
        var store = new BotAccountStore(persistence, null, null, null, this.RegisterPath);
        await AddAccountAsync(persistence, configuration, "player", "player@example.com");
        await AddAccountAsync(persistence, configuration, "hosttest", "hosttest@test.local");
        TestAccountRegistry.Register(["hosttest"]);

        var accounts = await store.CreateAsync(configuration, 2, CancellationToken.None);
        Assert.That(store.GetRegistered(), Is.EquivalentTo(accounts.Select(a => a.LoginName)));
        Assert.That(TestAccountRegistry.List(), Is.EquivalentTo(accounts.Select(a => a.LoginName).Append("hosttest")));
        Assert.That(accounts.Select(a => File.ReadAllText(this.RegisterPath).Contains(a.Password)), Has.All.False, "the password is nowhere in a file");
        Assert.That(accounts.Select(a => $"{a}".Contains(a.Password)), Has.All.False, "nor would it get into a log");
        var saved = await store.ReadAsync(configuration, accounts[0], CancellationToken.None);
        Assert.That(saved.Bag, Has.Count.EqualTo(BotAccountStore.StartItems.Length));

        // The name of a player got into the register, for example because it was free when it was written down.
        await File.WriteAllTextAsync(this.RegisterPath, JsonSerializer.Serialize(accounts.Select(a => a.LoginName).Append("player")));
        Assert.That(await store.RemoveAllAsync(configuration, CancellationToken.None), Is.Zero);

        using var context = persistence.CreateNewPlayerContext(configuration);
        Assert.That((await context.GetAsync<Account>()).Select(a => a.LoginName), Is.EquivalentTo(new[] { "player", "hosttest" }));
        Assert.That(store.GetRegistered(), Is.Empty);
        Assert.That(TestAccountRegistry.List(), Is.EquivalentTo(new[] { "hosttest" }));
    }

    /// <summary>What a crash left behind is removed when the server starts, but not while another season tests.</summary>
    [Test]
    public async Task ACrashLeavesNothingBehindAsync()
    {
        var (persistence, configuration) = await CreateSeasonAsync();
        await new BotAccountStore(persistence, null, null, null, this.RegisterPath).CreateAsync(configuration, 2, CancellationToken.None);
        var isTurnFree = false;
        var asked = 0;
        using var services = new ServiceCollection().BuildServiceProvider();
        using var service = this.CreateService(persistence, configuration, services, () =>
        {
            Interlocked.Increment(ref asked);
            return Volatile.Read(ref isTurnFree) ? new MemoryStream() : null;
        });

        await service.StartAsync(CancellationToken.None);
        Assert.That(() => Volatile.Read(ref asked), Is.GreaterThan(3).After(10_000, 10));
        Assert.That(await CountAccountsAsync(persistence, configuration), Is.EqualTo(2), "another season may be using them");
        Volatile.Write(ref isTurnFree, true);
        Assert.That(() => File.Exists(this.RegisterPath), Is.False.After(10_000, 10));
        Assert.That(await CountAccountsAsync(persistence, configuration), Is.Zero);
        await service.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// The characters of the page with the test tools have what the game needs to let them in, as one which a player makes, and
    /// wear what the page says.
    /// </summary>
    /// <param name="preset">What the characters get.</param>
    /// <param name="level">Their level.</param>
    [TestCase(TestAccountPreset.Lv1Empty, 1)]
    [TestCase(TestAccountPreset.Lv400StarterKit, 400)]
    [TestCase(TestAccountPreset.Lv400FullSet, 400)]
    public async Task ACharacterOfTheTestToolsCanEnterTheGameAsync(TestAccountPreset preset, int level)
    {
        var (persistence, configuration) = await CreateSeasonAsync();
        var areTestToolsAvailable = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        try
        {
            using var service = new TestToolsService(persistence, configuration, Path.Combine(this._directory, "tools.json"));
            var classes = BotTestSettings.GetClasses(configuration);

            // The names of the first and the tenth account were the same with a long beginning.
            await service.CreateTestAccountsAsync("quality", 10, preset);
            using var context = persistence.CreateNewPlayerContext(configuration);
            var accounts = (await context.GetAsync<Account>()).ToList();
            Assert.That(accounts.Select(a => a.Characters.Single().Name).Distinct().Count(), Is.EqualTo(10));
            Assert.That(accounts.Select(a => a.Characters.Single().CharacterClass!.HomeMap).Distinct().Count(), Is.GreaterThan(1));
            foreach (var (account, index) in accounts.OrderBy(a => a.LoginName.Length).ThenBy(a => a.LoginName, StringComparer.Ordinal).Select((a, i) => (a, i)))
            {
                var character = account.Characters.Single();
                var name = character.CharacterClass!.Name.ToString();
                Assert.That(character.CharacterClass, Is.SameAs(TestCharacterGear.GetClassOfLevel(classes[index % classes.Count], level)));

                using var attributes = new ItemAwareAttributeSystem(account, character, configuration);
                Assert.That(attributes[Stats.Level], Is.EqualTo(level), name);
                Assert.That(attributes[Stats.MaximumHealth], Is.GreaterThan(0), name);
                Assert.That(character.Experience, level == 1 ? (Constraint)Is.Zero : Is.GreaterThan(1_000_000), name);

                var worn = character.Inventory!.Items.Where(i => i.ItemSlot < BotAccountClient.FirstBagSlot).ToList();
                if (preset == TestAccountPreset.Lv1Empty)
                {
                    Assert.That(character.Inventory.Items, Is.Empty, name);
                    continue;
                }

                Assert.That(worn.Select(i => i.ItemSlot), Is.Unique, name);
                Assert.That(worn, Has.Count.GreaterThanOrEqualTo(5), name);
                Assert.That(worn.Max(i => (int)i.Definition!.DropLevel) > 80, Is.EqualTo(preset == TestAccountPreset.Lv400FullSet), name);
                Assert.That(worn.Select(i => i.Definition!.QualifiedCharacters.Contains(character.CharacterClass)), Has.All.True, name);
                foreach (var requirement in worn.SelectMany(i => i.GetRequirements(configuration)))
                {
                    Assert.That(attributes[requirement.Item1], Is.GreaterThanOrEqualTo(requirement.Item2), $"{name}: {requirement.Item1}");
                }
            }
        }
        finally
        {
            AdminPanelEnvironment.AreTestToolsAvailable = areTestToolsAvailable;
        }
    }

    /// <summary>
    /// Characters of the page with the test tools enter a running server with the items which are saved. See <see cref="WholeTestAsync"/> for
    /// what has to be set.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharactersOfTheTestToolsEnterARunningServerAsync()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("HNMO_TEST_GAME_PORT"), CultureInfo.InvariantCulture, out var port)
            || Environment.GetEnvironmentVariable("HNMO_TEST_GAME_DATABASE") is not { Length: > 0 } database)
        {
            Assert.Ignore("Set HNMO_TEST_GAME_PORT and HNMO_TEST_GAME_DATABASE to run the test against a running server.");
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var shared = Environment.GetEnvironmentVariable("HNMO_TEST_SHARED_DATABASE") is { Length: > 0 } value ? value : database;
        using var settings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(database));
        var persistence = new PersistenceContextProvider(new NullLoggerFactory(), null);
        var source = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), persistence);
        var sharedStore = shared == database ? null : new PostgresSharedAccountStore(shared);
        var store = new BotAccountStore(persistence, sharedStore, null, null, this.RegisterPath);
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        using var service = new TestToolsService(persistence, registryPath: Path.Combine(this._directory, "tools.json"), sharedPersistence: sharedStore, configurationSource: source);
        try
        {
            var configuration = (GameConfiguration)await source.GetOwnerAsync();
            foreach (var preset in new[] { TestAccountPreset.Lv1Empty, TestAccountPreset.Lv400StarterKit, TestAccountPreset.Lv400FullSet })
            {
                foreach (var created in await service.CreateTestAccountsAsync("qa" + (int)preset, BotTestSettings.GetClasses(configuration).Count, preset, timeout.Token))
                {
                    var saved = await store.ReadAsync(configuration, new(created.LoginName, created.Password, created.CharacterName), timeout.Token);
                    NUnit.Framework.TestContext.Out.WriteLine($"{created.Kind}: {string.Join(", ", saved.Bag.Select(i => $"{i.Group}:{i.Number}+{i.Level}"))}");
                    Assert.That(saved.Bag, preset == TestAccountPreset.Lv1Empty ? (Constraint)Is.Empty : Has.Count.GreaterThanOrEqualTo(7), created.Kind);

                    await using var client = await BotAccountClient.ConnectAsync(port, timeout.Token);
                    Assert.That(await client.TryEnterAsync(created.LoginName, created.Password, created.CharacterName, timeout.Token), Is.True, created.Kind);

                    // The server may give a new character something at its first visit.
                    Assert.That(saved.Bag, Is.SubsetOf(client.GetItems()), created.Kind);
                }
            }
        }
        finally
        {
            await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None);
            await service.DeleteAllTestDataAsync(CancellationToken.None);
        }
    }

    /// <summary>A comparison names everything which is different.</summary>
    [Test]
    public void DifferencesAreNamed()
    {
        var ring = new BotAccountItem(20, 13, 8, 2, 50);
        var before = new BotAccountBelongings([ring], 100, [], 5);
        Assert.That(before.FindDifferences(new([ring], 100, [], 5)), Is.Empty);
        Assert.That(
            before.FindDifferences(new([ring with { Durability = 49 }], 90, [ring], 5)),
            Is.EqualTo(new[] { "bag: -13:8+2 (50) @20", "bag: +13:8+2 (49) @20", "vault: +13:8+2 (50) @20", "bag: zen 100 -> 90" }));
    }

    /// <summary>Without the permission there is nothing; with it a failed test says why, and its accounts are removed.</summary>
    [Test]
    public async Task ThePanelShowsWhatWentWrongAsync()
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            var (persistence, configuration) = await CreateSeasonAsync();
            var isGranted = false;
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var freePort = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var server = Mock.Of<IConnectServer>(s => s.ServerState == ServerState.Started && s.Settings.Client.Season == 106 && s.Settings.ClientListenerPort == freePort);

            await using var context = new BunitContext();
            context.Services.AddSingleton<IEnumerable<IConnectServer>>([server]);
            context.Services.AddSingleton(provider => this.CreateService(persistence, configuration, provider, static () => new MemoryStream(), () => isGranted));
            Assert.That(context.Render<BotAccountTestPanel>().Markup.Trim(), Is.Empty);
            var service = context.Services.GetRequiredService<BotAccountTestService>();
            Assert.That(await service.TryStartAsync(), Is.False);

            isGranted = true;
            var panel = context.Render<BotAccountTestPanel>();
            await panel.Find("#bot-accounts-start").ClickAsync(new());
            panel.WaitForElement("#bot-accounts-result", TimeSpan.FromSeconds(30));
            Assert.That(panel.Find("#bot-accounts-result").TextContent, Does.Contain("found a problem"));
            Assert.That(panel.FindAll("#bot-accounts-table tbody tr").Select(row => row.TextContent).ToList(), Has.Count.EqualTo(3).And.Some.Contains("The game port doesn't answer."));
            Assert.That(await CountAccountsAsync(persistence, configuration), Is.Zero);
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }

    private static async Task<(InMemoryPersistenceContextProvider Persistence, GameConfiguration Configuration)> CreateSeasonAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(persistence, new NullLoggerFactory()).CreateInitialDataAsync(1, false);
        using var context = persistence.CreateNewConfigurationContext();
        return (persistence, (await context.GetAsync<GameConfiguration>()).First());
    }

    private static async Task AddAccountAsync(InMemoryPersistenceContextProvider persistence, GameConfiguration configuration, string name, string mail)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = name;
        account.EMail = mail;
        await context.SaveChangesAsync();
    }

    private static async Task<int> CountAccountsAsync(InMemoryPersistenceContextProvider persistence, GameConfiguration configuration)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        return (await context.GetAsync<Account>()).Count();
    }

    private BotAccountTestService CreateService(InMemoryPersistenceContextProvider persistence, GameConfiguration configuration, IServiceProvider services, Func<IDisposable?> tryTakeTurn, Func<bool>? isGranted = null)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        return new(source.Object, persistence, services, new NullLogger<BotAccountTestService>())
        {
            IsGranted = isGranted ?? (static () => false),
            TryTakeTurn = tryTakeTurn,
            RegisterPath = this.RegisterPath,
            CleanUpInterval = TimeSpan.FromMilliseconds(20),
        };
    }

    private string RegisterPath => Path.Combine(this._directory, "test-bot-accounts.json");

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
