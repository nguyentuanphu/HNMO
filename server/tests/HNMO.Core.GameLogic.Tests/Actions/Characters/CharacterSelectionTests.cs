// <copyright file="CharacterSelectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Characters;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for making, deleting and choosing characters.</summary>
[TestFixture]
internal sealed class CharacterSelectionTests
{
    private const string NotCreated = "not created";

    private PlayerWorld _world = null!;
    private TestRestrictions _restrictions = null!;
    private FailingProvider _provider = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;

    private Model.Account Account => (Model.Account)this._player.Account!;

    /// <summary>Makes a player who sees its characters, and a class which can be made.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new() { Restrictions = this._restrictions = new(), Random = new RecordingRandomSource(7) };
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        this._provider = (FailingProvider)(object)proxy;
        (this._provider.Root, this._provider.Inner) = (this._provider, this._world.PersistenceContextProvider);
        this._world.PersistenceContextProvider = proxy;
        (this._world.Configuration.MaximumCharactersPerAccount, this._world.Configuration.CharacterNameRegex) = (5, "^[a-zA-Z0-9]{3,10}$");
        this.AddClass(4);
        ((Model.GameMapDefinition)this._world.SecondMap.Definition).ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.SecondMap.Definition, X1 = 20, X2 = 24, Y1 = 30, Y2 = 34, IsSpawnGate = true });
        (this._player, this._views) = await this._world.LogInAsync().ConfigureAwait(false);
    }

    /// <summary>Lets the player leave.</summary>
    [TearDown]
    public ValueTask TearDownAsync() => this._player.DisposeAsync();

    /// <summary>A new character has the values of its class and stands at the beginning of its map.</summary>
    [Test]
    public async Task CreateAsync()
    {
        this.Own("Other", 0);
        this.Own("Another", 2);
        var log = await this.CreateAsync("Hero").ConfigureAwait(false);
        var character = this.Account.Characters.Last();
        Assert.That(log, Is.EqualTo(new[] { "created Hero 1" }));
        Assert.That((character.Name, character.CharacterClass!.Number, character.CharacterSlot, character.CurrentMap, character.CreateDate), Is.EqualTo(("Hero", (byte)4, (byte)1, this._world.SecondMap.Definition, this._world.Clock.UtcNow)));
        Assert.That((character.PositionX, character.PositionY), Is.EqualTo((character.PositionX, character.PositionY)).And.Matches<(byte X, byte Y)>(x => x.X is >= 20 and <= 24 && x.Y is >= 30 and <= 34));
        Assert.That(character.Attributes.Select(x => (x.Definition, x.Value)), Is.EquivalentTo(new[] { (Stats.Level, 1f), (Stats.BaseStrength, 28f), (Stats.CurrentHealth, 110f) }));
        Assert.That((character.Inventory, character.LevelUpPoints, character.State), Is.EqualTo((character.Inventory, 0, HeroState.New)));
        Assert.That(character.Inventory!.Items, Is.Empty);
        Assert.That(this._provider.Log, Does.Contain("SaveChangesAsync"));

        await new SelectCharacterAction().SelectCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        Assert.That((this._player.SelectedCharacter, this._player.CurrentMap, this._player.PlayerState.CurrentState), Is.EqualTo((character, this._world.SecondMap, PlayerState.EnteredWorld)));
    }

    /// <summary>When no character is made.</summary>
    /// <param name="reason">Why not.</param>
    [TestCase("name")]
    [TestCase("too long")]
    [TestCase("broken pattern")]
    [TestCase("banned word")]
    [TestCase("taken")]
    [TestCase("full")]
    [TestCase("host's maximum")]
    [TestCase("unknown class")]
    [TestCase("not at the beginning")]
    [TestCase("inactive class")]
    [TestCase("inactive map")]
    [TestCase("no map")]
    [TestCase("level")]
    [TestCase("no gate")]
    [TestCase("not saved")]
    public async Task NotCreatedAsync(string reason)
    {
        var characterClass = this._world.Configuration.CharacterClasses.Single();
        var home = (Model.GameMapDefinition)this._world.SecondMap.Definition;
        var (name, number, text, errors) = ("Hero", 4, string.Empty, 0);
        switch (reason)
        {
            case "name":
                name = "He";
                break;
            case "too long":
                (name, this._world.Configuration.CharacterNameRegex) = ("Hero0123456", null);
                break;
            case "broken pattern":
                (this._world.Configuration.CharacterNameRegex, errors) = ("[", 1);
                break;
            case "banned word":
                this._world.CharacterRules = new Rules { IsNameBanned = true };
                break;
            case "taken":
                var other = this._player.PersistenceContext.CreateNew<Character>();
                other.Name = "hERO";
                await this._player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
                text = PlayerMessage.CharacterWithNameAlreadyExists;
                break;
            case "full":
                this._world.Configuration.MaximumCharactersPerAccount = 10;
                Enumerable.Range(0, 5).ToList().ForEach(x => this.Own($"Old{x}", (byte)x));
                text = "All character slots are full.";
                break;
            case "host's maximum":
                this._world.Configuration.MaximumCharactersPerAccount = 1;
                this.Own("Old", 0);
                text = "All character slots are full.";
                break;
            case "unknown class":
                number = 5;
                break;
            case "not at the beginning":
                characterClass.CanGetCreated = false;
                break;
            case "inactive class":
                characterClass.IsActive = false;
                break;
            case "inactive map":
                home.IsActive = false;
                break;
            case "no map":
                characterClass.HomeMap = null;
                break;
            case "level":
                characterClass.LevelRequirementByCreation = 220;
                this.Own("Old", 0, 219);
                text = PlayerMessage.CharacterClassNeedsLevel;
                break;
            case "no gate":
                home.ExitGates.Single().IsSpawnGate = false;
                errors = 1;
                break;
            case "not saved":
                this._provider.IsFailing = true;
                errors = 1;
                break;
        }

        var count = this.Account.Characters.Count;
        this._provider.Log.Clear();
        Assert.That(await this.CreateAsync(name, number).ConfigureAwait(false), Is.EqualTo(text.Length > 0 ? [$"BlueNormal: {text}", NotCreated] : new[] { NotCreated }));
        Assert.That((this.Account.Characters.Count, this._world.Logger.Errors.Count), Is.EqualTo((count, errors)));
        Assert.That(this._provider.Log.Count(x => x == "DeleteAsync"), Is.EqualTo(reason == "not saved" ? 1 : 0));
    }

    /// <summary>A class which needs a level can be made with one strong character, or if it was unlocked.</summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="isUnlocked">Whether the class was unlocked.</param>
    [TestCase(220, false)]
    [TestCase(1, true)]
    public async Task StrongClassAsync(int level, bool isUnlocked)
    {
        var characterClass = this._world.Configuration.CharacterClasses.Single();
        characterClass.LevelRequirementByCreation = 220;
        this.Own("Old", 0, level);
        if (isUnlocked)
        {
            this.Account.UnlockedCharacterClasses.Add(characterClass);
        }

        Assert.That(await this.CreateAsync("Hero").ConfigureAwait(false), Is.EqualTo(new[] { "created Hero 1" }));
    }

    /// <summary>The realm of the old times has only some classes and maps. CHAR-CREATE-CLASSIC-001 of the vectors is one of the cases.</summary>
    /// <param name="number">The number of the class.</param>
    /// <param name="map">The number of its first map.</param>
    /// <param name="isMade">Whether it can be made.</param>
    [TestCase(4, 0, true)]
    [TestCase(12, 3, true)]
    [TestCase(16, 0, false)]
    [TestCase(20, 0, false)]
    [TestCase(24, 0, false)]
    [TestCase(4, 51, false)]
    public async Task ClassicAsync(int number, short map, bool isMade)
    {
        this._world.Realm = RealmKind.Classic;
        this._world.Configuration.CharacterClasses.Single().Number = (byte)number;
        this._world.SecondMap.Definition.Number = map;
        this._world.AddMap(this._world.SecondMap);
        Assert.That(await this.CreateAsync("LordTest", number).ConfigureAwait(false), Is.EqualTo(isMade ? ["created LordTest 0"] : new[] { NotCreated }));
    }

    /// <summary>The maps of the realms.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="number">The number of the map.</param>
    /// <param name="discriminator">Which of the maps with this number.</param>
    /// <param name="isAllowed">Whether the realm has it.</param>
    [TestCase(RealmKind.SeasonSix, 81, 0, true)]
    [TestCase(RealmKind.SeasonNine, 91, 0, true)]
    [TestCase(RealmKind.Arena, 6, 0, true)]
    [TestCase(RealmKind.Classic, 0, 0, true)]
    [TestCase(RealmKind.Classic, 8, 0, true)]
    [TestCase(RealmKind.Classic, 9, 0, false)]
    [TestCase(RealmKind.Classic, 9, 1, true)]
    [TestCase(RealmKind.Classic, 9, 4, true)]
    [TestCase(RealmKind.Classic, 9, 5, false)]
    [TestCase(RealmKind.Classic, 10, 0, true)]
    [TestCase(RealmKind.Classic, 16, 0, true)]
    [TestCase(RealmKind.Classic, 17, 0, false)]
    public void MapsOfRealms(RealmKind realm, short number, int discriminator, bool isAllowed)
        => Assert.That(CharacterRules.Instance.IsMapAllowed(realm, new Model.GameMapDefinition { Number = number, Discriminator = discriminator }), Is.EqualTo(isAllowed));

    /// <summary>Only the right code deletes a character.</summary>
    /// <param name="code">The code.</param>
    /// <param name="stored">The stored one.</param>
    /// <param name="result">The answer.</param>
    [TestCase("1234567", "1234567", CharacterDeleteResult.Successful)]
    [TestCase("1234568", "1234567", CharacterDeleteResult.WrongSecurityCode)]
    [TestCase("", "", CharacterDeleteResult.WrongSecurityCode)]
    [TestCase("general", "1234567", CharacterDeleteResult.Successful)]
    public async Task DeleteAsync(string code, string stored, CharacterDeleteResult result)
    {
        this.Own("Hero", 0);
        this.Own("Other", 1);
        (this.Account.SecurityCode, this.Account.PasswordHash) = (stored, BCrypt.Net.BCrypt.HashPassword("general", 4));
        Assert.That(await this.DeleteAsync("Hero", code).ConfigureAwait(false), Is.EqualTo(new[] { $"delete {result}" }));
        Assert.That(this.Account.Characters.Select(x => x.Name), Is.EqualTo(result == CharacterDeleteResult.Successful ? ["Other"] : new[] { "Hero", "Other" }));
        Assert.That(this._provider.Log.Count(x => x is "DeleteAsync" or "SaveChangesAsync"), Is.EqualTo(result == CharacterDeleteResult.Successful ? 2 : 0));
    }

    /// <summary>When a character can't be deleted. CHAR-DELETE-001 of the vectors is the one of the guild.</summary>
    /// <param name="reason">Why not.</param>
    [TestCase("other name")]
    [TestCase("guild")]
    [TestCase("sale")]
    [TestCase("locked")]
    [TestCase("not saved")]
    public async Task NotDeletedAsync(string reason)
    {
        var character = this.Own("GuildHero", 0);
        this.Account.SecurityCode = "1234567";
        var expected = new List<string> { "delete Unsuccessful" };
        switch (reason)
        {
            case "guild":
                this._world.Servers.Answers[nameof(IGuildServer.GetGuildPositionAsync)] = x => x[0] is Guid id && id == character.Id ? GuildPosition.NormalMember : null;
                expected.Insert(0, $"BlueNormal: {PlayerMessage.CantDeleteGuildMember}");
                break;
            case "sale":
                this._restrictions.PendingSales.Add(character);
                break;
            case "locked":
                this._restrictions.Locked.Add(RestrictedAction.DeleteCharacter);
                expected.Insert(0, "BlueNormal: locked");
                break;
            case "not saved":
                this._provider.IsFailing = true;
                expected.Insert(0, $"BlueNormal: {PlayerMessage.DatabaseInterruptedLogInAgain}");
                break;
        }

        Assert.That(await this.DeleteAsync(reason == "other name" ? "Hero" : "GuildHero", "1234567").ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(this._player.PlayerState.CurrentState, Is.EqualTo(reason == "not saved" ? PlayerState.Finished : PlayerState.CharacterSelection));
        Assert.That(this.Account.Characters, reason == "not saved" ? Is.Empty : Is.EqualTo(new[] { character }));
    }

    /// <summary>The plug-ins hear of new and deleted characters before the end of the request.</summary>
    [Test]
    public async Task PlugInsAsync()
    {
        var plugIn = new Listener();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<ICharacterCreatedPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<ICharacterDeletedPlugIn>(plugIn);
        this.Account.SecurityCode = "1234567";
        await this.CreateAsync("Hero").ConfigureAwait(false);
        await this.DeleteAsync("Hero", "1234567").ConfigureAwait(false);
        Assert.That(plugIn.Log, Is.EqualTo(new[] { "new Hero", "gone Hero" }));
    }

    /// <summary>Who asks for something impossible is disconnected.</summary>
    /// <param name="reason">What is wrong.</param>
    [TestCase("other name")]
    [TestCase("banned")]
    [TestCase("no list")]
    [TestCase("no map")]
    public async Task NotSelectedAsync(string reason)
    {
        var character = this.Own("Hero", 0);
        character.CharacterStatus = reason == "banned" ? CharacterStatus.Banned : CharacterStatus.Normal;
        character.CurrentMap = reason == "no map" ? new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 99 } : character.CurrentMap;
        if (reason == "no list")
        {
            await this._player.DisposeAsync().ConfigureAwait(false);
            (this._player, this._views) = await this._world.LogInAsync(PlayerState.Authenticated).ConfigureAwait(false);
            this.Account.Characters.Add(character);
        }

        await new SelectCharacterAction().SelectCharacterAsync(this._player, reason == "other name" ? "hero" : "Hero").ConfigureAwait(false);
        Assert.That((this._player.PlayerState.CurrentState, this._player.SelectedCharacter), Is.EqualTo((PlayerState.Finished, (Character?)null)));
        var expectedBannedNotice = this._world.AccountBlocks.CreateNotice(new("Character is currently banned.", "Nhân vật hiện đang bị khóa.", string.Empty, null) { Kind = HNMO.GameLogic.Limits.BlockKind.Character });
        Assert.That(this._views.TakeLog(), reason == "banned" ? Is.EqualTo(new[] { "notice " + expectedBannedNotice.Json, "BlueNormal: " + expectedBannedNotice.Text }) : Is.Empty);
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(reason == "no map" ? 1 : 0));
    }

    /// <summary>A block of the character refuses it until it ends. One which ran out also ends the stored ban.</summary>
    /// <param name="minutes">The minutes until the end; 0 if there is none.</param>
    /// <param name="passed">The minutes which have passed.</param>
    /// <param name="isSelected">Whether the character is played.</param>
    /// <returns>The task.</returns>
    [TestCase(5, 4, false)]
    [TestCase(5, 5, true)]
    [TestCase(0, 9_999, false)]
    public async Task BlockedAsync(int minutes, int passed, bool isSelected)
    {
        this.Own("Hero", 0).CharacterStatus = CharacterStatus.Banned;
        var now = this._world.Clock.UtcNow;
        var block = new AccountBlock("Reason", "Lý do", "Host", minutes == 0 ? null : now.AddMinutes(minutes)) { Kind = BlockKind.Character };
        await this._world.AccountBlocks.AddAsync("HERO", block, now).ConfigureAwait(false);
        this._world.Clock.Advance(passed * 60_000);
        await new SelectCharacterAction().SelectCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        Assert.That(this._player.PlayerState.CurrentState, Is.EqualTo(isSelected ? PlayerState.EnteredWorld : PlayerState.Finished));
        var expectedNotice = this._world.AccountBlocks.CreateNotice(block);
        Assert.That(this._views.TakeLog(), isSelected ? Has.None.Contains("Reason") : Is.EqualTo(new[] { "notice " + expectedNotice.Json, "BlueNormal: " + expectedNotice.Text }));
    }

    /// <summary>Nobody gets in if the list of the blocks can't be read.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoBlockListAsync()
    {
        this.Own("Hero", 0);
        this._world.AccountBlocks = null!;
        await new SelectCharacterAction().SelectCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        Assert.That((this._player.PlayerState.CurrentState, this._world.Logger.Errors.Count), Is.EqualTo((PlayerState.Finished, 1)));
    }

    /// <summary>The rules can choose which character is played.</summary>
    [Test]
    public async Task OtherCharacterAsync()
    {
        this.Own("Hero", 0);
        var other = this._world.Character();
        this._world.CharacterRules = new Rules { Played = other };
        await new SelectCharacterAction().SelectCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter, Is.SameAs(other));
    }

    /// <summary>After the login, and as often as the client wants, the list is shown. In the world it isn't.</summary>
    [Test]
    public async Task ListAndFocusAsync()
    {
        var character = this.Own("Hero", 0);
        await this._player.DisposeAsync().ConfigureAwait(false);
        (this._player, this._views) = await this._world.LogInAsync(PlayerState.Authenticated).ConfigureAwait(false);
        this.Account.Characters.Add(character);
        var (list, focus) = (new RequestCharacterListAction(), new FocusCharacterAction());
        await focus.FocusCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        await list.RequestCharacterListAsync(this._player).ConfigureAwait(false);
        await list.RequestCharacterListAsync(this._player).ConfigureAwait(false);
        await focus.FocusCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        await focus.FocusCharacterAsync(this._player, "Other").ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Is.EqualTo(new[] { "list Hero", "list Hero", "focus Hero" }));
        await new SelectCharacterAction().SelectCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        this._views.TakeLog();
        await list.RequestCharacterListAsync(this._player).ConfigureAwait(false);
        await focus.FocusCharacterAsync(this._player, "Hero").ConfigureAwait(false);
        await this.CreateAsync("Second").ConfigureAwait(false);
        await this.DeleteAsync("Hero", string.Empty).ConfigureAwait(false);
        Assert.That((this._views.TakeLog().Length, this.Account.Characters.Count), Is.EqualTo((0, 1)));
    }

    private void AddClass(byte number)
    {
        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, Name = "Kind", CanGetCreated = true, HomeMap = this._world.SecondMap.Definition };
        foreach (var (stat, value) in new[] { (Stats.Level, 1f), (Stats.BaseStrength, 28f), (Stats.CurrentHealth, 110f) })
        {
            result.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(stat), value, false) { Id = Guid.NewGuid() });
        }

        this._world.Configuration.CharacterClasses.Add(result);
    }

    private Model.Character Own(string name, byte slot, int level = 1)
    {
        var result = this._world.Character();
        (result.Name, result.CharacterSlot) = (name, slot);
        result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), level) { Id = Guid.NewGuid() });
        this.Account.Characters.Add(result);
        return result;
    }

    private async Task<string[]> CreateAsync(string name, int number = 4)
    {
        await new CreateCharacterAction().CreateCharacterAsync(this._player, name, number).ConfigureAwait(false);
        return this._views.TakeLog();
    }

    private async Task<string[]> DeleteAsync(string name, string code)
    {
        await new DeleteCharacterAction().DeleteCharacterAsync(this._player, name, code).ConfigureAwait(false);
        return this._views.TakeLog();
    }

    private sealed class Rules : ICharacterRules
    {
        public bool IsNameBanned { get; init; }

        public Character? Played { get; init; }

        public bool IsClassAllowed(RealmKind realm, CharacterClass characterClass) => true;

        public bool IsMapAllowed(RealmKind realm, GameMapDefinition map) => true;

        public ValueTask<bool> IsNameAllowedAsync(string name) => new(!this.IsNameBanned);

        public ValueTask RefundMasterSkillsAsync(Player player, Character character) => default;

        public ValueTask<Character> GetPlayedCharacterAsync(Player player, Character character) => new(this.Played ?? character);
    }

    [System.Runtime.InteropServices.Guid("7C1B0C52-5D0E-4C59-9E0B-3E4E2B7E6A11")]
    private sealed class Listener : ICharacterCreatedPlugIn, ICharacterDeletedPlugIn
    {
        public List<string> Log { get; } = [];

        public ValueTask CharacterCreatedAsync(Player player, Character character) => this.Write("new", character);

        public ValueTask CharacterDeletedAsync(Player player, Character character) => this.Write("gone", character);

        private ValueTask Write(string what, Character character)
        {
            this.Log.Add($"{what} {character.Name}");
            return default;
        }
    }
}
