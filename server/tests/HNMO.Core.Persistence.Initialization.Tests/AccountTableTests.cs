// <copyright file="AccountTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.InMemory;

/// <summary>Tests the tables of accounts for tests. Their rows are invented.</summary>
[TestFixture]
public class AccountTableTests
{
    private static readonly Guid RootId = SeedIds.Create<GameConfiguration>(1);

    private Dictionary<string, byte[]> _files = null!;

    /// <summary>Writes the tables of a small game with an account.</summary>
    [SetUp]
    public void WriteTables()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var game = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        var strength = Create<AttributeDefinition>(context, 1);
        var skill = Create<Skill>(context, 2);
        var sword = Create<ItemDefinition>(context, 3);
        var map = Create<GameMapDefinition>(context, 4);
        map.SafezoneMap = map;
        var wizard = Create<CharacterClass>(context, 5);
        game.Attributes.Add(strength);
        game.Skills.Add(skill);
        game.Items.Add(sword);
        game.Maps.Add(map);
        game.CharacterClasses.Add(wizard);
        var shop = Create<ItemStorage>(context, 6);
        var goods = Create<Item>(context, 7);
        goods.Definition = sword;
        shop.Items.Add(goods);
        var monster = Create<MonsterDefinition>(context, 8);
        monster.MerchantStore = shop;
        game.Monsters.Add(monster);

        var account = Create<Account>(context, 20);
        (account.LoginName, account.PasswordHash, account.SecurityCode, account.EMail, account.VaultPassword) = ("test0", "SECRET", "SECRET", "SECRET", "SECRET");
        (account.State, account.RegistrationDate) = (AccountState.GameMaster, DateTime.UnixEpoch);
        account.UnlockedCharacterClasses.Add(wizard);
        account.Vault = Create<ItemStorage>(context, 21);
        account.Vault.Money = 5000;
        var character = Create<Character>(context, 22);
        (character.Name, character.CharacterClass, character.CurrentMap, character.Experience) = ("testChar", wizard, map, 12345678901);
        character.Inventory = Create<ItemStorage>(context, 23);
        var item = Create<Item>(context, 24);
        (item.Definition, item.ItemSlot, item.Durability) = (sword, 12, 22.5);
        character.Inventory.Items.Add(item);
        var entry = Create<SkillEntry>(context, 25);
        (entry.Skill, entry.Level) = (skill, 3);
        character.LearnedSkills.Add(entry);
        var points = context.CreateNew<StatAttribute>(strength, 28f);
        ((IIdentifiable)points).Id = GetId(26);
        character.Attributes.Add(points);
        var letter = context.CreateNew<LetterHeader>();
        letter.Subject = "SECRET";
        character.Letters.Add(letter);
        account.Characters.Add(character);

        this._files = GameTableWriter.Write(game).ToDictionary();
        foreach (var (name, file) in GameTableWriter.WriteAccounts([account]))
        {
            this._files[$"accounts/{name}"] = file;
        }
    }

    /// <summary>The accounts are the same after reading. They use the objects of the game, and their password is their name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountsAreTheSameAfterReadingAsync()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var game = await this.MakeAsync(context).ConfigureAwait(false);
        var account = (await context.GetAsync<Account>().ConfigureAwait(false)).Single();
        var character = account.Characters.Single();
        var item = character.Inventory!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That((account.LoginName, account.State, account.RegistrationDate), Is.EqualTo(("test0", AccountState.GameMaster, DateTime.UnixEpoch)));
            Assert.That(BCrypt.Net.BCrypt.Verify("test0", account.PasswordHash), Is.True);
            Assert.That((account.SecurityCode, account.EMail, account.VaultPassword), Is.EqualTo((string.Empty, string.Empty, string.Empty)));
            Assert.That(account.UnlockedCharacterClasses.Single(), Is.SameAs(game.CharacterClasses.Single()));
            Assert.That(account.Vault!.Money, Is.EqualTo(5000));
            Assert.That((character.Name, character.Experience, character.Letters.Count), Is.EqualTo(("testChar", 12345678901, 0)));
            Assert.That(character.CharacterClass, Is.SameAs(game.CharacterClasses.Single()));
            Assert.That(character.CurrentMap, Is.SameAs(game.Maps.Single()));
            Assert.That(item.Definition, Is.SameAs(game.Items.Single()));
            Assert.That((item.ItemSlot, item.Durability), Is.EqualTo(((byte)12, 22.5)));
            Assert.That(character.LearnedSkills.Single().Skill, Is.SameAs(game.Skills.Single()));
            Assert.That(character.LearnedSkills.Single().Level, Is.EqualTo(3));
            Assert.That(character.Attributes.Single().Definition, Is.SameAs(game.Attributes.Single()));
            Assert.That(character.Attributes.Single().Value, Is.EqualTo(28f));
            Assert.That(account.GetId(), Is.EqualTo(GetId(20)));
        });

        var again = GameTableWriter.WriteAccounts([account]);
        Assert.That(again.Keys.Select(x => $"accounts/{x}"), Is.EquivalentTo(this._files.Keys.Where(x => x.Contains('/', StringComparison.Ordinal))));
        Assert.That(again.All(x => x.Value.SequenceEqual(this._files[$"accounts/{x.Key}"])), Is.True);
    }

    /// <summary>A copy has everything the other account has, but nothing together with it, and its names are its own.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CopyOfAnAccountAsync()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var game = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        var reader = GameTableReader.Read(this._files.GetValueOrDefault);
        var accounts = reader.ReadAccounts(x => this._files.GetValueOrDefault($"accounts/{x}"));
        reader.AddTo(context, game)();
        var source = accounts.AddAccountsTo(context).Single();
        source.Characters.Single().Name = "changed";
        Assert.That((accounts.AddCopyTo(context, "nobody", "copy"), reader.AddCopyTo(context, "test0", "copy")), Is.EqualTo(((Account?)null, (Account?)null)));
        var copy = accounts.AddCopyTo(context, "test0", "copy")!;
        var second = accounts.AddCopyTo(context, "test0", "copy2")!;
        var (character, item) = (copy.Characters.Single(), copy.Characters.Single().Inventory!.Items.Single());
        Assert.Multiple(() =>
        {
            Assert.That((copy.LoginName, character.Name, second.Characters.Single().Name), Is.EqualTo(("copy", "copytestChar", "copy2testChar")));
            Assert.That((copy.State, copy.Vault!.Money, character.Experience, item.ItemSlot), Is.EqualTo((source.State, 5000, 12345678901, (byte)12)));
            Assert.That(character.CharacterClass, Is.SameAs(game.CharacterClasses.Single()));
            Assert.That(item.Definition, Is.SameAs(game.Items.Single()));
            Assert.That(character.LearnedSkills.Single().Skill, Is.SameAs(game.Skills.Single()));
            Assert.That(character.Attributes.Single().Value, Is.EqualTo(28f));
            var ids = new[] { source, copy, second }.SelectMany(x => new object[] { x, x.Vault!, x.Characters.Single(), x.Characters.Single().Inventory!, x.Characters.Single().Inventory!.Items.Single(), x.Characters.Single().LearnedSkills.Single(), x.Characters.Single().Attributes.Single() }).Select(x => x.GetId());
            Assert.That(ids, Is.Unique.And.No.Member(Guid.Empty));
        });
    }

    /// <summary>Nothing private is in the files.</summary>
    [Test]
    public void NothingPrivateIsWritten()
    {
        var text = string.Concat(this._files.Values.Select(Encoding.UTF8.GetString));
        Assert.That(text, Does.Contain("test0").And.Not.Contain("SECRET").And.Not.Contain("Password").And.Not.Contain("EMail"));
        Assert.That(this._files.Keys, Does.Contain("accounts/Item.json").And.Not.Contain("accounts/ItemDefinition.json"));
    }

    /// <summary>Without a file with accounts, there are none.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountsCanBeMissingAsync()
    {
        this._files.Remove("accounts/Account.json");
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        await this.MakeAsync(context).ConfigureAwait(false);
        Assert.That(await context.GetAsync<Account>().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A mistake in the accounts is found before anything of the game is made.</summary>
    /// <param name="file">The file.</param>
    /// <param name="column">The column.</param>
    /// <param name="json">The wrong cell.</param>
    /// <param name="error">A part of the message.</param>
    [TestCase("Character", "CurrentMap", "\"11111111-0000-0000-0000-000000000099\"", ", CurrentMap: GameMapDefinition has no row 11111111-0000-0000-0000-000000000099.")]
    [TestCase("Character", "Inventory", "\"11111111-0000-0000-0000-000000000006\"", ", Inventory: ItemStorage has no row 11111111-0000-0000-0000-000000000006.")]
    [TestCase("Character", "Name", "\"\"", "Character.json: a Name is empty.")]
    [TestCase("Account", "LoginName", "null", "Account.json: a LoginName is empty.")]
    [TestCase("Account", "Characters", "[]", "it belongs to nothing.")]
    [TestCase("Item", "Id", "\"11111111-0000-0000-0000-000000000007\"", "the identifier is there already, in Item.json.")]
    public void MistakesAreFound(string file, string column, string json, string error)
    {
        this.Change(file, (rows, columns) => rows[0]![columns.IndexOf(column)] = JsonNode.Parse(json));
        Assert.That(this.GetErrors(), Has.Some.Contains(error));
    }

    /// <summary>Two accounts can't have the same name, in capital letters or not.</summary>
    [Test]
    public void NamesAreUnique()
    {
        this.Change("Account", (rows, columns) =>
        {
            var second = rows[0]!.DeepClone();
            second[columns.IndexOf("Id")] = $"{GetId(30)}";
            second[columns.IndexOf("LoginName")] = "TEST0";
            second[columns.IndexOf("Vault")] = null;
            second[columns.IndexOf("Characters")] = new JsonArray();
            rows.Add(second);
        });
        Assert.That(this.GetErrors(), Is.EqualTo(new[] { "Account.json: the LoginName test0 is there 2 times." }));
    }

    /// <summary>The accounts need the objects of the game.</summary>
    [Test]
    public void GameComesFirst()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var game = GameTableReader.Read(this._files.GetValueOrDefault);
        Assert.That(() => game.AddAccountsTo(context), Throws.InvalidOperationException);
        Assert.That(() => game.ReadAccounts(x => this._files.GetValueOrDefault($"accounts/{x}")).AddAccountsTo(context), Throws.InvalidOperationException);
    }

    /// <summary>The description of the columns, by which others make the tables, is up to date.</summary>
    [Test]
    public void DescriptionIsUpToDate()
    {
        var path = Path.Combine(Path.GetDirectoryName(GetPath())!, "../../src/Core/Persistence.Initialization/Tables/COLUMNS.md");
        if (Environment.GetEnvironmentVariable("HNMO_WRITE_COLUMNS") == "1")
        {
            File.WriteAllText(path, GameTableWriter.Describe());
        }

        Assert.That(File.ReadAllText(path).ReplaceLineEndings("\n"), Is.EqualTo(GameTableWriter.Describe()));

        static string GetPath([CallerFilePath] string path = "") => path;
    }

    private static Guid GetId(int number) => new($"11111111-0000-0000-0000-{number:000000000000}");

    private static T Create<T>(IContext context, int number)
        where T : class
        => (T)context.CreateNewWithId(typeof(T), GetId(number));

    private async Task<GameConfiguration> MakeAsync(IContext context)
    {
        var content = new TableGameContent(this._files.GetValueOrDefault, Encoding.UTF8.GetBytes);
        var result = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        await content.AddTestAccountsAsync(context, result).ConfigureAwait(false);
        await content.AddToAsync(context, result, false).ConfigureAwait(false);
        await content.AddTestAccountsAsync(context, result).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        return result;
    }

    private IReadOnlyList<string> GetErrors()
    {
        using var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        var content = new TableGameContent(this._files.GetValueOrDefault, Encoding.UTF8.GetBytes);
        var errors = Assert.ThrowsAsync<GameTableException>(async () => await content.AddToAsync(context, configuration, false).ConfigureAwait(false))!.Errors;
        Assert.That(configuration.Items, Is.Empty);
        return errors;
    }

    private void Change(string file, Action<JsonArray, List<string>> change)
    {
        var node = JsonNode.Parse(this._files[$"accounts/{file}.json"])!;
        change(node["rows"]!.AsArray(), node["columns"]!.Deserialize<List<string>>()!);
        this._files[$"accounts/{file}.json"] = JsonSerializer.SerializeToUtf8Bytes(node);
    }
}
