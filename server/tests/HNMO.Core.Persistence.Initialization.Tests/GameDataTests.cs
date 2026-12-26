// <copyright file="GameDataTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Loads the real data of all realms. They aren't in this repository: the environment variable HNMO_GAME_DATA has the folder with
/// a folder for each realm.
/// </summary>
[TestFixture("s6")]
[TestFixture("s9")]
[TestFixture("arena")]
[TestFixture("classic")]
public class GameDataTests(string realm)
{
    private string _folder = null!;
    private GameTableReader _reader = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Reads the tables and makes the objects. The reader finds references without a target.</summary>
    [OneTimeSetUp]
    public void Load()
    {
        if (Environment.GetEnvironmentVariable("HNMO_GAME_DATA") is not { Length: > 0 } folder)
        {
            Assert.Ignore("HNMO_GAME_DATA isn't set.");
            return;
        }

        this._folder = Path.Combine(folder, realm);
        this._reader = GameTableReader.Read(this.Read);
        this._provider = new();
        using var context = this._provider.CreateNewContext();
        this._configuration = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), SeedIds.Create<GameConfiguration>(1));
        this._reader.AddTo(context, this._configuration)();
    }

    /// <summary>
    /// Each row became an object with the same values and references: written again, the tables are the same. Only the levels which
    /// share their effect with their option have a copy of it.
    /// </summary>
    [Test]
    public void NothingIsLost()
    {
        var written = GameTableWriter.Write(this._configuration);
        var differences = this.Compare(written, string.Empty);
        var copies = differences.Where(x => x.EndsWith("is new.", StringComparison.Ordinal)).ToList();
        var levels = differences.Where(x => x.StartsWith("ItemOptionOfLevel.json", StringComparison.Ordinal)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(copies.CountBy(x => x.Split(',')[0]).ToDictionary(), Is.EquivalentTo(new Dictionary<string, int> { ["PowerUpDefinition.json"] = 26, ["PowerUpDefinitionValue.json"] = 26 }));
            Assert.That(levels, Has.Count.EqualTo(26).And.All.Contains(", PowerUpDefinition:"));
            Assert.That(differences.Except(copies).Except(levels), Is.Empty);
        });
    }

    /// <summary>The check at the start finds nothing in complete rows, besides the values of five monsters, whose attributes are missing in the export (question 218 b).</summary>
    [Test]
    public void StartFindsNoGaps()
    {
        var gaps = GameConfigurationCheck.FindGaps(this._configuration);
        var gap = gaps.First(x => x.Table == nameof(MonsterAttribute));
        Assert.That(gaps.Except([gap]).Select(x => $"{x.Table}.{x.Column}: {x.Rows.Count} {x.Rows.FirstOrDefault()}"), Is.Empty);
        Assert.That(gap.Column, Is.EqualTo(nameof(MonsterAttribute.AttributeDefinition)));
        Assert.That(gap.Rows.CountBy(x => x.Split(' ')[1]).ToDictionary(), Is.EquivalentTo(new[] { "300", "301", "302", "303", "466" }.ToDictionary(x => x, _ => 7)));
    }

    /// <summary>An option and its levels have different effects, with the same values.</summary>
    [Test]
    public void EffectsAreNotShared()
    {
        var options = this._configuration.ItemOptions.SelectMany(x => x.PossibleOptions).ToList();
        var effects = options.SelectMany(x => x.LevelDependentOptions.Select(y => y.PowerUpDefinition).Append(x.PowerUpDefinition)).OfType<PowerUpDefinition>().ToList();
        Assert.That(effects.Distinct().Count(), Is.EqualTo(effects.Count));
        Assert.That(effects.ConvertAll(x => x.Boost).OfType<PowerUpDefinitionValue>().Distinct().Count(), Is.EqualTo(effects.Count(x => x.Boost is not null)));
        Assert.That(options.Count(x => x.PowerUpDefinition is null), Is.EqualTo(27));
        Assert.That(options.Where(x => x.PowerUpDefinition is null).Select(x => x.LevelDependentOptions.Count(y => y.PowerUpDefinition is not null)), Is.All.Positive);
    }

    /// <summary>The accounts for tests are complete, too.</summary>
    [Test]
    public void AccountsAreComplete()
    {
        using var context = this._provider.CreateNewContext();
        var accounts = this._reader.ReadAccounts(x => this.Read(TableGameContent.AccountFolder + x)).AddAccountsTo(context);
        Assert.That(accounts, Has.Count.EqualTo(20));
        Assert.That(this.Compare(GameTableWriter.WriteAccounts(accounts), TableGameContent.AccountFolder), Is.Empty);
    }

    /// <summary>The global settings which this project makes are the ones of the running game.</summary>
    [Test]
    public void GlobalSettingsAreTheSame()
    {
        using var context = this._provider.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        GlobalSettings.Apply(configuration);
        if (realm == "s9")
        {
            GlobalSettings.ApplySeasonNine(configuration);
        }

        if (realm == "classic")
        {
            GlobalSettings.ApplyClassic(configuration);
        }

        var expected = JsonNode.Parse(this.Read("GlobalSettings.json")!)!.AsObject();
        var differences = expected.Where(x => !AreEqual(x.Value, JsonSerializer.SerializeToNode(typeof(GameConfiguration).GetProperty(x.Key)?.GetValue(configuration))))
            .Select(x => $"{x.Key}: {x.Value?.ToJsonString()} -> {typeof(GameConfiguration).GetProperty(x.Key)?.GetValue(configuration)}");
        Assert.That(differences, Is.Empty);
    }

    /// <summary>A new database has the content of the tables, and what the project makes itself neither changes it nor comes twice.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewDatabaseHasTheSameAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var content = new TableGameContent(this.Read, _ => TestContent.Serial);
        DataInitializationBase initialization = realm == "classic"
            ? new Classic(provider, content, NullLoggerFactory.Instance)
            : new SeasonSix(provider, content, NullLoggerFactory.Instance) { Realm = realm };
        await initialization.CreateInitialDataAsync(3, true).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var differences = this.Compare(GameTableWriter.Write(configuration), string.Empty);
        var levels = differences.Where(x => x.StartsWith("PowerUpDefinition", StringComparison.Ordinal) || x.StartsWith("ItemOptionOfLevel", StringComparison.Ordinal)).ToList();
        Assert.That((levels.Count, differences.Except(levels)), Is.EqualTo((78, Array.Empty<string>())));
        var plugIns = JsonNode.Parse(this.Read("PlugInConfiguration.json")!)!["rows"]!.AsArray();
        var stored = configuration.PlugInConfigurations.ToDictionary(x => x.TypeId);
        Assert.That(plugIns.Where(x => stored[x![0]!.GetValue<Guid>()].IsActive != x[1]!.GetValue<bool>()), Is.Empty);
        Assert.That(plugIns.Where(x => !JsonNode.DeepEquals(WithoutNumbers(x![2]), WithoutNumbers(Parse(stored[x[0]!.GetValue<Guid>()].CustomConfiguration)))), Is.Empty);

        // Each class can read its settings, and knows all of them.
        using var source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        await source.GetOwnerAsync().ConfigureAwait(false);
        var references = new ByDataSourceReferenceHandler(source);
        var lost = new List<string>();
        foreach (var type in GetPlugIns())
        {
            var settings = stored[type.GUID];
            if (settings.CustomConfiguration is null || type.GetInterfaces().FirstOrDefault(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(ISupportCustomConfiguration<>)) is not { } custom)
            {
                continue;
            }

            var copy = new PlugInConfiguration();
            copy.SetConfiguration(settings.GetConfiguration(custom.GetGenericArguments()[0], references), references);
            if (!JsonNode.DeepEquals(WithoutNumbers(Parse(copy.CustomConfiguration)), WithoutNumbers(Parse(settings.CustomConfiguration))))
            {
                lost.Add(type.Name);
            }
        }

        Assert.That(lost, Is.Empty);
        Assert.That(await context.GetAsync<HNMO.DataModel.Entities.Account>().ConfigureAwait(false), Has.Exactly(20).Items);
    }

    /// <summary>Season 6 can have two more accounts for tests of guilds and friends, but only together with the other ones.</summary>
    /// <param name="createTestAccounts">Whether there are the other ones.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SocialTestAccountsAsync(bool createTestAccounts)
    {
        if (realm != "s6")
        {
            Assert.Ignore("Only the first realm has them.");
        }

        var provider = new InMemoryPersistenceContextProvider();
        await new SeasonSix(provider, new TableGameContent(this.Read, _ => TestContent.Serial), NullLoggerFactory.Instance) { Realm = realm, CreateSocialTestAccounts = true }
            .CreateInitialDataAsync(3, createTestAccounts).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        List<HNMO.DataModel.Entities.Account> accounts = [.. await context.GetAsync<HNMO.DataModel.Entities.Account>().ConfigureAwait(false)];
        Assert.That(accounts, Has.Count.EqualTo(createTestAccounts ? 22 : 0));
        foreach (var (name, source, level) in createTestAccounts ? [("socmas", "test300", 300), ("socmem", "test4", 41)] : Array.Empty<(string, string, int)>())
        {
            var (account, other) = (accounts.Single(x => x.LoginName == name), accounts.Single(x => x.LoginName == source));
            Assert.That(BCrypt.Net.BCrypt.Verify(name, account.PasswordHash), Is.True);
            Assert.That(account.Characters.Select(x => x.Name), Is.EquivalentTo(new[] { "Dk", "Dl", "Elf", "Dw" }.Select(x => name + x)));
            Assert.That(account.Characters.Select(x => x.CreateDate), Is.All.EqualTo(DateTime.UnixEpoch));
            Assert.That(account.Characters.Select(x => x.Attributes.Single(y => y.Definition!.GetId() == HNMO.GameLogic.Attributes.Stats.Level.Id).Value), Is.All.EqualTo((float)level));
            Assert.That(account.Characters.Sum(x => x.Inventory!.Items.Count), Is.EqualTo(other.Characters.Sum(x => x.Inventory!.Items.Count)).And.Positive);
            Assert.That(other.Characters.Select(x => x.CreateDate), Is.All.GreaterThan(DateTime.UnixEpoch));
        }
    }

    private static Dictionary<string, Dictionary<string, JsonNode?>> GetRows(byte[] file)
    {
        var table = JsonNode.Parse(file)!;
        var columns = table["columns"].Deserialize<string[]>()!;
        return table["rows"]!.AsArray().ToDictionary(x => x![Array.IndexOf(columns, "Id")]!.GetValue<string>(), x => columns.Zip(x!.AsArray()).ToDictionary(y => y.First, y => y.Second));
    }

    /// <summary>Takes out the numbers of the objects, which only count within one text.</summary>
    private static JsonNode? WithoutNumbers(JsonNode? node)
    {
        if (node is JsonObject item)
        {
            item.Remove("$id");
            foreach (var part in item.ToList())
            {
                WithoutNumbers(part.Value);
            }
        }
        else
        {
            foreach (var part in node as JsonArray ?? [])
            {
                WithoutNumbers(part);
            }
        }

        return node;
    }

    private static JsonNode? Parse(string? text) => text is null ? null : JsonNode.Parse(text);

    private static IEnumerable<Type> GetPlugIns()
    {
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, new ServiceCollection().BuildServiceProvider(), null);
        manager.DiscoverAndRegisterPlugIns(typeof(HNMO.GameServer.MessageHandler.CharacterMoveBaseHandlerPlugIn).Assembly);
        manager.DiscoverAndRegisterPlugIns();
        return manager.KnownPlugInTypes;
    }

    private static bool AreEqual(JsonNode? first, JsonNode? second)
        => JsonNode.DeepEquals(first, second)
            || (first?.GetValueKind() == JsonValueKind.String && second?.GetValueKind() == JsonValueKind.String
                && first.GetValue<string>() is var text && second.GetValue<string>() is var other
                && ((TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var duration) && TimeSpan.TryParse(other, CultureInfo.InvariantCulture, out var otherDuration) && duration == otherDuration)
                    || (DateTime.TryParse(text, CultureInfo.InvariantCulture, out var time) && DateTime.TryParse(other, CultureInfo.InvariantCulture, out var otherTime) && time == otherTime)));

    private List<string> Compare(IReadOnlyDictionary<string, byte[]> written, string folder)
    {
        var differences = new List<string>();
        foreach (var (name, file) in written)
        {
            var before = GetRows(this.Read(folder + name)!);
            var after = GetRows(file);
            differences.AddRange(before.Keys.Except(after.Keys).Select(x => $"{name}, {x} is missing."));
            differences.AddRange(after.Keys.Except(before.Keys).Select(x => $"{name}, {x} is new."));
            foreach (var id in before.Keys.Intersect(after.Keys))
            {
                differences.AddRange(before[id].Where(x => !AreEqual(x.Value, after[id][x.Key])).Select(x => $"{name}, {id}, {x.Key}: {x.Value?.ToJsonString()} -> {after[id][x.Key]?.ToJsonString()}"));
            }
        }

        return differences;
    }

    private byte[]? Read(string name) => File.Exists(Path.Combine(this._folder, name)) ? File.ReadAllBytes(Path.Combine(this._folder, name)) : null;

    private sealed class SeasonSix(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory) : SeasonSixDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class Classic(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory) : ClassicDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }
}
