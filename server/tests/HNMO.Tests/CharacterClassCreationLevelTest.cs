// <copyright file="CharacterClassCreationLevelTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Persistence.InMemory;

/// <summary>
/// A new character of the HNMO Arena has the level and stats of its class template at once: the character choice showed
/// level 1 until it had entered the world for the first time.
/// </summary>
[TestFixture]
public class ArenaNewCharacterTest
{
    /// <summary>Every class of the default templates gets its level, stats and experience; the vital attributes stay.</summary>
    /// <param name="classNumber">The character class number.</param>
    [TestCase(0)]
    [TestCase(4)]
    [TestCase(16)]
    public void NewCharacterHasTheTemplateLevelAndStats(int classNumber)
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var characterClass = context.CreateNew<CharacterClass>();
        characterClass.Number = (byte)classNumber;
        var character = context.CreateNew<Character>();
        character.CharacterClass = characterClass;
        character.LevelUpPoints = 5;
        foreach (var definition in new[] { Stats.Level, Stats.BaseStrength, Stats.BaseEnergy, Stats.CurrentHealth })
        {
            character.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(definition, 1));
        }

        var plugIn = new ArenaPlugIn();
        var template = plugIn.TemplateOf(classNumber)!;
        var table = Enumerable.Range(0, 401).Select(level => level * 1000L).ToArray();

        Assert.That(plugIn.ApplyLevelAndStats(character, 400, table), Is.True);

        float ValueOf(AttributeDefinition definition) => character.Attributes.Single(a => a.Definition == definition).Value;
        Assert.Multiple(() =>
        {
            Assert.That(template.Level, Is.GreaterThan(1));
            Assert.That(ValueOf(Stats.Level), Is.EqualTo(template.Level));
            Assert.That(ValueOf(Stats.BaseStrength), Is.EqualTo(template.Strength));
            Assert.That(ValueOf(Stats.BaseEnergy), Is.EqualTo(template.Energy));
            Assert.That(ValueOf(Stats.CurrentHealth), Is.EqualTo(1));
            Assert.That(character.Experience, Is.EqualTo(template.Level * 1000L));
            Assert.That(character.LevelUpPoints, Is.Zero);
        });
    }

    /// <summary>Season 6.3, Season 9 and Classic: a new character stays at level 1 (this test program is Season 6.3).</summary>
    [Test]
    public void OutsideTheArenaNothingChanges()
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var character = context.CreateNew<Character>();
        character.CharacterClass = context.CreateNew<CharacterClass>();
        character.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 1));

        new ArenaPlugIn().PrepareNewCharacter(character, 400, [0, 0]);

        Assert.That(character.Attributes.Single().Value, Is.EqualTo(1));
    }
}

/// <summary>
/// Magic Gladiator (220), Dark Lord (250) and Rage Fighter (150) need a character of the account at that level
/// before they can be created; the creation didn't check it.
/// </summary>
[TestFixture]
public class CharacterClassCreationLevelTest
{
    /// <summary>A class with a level requirement is available once unlocked or once a character has the level.</summary>
    [Test]
    public void ClassWithLevelRequirementNeedsUnlockOrLevel()
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var levelDefinition = context.CreateNew<AttributeDefinition>();
        levelDefinition.Id = Stats.Level.Id;
        var knight = context.CreateNew<CharacterClass>();
        knight.Number = 16;
        var gladiator = context.CreateNew<CharacterClass>();
        gladiator.Number = 48;
        gladiator.LevelRequirementByCreation = 220;

        var account = context.CreateNew<Account>();
        var character = context.CreateNew<Character>();
        var level = new HNMO.Persistence.BasicModel.StatAttribute(levelDefinition, 150);
        character.Attributes.Add(level);
        account.Characters.Add(character);

        Assert.Multiple(() =>
        {
            Assert.That(CreateCharacterAction.IsClassAvailable(account, knight), Is.True, "no requirement");
            Assert.That(CreateCharacterAction.IsClassAvailable(account, gladiator), Is.False, "level 150 < 220");
        });

        level.Value = 220;
        Assert.That(CreateCharacterAction.IsClassAvailable(account, gladiator), Is.True, "a character of level 220");

        level.Value = 1;
        account.UnlockedCharacterClasses.Add(gladiator);
        Assert.That(CreateCharacterAction.IsClassAvailable(account, gladiator), Is.True, "unlocked");
    }

    /// <summary>
    /// The character list tells the client which classes the account may create: exactly the ones the server accepts, also
    /// when that is only the Summoner, which needs nothing.
    /// </summary>
    [Test]
    public void TheListOffersExactlyTheClassesWhichTheServerAccepts()
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var home = context.CreateNew<GameMapDefinition>();
        home.IsActive = true;
        void AddClass(byte number, byte flag, short level, bool canGetCreated = true, bool isActive = true)
        {
            var characterClass = context.CreateNew<CharacterClass>();
            (characterClass.Number, characterClass.CreationAllowedFlag, characterClass.LevelRequirementByCreation, characterClass.CanGetCreated) = (number, flag, level, canGetCreated);
            (characterClass.IsActive, characterClass.HomeMap) = (isActive, home);
            configuration.CharacterClasses.Add(characterClass);
        }

        AddClass(4, 0, 0);
        AddClass(20, 1, 0);
        AddClass(16, 2, 250);
        AddClass(12, 4, 220);
        AddClass(24, 8, 150);
        AddClass(25, 8, 0, canGetCreated: false);
        AddClass(26, 16, 0, isActive: false);

        var levelDefinition = context.CreateNew<AttributeDefinition>();
        levelDefinition.Id = Stats.Level.Id;
        var account = context.CreateNew<Account>();
        Assert.That(CreateCharacterAction.GetCreationFlags(account, configuration), Is.EqualTo(1), "no character yet");

        var character = context.CreateNew<Character>();
        var level = new HNMO.Persistence.BasicModel.StatAttribute(levelDefinition, 1);
        character.Attributes.Add(level);
        account.Characters.Add(character);
        foreach (var (value, flags) in new[] { (149, 1), (150, 9), (220, 13), (250, 15) })
        {
            level.Value = value;
            Assert.That(CreateCharacterAction.GetCreationFlags(account, configuration), Is.EqualTo(flags), $"level {value}");
        }

        level.Value = 1;
        account.UnlockedCharacterClasses.Add(configuration.CharacterClasses.Single(c => c.Number == 16));
        Assert.That(CreateCharacterAction.GetCreationFlags(account, configuration), Is.EqualTo(3), "Dark Lord unlocked");

        home.IsActive = false;
        Assert.That(CreateCharacterAction.GetCreationFlags(account, configuration), Is.Zero, "no map to start on");
    }

    /// <summary>Raising a class's creation level requirement prevents UnlockCharacterAtLevelBase from unlocking at the old default level.</summary>
    [Test]
    public async ValueTask RaisedLevelRequirementPreventsUnlockAtDefaultLevelAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext([]);
        var darkLord = new HNMO.Persistence.BasicModel.CharacterClass
        {
            Number = 16,
            Name = "Dark Lord",
            LevelRequirementByCreation = 300,
            IsActive = true,
        };
        ctx.Configuration.CharacterClasses.Add(darkLord);

        var player = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 250;

        var plugIn = new HNMO.GameLogic.PlugIns.UnlockCharacterClass.UnlockDarkLordAtLevel250();
        plugIn.CharacterLeveledUp(player);
        Assert.That(player.Account!.UnlockedCharacterClasses, Is.Empty, "level 250 must not unlock when requirement was raised to 300");

        player.Attributes![Stats.Level] = 300;
        plugIn.CharacterLeveledUp(player);
        Assert.That(player.Account.UnlockedCharacterClasses, Has.Count.EqualTo(1));
    }
}

/// <summary>
/// Creating a character when the account is already full reports the full-account message
/// instead of letting the client assume the name is taken.
/// </summary>
[TestFixture]
public class CreateCharacterAccountFullTest
{
    /// <summary>Full account sends AccountCharacterSlotsFull in EN and VI.</summary>
    [Test]
    public async ValueTask CreateCharacterWhenAccountIsFullReportsFullAccountAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext([]);
        var characterClass = new HNMO.Persistence.BasicModel.CharacterClass
        {
            Number = 4,
            CanGetCreated = true,
            IsActive = true,
            HomeMap = ctx.Configuration.Maps.Single(),
        };
        ctx.Configuration.CharacterClasses.Add(characterClass);
        ctx.Configuration.MaximumCharactersPerAccount = 2;

        var player = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        var c0 = new HNMO.Persistence.BasicModel.Character { Name = "Hero0", CharacterSlot = 0 };
        var c1 = new HNMO.Persistence.BasicModel.Character { Name = "Hero1", CharacterSlot = 1 };
        Moq.Mock.Get(player.Account!).Setup(a => a.Characters).Returns(new List<Character> { c0, c1 });
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        await new CreateCharacterAction().CreateCharacterAsync(player, "Hero2", characterClass.Number).ConfigureAwait(false);

        Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(
                v => v.ShowMessageAsync(
                    Moq.It.Is<string>(m => m.Contains("maximum number of characters", StringComparison.OrdinalIgnoreCase)),
                    HNMO.Interfaces.MessageType.BlueNormal),
                Moq.Times.Once);
    }
}
