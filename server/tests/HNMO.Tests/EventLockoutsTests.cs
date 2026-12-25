// <copyright file="EventLockoutsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for B57, B58, and B59 event lockouts across all four realms
/// (<c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventLockoutsTests
{
    /// <summary>Resets realm overrides before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        ClassicRules.ActiveOverride = null;
        CastleSiegePlugIn.ArenaOverride = null;
    }

    /// <summary>Resets realm overrides after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = null;
        CastleSiegePlugIn.ArenaOverride = null;
    }

    /// <summary>
    /// B57: In Classic (<c>classic</c>), Lv 350 normal and special characters qualify for Blood Castle 6
    /// and Devil Square 4 (capped at 350), while Lv 351 is rejected and post-0.97d tiers are unavailable.
    /// </summary>
    /// <param name="isSpecialCharacter">Whether the character is a special character (e.g. Magic Gladiator).</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ClassicLevel350EntersBc6AndDs4Async(bool isSpecialCharacter)
    {
        ClassicRules.ActiveOverride = true;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ConfigureCharacterClass(player, isMasterClass: false, isSpecialCharacter: isSpecialCharacter);

        var entranceMap = player.GameContext.Configuration.Maps.First();
        entranceMap.IsActive = true;
        entranceMap.Number = 0; // Lorencia (allowed in Classic)
        entranceMap.Discriminator = 0;
        var entranceGate = new ExitGate { Map = entranceMap, IsSpawnGate = true };

        var bc6 = CreateMiniGame(MiniGameType.BloodCastle, 6, 281, ClassicRules.MaximumLevel, 261, ClassicRules.MaximumLevel, entranceGate);
        var bc7 = CreateMiniGame(MiniGameType.BloodCastle, 7, 331, 400, 311, 400, entranceGate, isActive: false);
        var ds4 = CreateMiniGame(MiniGameType.DevilSquare, 4, 221, ClassicRules.MaximumLevel, 201, ClassicRules.MaximumLevel, entranceGate);
        var ds5 = CreateMiniGame(MiniGameType.DevilSquare, 5, 281, 330, 261, 310, entranceGate, isActive: false);

        Mock.Get(player.GameContext.Configuration)
            .Setup(c => c.MiniGameDefinitions)
            .Returns(new List<MiniGameDefinition> { bc6, bc7, ds4, ds5 });

        player.Attributes![Stats.Level] = 350;
        Assert.Multiple(() =>
        {
            Assert.That(bc6.IsInLevelRange(player), Is.True);
            Assert.That(ds4.IsInLevelRange(player), Is.True);
            Assert.That(player.GetSuitableMiniGameDefinition(MiniGameType.BloodCastle, 6), Is.SameAs(bc6));
            Assert.That(player.GetSuitableMiniGameDefinition(MiniGameType.DevilSquare, 4), Is.SameAs(ds4));
            Assert.That(bc7.IsAvailable(), Is.False);
            Assert.That(ds5.IsAvailable(), Is.False);
        });

        player.Attributes[Stats.Level] = 351;
        Assert.Multiple(() =>
        {
            Assert.That(bc6.IsInLevelRange(player), Is.False);
            Assert.That(ds4.IsInLevelRange(player), Is.False);
        });
    }

    /// <summary>
    /// B57: When Classic mini-game entry is refused (level too low, level too high, or post-0.97d tier
    /// unavailable), neither the ticket item nor the entrance fee is consumed.
    /// </summary>
    /// <param name="type">The mini-game type.</param>
    /// <param name="gameLevel">The requested event level.</param>
    /// <param name="characterLevel">The player's character level.</param>
    /// <param name="expectedResult">The expected refusal result.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(MiniGameType.BloodCastle, (byte)6, 280, EnterResult.CharacterLevelTooLow)]
    [TestCase(MiniGameType.BloodCastle, (byte)6, 351, EnterResult.CharacterLevelTooHigh)]
    [TestCase(MiniGameType.BloodCastle, (byte)7, 350, EnterResult.Failed)]
    [TestCase(MiniGameType.DevilSquare, (byte)4, 230, EnterResult.CharacterLevelTooLow)]
    [TestCase(MiniGameType.DevilSquare, (byte)4, 351, EnterResult.CharacterLevelTooHigh)]
    [TestCase(MiniGameType.DevilSquare, (byte)5, 350, EnterResult.Failed)]
    public async Task ClassicEntryRefusalDoesNotConsumeTicketOrFeeAsync(
        MiniGameType type,
        byte gameLevel,
        int characterLevel,
        EnterResult expectedResult)
    {
        ClassicRules.ActiveOverride = true;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ConfigureCharacterClass(player, isMasterClass: false, isSpecialCharacter: false);
        player.Attributes![Stats.Level] = characterLevel;

        const int initialMoney = 1_000_000;
        player.SelectedCharacter!.Inventory!.Money = initialMoney;
        Assert.That(player.Money, Is.EqualTo(initialMoney));

        var entranceMap = player.GameContext.Configuration.Maps.First();
        entranceMap.IsActive = true;
        entranceMap.Number = 0; // Lorencia (allowed in Classic)
        entranceMap.Discriminator = 0;
        var entranceGate = new ExitGate { Map = entranceMap, IsSpawnGate = true };

        var ticketDef = new BasicModel.ItemDefinition
        {
            Group = 13,
            Number = type == MiniGameType.BloodCastle ? (short)18 : (short)19,
            Width = 1,
            Height = 1,
            Durability = 1,
        };
        var ticketItem = new BasicModel.Item
        {
            Definition = ticketDef,
            Level = gameLevel,
            Durability = 1,
        };
        await player.Inventory!.AddItemAsync(ticketItem).ConfigureAwait(false);
        var ticketSlot = ticketItem.ItemSlot;

        var bc6 = CreateMiniGame(MiniGameType.BloodCastle, 6, 281, ClassicRules.MaximumLevel, 261, ClassicRules.MaximumLevel, entranceGate);
        bc6.EntranceFee = 100_000;
        bc6.TicketItem = ticketDef;

        var bc7 = CreateMiniGame(MiniGameType.BloodCastle, 7, 331, 400, 311, 400, entranceGate, isActive: false);
        bc7.EntranceFee = 100_000;
        bc7.TicketItem = ticketDef;

        var ds4 = CreateMiniGame(MiniGameType.DevilSquare, 4, 231, ClassicRules.MaximumLevel, 211, ClassicRules.MaximumLevel, entranceGate);
        ds4.EntranceFee = 100_000;
        ds4.TicketItem = ticketDef;

        var ds5 = CreateMiniGame(MiniGameType.DevilSquare, 5, 281, 330, 261, 310, entranceGate, isActive: false);
        ds5.EntranceFee = 100_000;
        ds5.TicketItem = ticketDef;

        Mock.Get(player.GameContext.Configuration)
            .Setup(c => c.MiniGameDefinitions)
            .Returns(new List<MiniGameDefinition> { bc6, bc7, ds4, ds5 });

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, type, gameLevel, ticketSlot).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMiniGameEnterResultPlugIn>()!)
                .Verify(v => v.ShowResultAsync(type, expectedResult), Times.Once);
            Assert.That(player.Money, Is.EqualTo(initialMoney), "No entrance fee may be taken on refusal.");
            Assert.That(player.Inventory.GetItem(ticketSlot), Is.SameAs(ticketItem), "No ticket may be consumed on refusal.");
            Assert.That(ticketItem.Durability, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// B58: <see cref="CastleSiegePlugIn.ExecuteTaskAsync(IGameContext)"/> is a no-op in <c>arena</c>
    /// and <c>classic</c>, and executes normally in <c>s6</c> / <c>s9</c>.
    /// </summary>
    /// <param name="realm">The realm key under test.</param>
    /// <param name="expectNoOp">Whether the periodic task must return early without touching configuration/logging.</param>
    [TestCase("arena", true)]
    [TestCase("classic", true)]
    [TestCase("s6", false)]
    [TestCase("s9", false)]
    public async Task CastleSiegePlugInRespectsRealmLockoutAsync(string realm, bool expectNoOp)
    {
        CastleSiegePlugIn.ArenaOverride = realm == "arena";
        ClassicRules.ActiveOverride = realm == "classic";

        var loggerFactoryMock = new Mock<ILoggerFactory>();
        var configurationMock = new Mock<GameConfiguration>();
        configurationMock.Setup(c => c.CastleSiegeConfiguration).Returns((CastleSiegeConfiguration?)null);

        var gameContextMock = new Mock<IGameContext>();
        gameContextMock.SetupGet(c => c.Configuration).Returns(configurationMock.Object);
        gameContextMock.SetupGet(c => c.LoggerFactory).Returns(loggerFactoryMock.Object);

        var plugIn = new CastleSiegePlugIn();
        await plugIn.ExecuteTaskAsync(gameContextMock.Object).ConfigureAwait(false);

        if (expectNoOp)
        {
            configurationMock.Verify(c => c.CastleSiegeConfiguration, Times.Never);
            loggerFactoryMock.Verify(f => f.CreateLogger(It.IsAny<string>()), Times.Never);
        }
        else
        {
            configurationMock.Verify(c => c.CastleSiegeConfiguration, Times.Once);
        }
    }

    /// <summary>
    /// B59: In Season 6 / Season 9, Lv 400 non-master characters (normal and special) enter Illusion Temple 5,
    /// whereas Lv 400 master class characters select Illusion Temple 6 first.
    /// </summary>
    /// <param name="isMasterClass">Whether the character is a Master Class.</param>
    /// <param name="isSpecialCharacter">Whether the character is a special character.</param>
    /// <param name="expectedTempleLevel">The expected selected Illusion Temple level.</param>
    [TestCase(false, false, (byte)5)]
    [TestCase(false, true, (byte)5)]
    [TestCase(true, false, (byte)6)]
    [TestCase(true, true, (byte)6)]
    public async Task SeasonSixAndNineIllusionTempleFiveVsSixSelectionAsync(
        bool isMasterClass,
        bool isSpecialCharacter,
        byte expectedTempleLevel)
    {
        ClassicRules.ActiveOverride = false;
        CastleSiegePlugIn.ArenaOverride = false;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ConfigureCharacterClass(player, isMasterClass: isMasterClass, isSpecialCharacter: isSpecialCharacter);
        player.Attributes![Stats.Level] = 400;

        var entranceMap = player.GameContext.Configuration.Maps.First();
        entranceMap.IsActive = true;
        entranceMap.Number = 49;
        entranceMap.Discriminator = 0;
        var entranceGate = new ExitGate { Map = entranceMap, IsSpawnGate = true };

        var it5 = CreateMiniGame(MiniGameType.IllusionTemple, 5, 381, 400, 381, 400, entranceGate);
        var it6 = CreateMiniGame(MiniGameType.IllusionTemple, 6, 0, 400, 0, 400, entranceGate, requiresMasterClass: true);

        Mock.Get(player.GameContext.Configuration)
            .Setup(c => c.MiniGameDefinitions)
            .Returns(new List<MiniGameDefinition> { it5, it6 });

        var selected = player.GetSuitableMiniGameDefinition(MiniGameType.IllusionTemple, 5);
        Assert.Multiple(() =>
        {
            Assert.That(it5.IsInLevelRange(player), Is.True);
            Assert.That(it6.IsInLevelRange(player), Is.EqualTo(isMasterClass));
            Assert.That(selected?.GameLevel, Is.EqualTo(expectedTempleLevel));
        });
    }

    private static void ConfigureCharacterClass(Player player, bool isMasterClass, bool isSpecialCharacter)
    {
        var characterClass = player.SelectedCharacter!.CharacterClass!;
        characterClass.IsMasterClass = isMasterClass;
        characterClass.LevelWarpRequirementReductionPercent = isSpecialCharacter ? 34 : 0;
    }

    private static MiniGameDefinition CreateMiniGame(
        MiniGameType type,
        byte level,
        int minLevel,
        int maxLevel,
        int minSpecialLevel,
        int maxSpecialLevel,
        ExitGate entrance,
        bool isActive = true,
        bool requiresMasterClass = false)
    {
        return new MiniGameDefinition
        {
            Type = type,
            GameLevel = level,
            MinimumCharacterLevel = minLevel,
            MaximumCharacterLevel = maxLevel,
            MinimumSpecialCharacterLevel = minSpecialLevel,
            MaximumSpecialCharacterLevel = maxSpecialLevel,
            Entrance = entrance,
            IsActive = isActive,
            RequiresMasterClass = requiresMasterClass,
        };
    }
}
