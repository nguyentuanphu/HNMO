// <copyright file="DatabaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using GuildPosition = HNMO.Interfaces.GuildPosition;
using LocalizedString = HNMO.Interfaces.LocalizedString;

/// <summary>Stores objects in a real database and reads them again.</summary>
[TestFixture]
public class DatabaseTests
{
    private TestDatabase _database = null!;

    /// <summary>Creates the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync() => this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._database is { } database)
        {
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Each column of each table gives back what was put into it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachColumnIsStoredAsync()
    {
        await using var context = new EntityDataContext(this._database.Options);
        await using var transaction = await context.Database.BeginTransactionAsync().ConfigureAwait(false);

        // The objects refer to others which don't exist.
        await context.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica").ConfigureAwait(false);
        var expected = new Dictionary<(IEntityType Type, string Key), object?[]>();
        var number = 0;
        foreach (var type in context.Model.GetEntityTypes())
        {
            var entry = context.Entry(Activator.CreateInstance(type.ClrType)!);
            foreach (var property in type.GetProperties())
            {
                entry.Property(property.Name).CurrentValue = GetSample(property, ++number);
            }

            entry.State = EntityState.Added;
            expected.Add((type, GetKey(entry)), [.. type.GetProperties().Select(x => entry.Property(x.Name).CurrentValue)]);
        }

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.EqualTo(132));
        context.ChangeTracker.Clear();
        foreach (var (type, key) in expected.Keys)
        {
            var values = type.FindPrimaryKey()!.Properties.Select(x => expected[(type, key)][type.GetProperties().ToList().IndexOf(x)]).ToArray();
            var stored = await context.FindAsync(type.ClrType, values).ConfigureAwait(false);
            Assert.That(stored, Is.Not.Null, type.DisplayName());
            var entry = context.Entry(stored!);
            Assert.That(type.GetProperties().Select(x => entry.Property(x.Name).CurrentValue), Is.EqualTo(expected[(type, key)]), type.DisplayName());
            Assert.That(entry.State, Is.EqualTo(EntityState.Unchanged));
        }
    }

    /// <summary>An account is stored with everything which belongs to it, and the entries between two tables, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountIsStoredWithItsPartsAsync()
    {
        var level = new AttributeDefinition(Guid.NewGuid(), "Level", "The level");
        var characterClass = new CharacterClass { Name = "Knight||vi=Hiệp sĩ" };
        var definition = new ItemDefinition { Name = "Sword" };
        var game = new GameConfiguration { ExperienceFormula = "1" };
        game.Attributes.Add(level);
        game.CharacterClasses.Add(characterClass);
        game.Items.Add(definition);
        definition.QualifiedCharacters.Add(characterClass);
        characterClass.BaseAttributeValues.Add(new ConstValueAttribute(3, level));
        var account = new Account { LoginName = "name1", Vault = new ItemStorage() };
        account.UnlockedCharacterClasses.Add(characterClass);
        var character = new Character { Name = "Hero", CharacterClass = characterClass, Inventory = new ItemStorage { Money = 7 } };
        account.Characters.Add(character);
        character.Attributes.Add(new StatAttribute(level, 12));
        character.Letters.Add(new LetterHeader { Subject = "Hello" });
        character.Inventory.Items.Add(new Item { Definition = definition, ItemSlot = 5 });
        await using (var context = new EntityDataContext(this._database.Options))
        {
            context.AddRange(game, account);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That((game.Id.Version, character.Id.Version, character.CharacterClassId, character.InventoryId), Is.EqualTo((7, 7, characterClass.Id, character.Inventory.GetId())));
        await using (var context = new EntityDataContext(this._database.Options))
        {
            await context.Set<GameConfiguration>().Include(x => x.RawAttributes).Include(x => x.RawItems).ThenInclude(x => x.JoinedQualifiedCharacters)
                .Include(x => x.RawCharacterClasses).ThenInclude(x => x.RawBaseAttributeValues).AsSplitQuery().SingleAsync(x => x.Id == game.Id).ConfigureAwait(false);
            var stored = await context.Set<Account>().Include(x => x.RawVault).Include(x => x.JoinedUnlockedCharacterClasses)
                .Include(x => x.RawCharacters).ThenInclude(x => x.RawAttributes).Include(x => x.RawCharacters).ThenInclude(x => x.RawLetters)
                .Include(x => x.RawCharacters).ThenInclude(x => x.RawInventory!.RawItems).AsSplitQuery().SingleAsync(x => x.LoginName == "name1").ConfigureAwait(false);
            var hero = stored.Characters.Single();
            Assert.That((stored.LanguageIsoCode, stored.Vault!.Items.Count, hero.Inventory!.Money), Is.EqualTo(("en", 0, 7)));
            Assert.That(stored.UnlockedCharacterClasses.Single().Name.Value, Is.EqualTo("Knight||vi=Hiệp sĩ"));
            Assert.That(hero.CharacterClass, Is.SameAs(stored.UnlockedCharacterClasses.Single()));
            Assert.That(hero.CharacterClass!.BaseAttributeValues.Select(x => (x.Value, x.Definition.Designation)), Is.EqualTo(new[] { (3f, "Level") }));
            Assert.That(hero.Attributes.Select(x => (x.Value, x.Definition.Designation)), Is.EqualTo(new[] { (12f, "Level") }));
            Assert.That((((LetterHeader)hero.Letters.Single()).ReceiverId, hero.Letters.Single().Subject), Is.EqualTo((hero.GetId(), "Hello")));
            var item = (Item)hero.Inventory.Items.Single();
            Assert.That((item.ItemSlot, item.RawItemStorage, item.Definition!.Name.Value), Is.EqualTo(((byte)5, hero.Inventory, "Sword")));
            Assert.That(item.Definition.QualifiedCharacters, Is.EqualTo(new[] { hero.CharacterClass }));
            stored.UnlockedCharacterClasses.Clear();
            hero.CurrentMap = new GameMapDefinition { Name = "Town" };
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.EqualTo(3));
        }

        await using (var context = new EntityDataContext(this._database.Options))
        {
            Assert.That(await context.Set<AccountCharacterClass>().CountAsync(x => x.AccountId == account.Id).ConfigureAwait(false), Is.Zero);
            Assert.That((await context.Set<Character>().Include(x => x.RawCurrentMap).SingleAsync(x => x.Id == character.Id).ConfigureAwait(false)).CurrentMap!.Name.Value, Is.EqualTo("Town"));
            context.Remove(await context.Set<Account>().SingleAsync(x => x.Id == account.Id).ConfigureAwait(false));
            await context.SaveChangesAsync().ConfigureAwait(false);
            Assert.That(await context.Set<Character>().AnyAsync(x => x.Id == character.Id).ConfigureAwait(false), Is.False);
            Assert.That(await context.Set<LetterHeader>().AnyAsync().ConfigureAwait(false), Is.False);
        }
    }

    /// <summary>What is still missing gets the default of the table.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingValuesGetTheirDefaultAsync()
    {
        var game = new GameConfiguration { CastleSiegeConfiguration = new CastleSiegeConfiguration { MaxAttackingGuilds = 0, RegisterMinLevel = 1 } };
        var server = new GameServerDefinition { PvpEnabled = false };
        await using var context = new EntityDataContext(this._database.Options);
        context.AddRange(game, server);
        await context.SaveChangesAsync().ConfigureAwait(false);
        await context.Entry(server).ReloadAsync().ConfigureAwait(false);
        Assert.That((game.ExcellentItemDropLevelDelta, game.ItemDropDuration, game.MoneyDropDuration), Is.EqualTo(((byte)25, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(15))));
        Assert.That(game.ExperienceFormula, Does.StartWith("if(level == 0, 0,"));
        Assert.That(game.MasterExperienceFormula, Does.StartWith("(505 * level"));
        Assert.That((game.CastleSiegeConfiguration.MaxAttackingGuilds, game.CastleSiegeConfiguration.RegisterMinLevel), Is.EqualTo((3, 1)));
        Assert.That(server.PvpEnabled, Is.False);
    }

    /// <summary>CTX-05: what is only read isn't changed, and a new object belongs to the configuration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyTheEditedTypeIsChangedAsync()
    {
        var game = new GameConfiguration();
        var definition = new ItemDefinition { Name = "Axe" };
        game.Items.Add(definition);
        await using (var context = new EntityDataContext(this._database.Options))
        {
            context.Add(game);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var monster = new MonsterDefinition { Designation = "Shop", MerchantStore = new ItemStorage() };
        await using (var context = TypedContext.Create(typeof(HNMO.DataModel.Configuration.MonsterDefinition), this._database.Options))
        {
            context.CurrentGameConfigurationId = game.Id;
            var readOnly = await context.Set<ItemDefinition>().SingleAsync(x => x.Id == definition.Id).ConfigureAwait(false);
            readOnly.Name = "Changed";
            monster.MerchantStore.Items.Add(new Item { Definition = readOnly });
            context.Add(monster);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.EqualTo(3));
            Assert.That(context.Entry(readOnly).State, Is.EqualTo(EntityState.Unchanged));
            Assert.That(context.ChangeTracker.Entries<GameConfiguration>(), Is.Empty);
        }

        await using (var context = new EntityDataContext(this._database.Options))
        {
            var stored = await context.Set<GameConfiguration>().Include(x => x.RawItems).Include(x => x.RawMonsters).AsSplitQuery().SingleAsync(x => x.Id == game.Id).ConfigureAwait(false);
            Assert.That((stored.Monsters.Single().Designation.Value, stored.Items.Single().Name.Value), Is.EqualTo(("Shop", "Axe")));
        }

        await using (var context = TypedContext.Create(typeof(MonsterDefinition), this._database.Options))
        {
            context.CurrentGameConfigurationId = Guid.NewGuid();
            var stored = await context.Set<MonsterDefinition>().SingleAsync(x => x.Id == monster.Id).ConfigureAwait(false);
            stored.Designation = "Smith";
            await context.SaveChangesAsync().ConfigureAwait(false);
            Assert.That(context.Entry(stored).Property("GameConfigurationId").CurrentValue, Is.EqualTo(game.Id), "Only a new object gets the configuration.");
        }
    }

    /// <summary>The context for accounts changes a character without its definitions, and the one for trades moves an item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartialContextsKeepTheOtherColumnsAsync()
    {
        var characterClass = new CharacterClass();
        var definition = new ItemDefinition();
        var item = new Item { Definition = definition };
        var target = new ItemStorage();
        var character = new Character { Name = "Trader", CharacterClass = characterClass, Inventory = new ItemStorage() };
        character.Inventory.Items.Add(item);
        var account = new Account { LoginName = "trader" };
        account.Characters.Add(character);
        await using (var context = new EntityDataContext(this._database.Options))
        {
            context.AddRange(account, definition, target);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await using (var context = new AccountContext(this._database.Options))
        {
            var stored = await context.Set<Account>().Include(x => x.RawCharacters).ThenInclude(x => x.RawInventory!.RawItems).SingleAsync(x => x.Id == account.Id).ConfigureAwait(false);
            var hero = (Character)stored.Characters.Single();
            Assert.That((hero.CharacterClassId, hero.CharacterClass), Is.EqualTo(((Guid?)characterClass.Id, (HNMO.DataModel.Configuration.CharacterClass?)null)));
            hero.Experience = 5;
            hero.Inventory!.Items.Add(new Item { DefinitionId = definition.Id, ItemSlot = 2 });
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.EqualTo(2));
        }

        await using (var context = new TradeContext(this._database.Options))
        {
            (await context.Set<Item>().SingleAsync(x => x.Id == item.Id).ConfigureAwait(false)).ItemStorageId = target.Id;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await using (var context = new EntityDataContext(this._database.Options))
        {
            Assert.That((await context.Set<Item>().SingleAsync(x => x.ItemStorageId == target.Id).ConfigureAwait(false)).DefinitionId, Is.EqualTo(definition.Id));
            var hero = await context.Set<Character>().Include(x => x.RawInventory!.RawItems).SingleAsync(x => x.Id == character.Id).ConfigureAwait(false);
            Assert.That((hero.CharacterClassId, hero.Experience, hero.Inventory!.Items.Single().ItemSlot), Is.EqualTo((characterClass.Id, 5L, (byte)2)));
        }
    }

    /// <summary>The servers for guilds and friends read and write the same tables.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsAndFriendsHaveTheirContextsAsync()
    {
        var characterClass = new CharacterClass();
        var master = new Character { Name = "Master", CharacterClass = characterClass };
        await using (var context = new EntityDataContext(this._database.Options))
        {
            context.Add(master);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await using (var context = new GuildContext(this._database.Options))
        {
            Assert.That(context.Model.GetEntityTypes().Select(x => x.GetTableName()), Is.EquivalentTo(new[] { "Guild", "GuildMember", "Character" }));
            var rival = new Guild { Name = "Rival" };
            var guild = new Guild { Name = "Guild", Hostility = rival };
            guild.Members.Add(new GuildMember { Id = master.Id, Status = GuildPosition.GuildMaster });
            context.Add(guild);
            await context.SaveChangesAsync().ConfigureAwait(false);
            Assert.That((guild.HostilityId, guild.Id.Version), Is.EqualTo((rival.Id, 7)));
            context.ChangeTracker.Clear();
            var stored = await context.Set<Guild>().Include(x => x.RawMembers).Include(x => x.RawHostility).SingleAsync(x => x.Name == "Guild").ConfigureAwait(false);
            Assert.That((stored.Hostility!.Name, stored.Members.Single().Id, stored.Members.Single().GuildId), Is.EqualTo(("Rival", master.Id, guild.Id)));
            Assert.That((await context.Set<CharacterName>().SingleAsync(x => x.Id == master.Id).ConfigureAwait(false)).Name, Is.EqualTo("Master"));
        }

        await using (var context = new FriendContext(this._database.Options))
        {
            Assert.That(context.Model.GetEntityTypes().Select(x => x.GetTableName()), Is.EquivalentTo(new[] { "Friend", "Character" }));
            var friend = new Friend { CharacterId = master.Id, FriendId = Guid.NewGuid(), Accepted = true };
            context.Add(friend);
            await context.SaveChangesAsync().ConfigureAwait(false);
            Assert.That((friend.Id.Version, await context.Set<Friend>().CountAsync(x => x.CharacterId == master.Id && x.Accepted).ConfigureAwait(false)), Is.EqualTo((7, 1)));
        }
    }

    private static string GetKey(EntityEntry entry)
        => string.Join(';', entry.Metadata.FindPrimaryKey()!.Properties.Select(x => entry.Property(x.Name).CurrentValue));

    private static object GetSample(IProperty property, int number) => (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) switch
    {
        var type when type.IsEnum => Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!,
        var type when type == typeof(Guid) => Guid.NewGuid(),
        var type when type == typeof(string) => property.Name == nameof(ItemSlotType.RawItemSlots) ? "1;2;70" : $"{number}"[^Math.Min($"{number}".Length, 3)..],
        var type when type == typeof(LocalizedString) => new LocalizedString($"{number}||vi={number} ơ"),
        var type when type == typeof(DateTime) => new DateTime(2026, 12, 25, 1, 2, 3, DateTimeKind.Utc).AddSeconds(number),
        var type when type == typeof(TimeSpan) => TimeSpan.FromSeconds(number),
        var type when type == typeof(byte[]) => BitConverter.GetBytes(number),
        var type when type == typeof(bool) => true,
        var type when type == typeof(float) => number + 0.25f,
        var type => Convert.ChangeType(number % 100 + 1, type, System.Globalization.CultureInfo.InvariantCulture),
    };
}
