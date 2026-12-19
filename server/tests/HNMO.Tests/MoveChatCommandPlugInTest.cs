// <copyright file="MoveChatCommandPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for <see cref="MoveChatCommandPlugIn"/> warp resolution.
/// </summary>
[TestFixture]
public class MoveChatCommandPlugInTest
{
    /// <summary>
    /// Verifies that <c>/move aida</c> resolves to the first Aida warp (<c>Aida1</c>) via map name and warps the player.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MoveAidaResolvesToAida1Async()
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/move aida").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(33));
            Assert.That(player.SelectedCharacter.PositionX, Is.EqualTo(84));
            Assert.That(player.SelectedCharacter.PositionY, Is.EqualTo(12));
            Assert.That(player.Money, Is.EqualTo(100_000 - 8_500));
        });
    }

    /// <summary>
    /// Verifies that <c>/move elbeland</c> and <c>/move elveland</c> both resolve to <c>Elveland</c> in English culture.
    /// </summary>
    /// <param name="command">The move command.</param>
    /// <returns>The task.</returns>
    [TestCase("/move elbeland")]
    [TestCase("/move elveland")]
    [TestCase("/move elvenland")]
    public async ValueTask MoveElvelandAndAliasesResolveAsync(string command)
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, command).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(51));
            Assert.That(player.SelectedCharacter.PositionX, Is.EqualTo(52));
            Assert.That(player.Money, Is.EqualTo(100_000 - 2_000));
        });
    }

    /// <summary>
    /// Verifies that numeric map IDs like <c>/move 33</c> continue to resolve identically.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MoveNumericMapIdResolvesAsync()
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/move 33").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(33));
            Assert.That(player.SelectedCharacter.PositionX, Is.EqualTo(84));
        });
    }

    /// <summary>
    /// Verifies normalized warp/map name variants and aliases (<c>lost-tower</c>, <c>lost tower</c>, <c>kanturu</c>, <c>swamp</c>, and neutral names under non-English culture).
    /// </summary>
    /// <param name="command">The move command.</param>
    /// <param name="expectedMap">The expected destination map number.</param>
    /// <param name="cultureName">The player culture name.</param>
    /// <returns>The task.</returns>
    [TestCase("/move lost-tower", (short)4, "en")]
    [TestCase("/move lost tower", (short)4, "en")]
    [TestCase("/move kanturu", (short)37, "en")]
    [TestCase("/move swamp", (short)56, "en")]
    [TestCase("/move dungeon", (short)1, "vi")]
    public async ValueTask MoveNormalizedAndNeutralNamesResolveAsync(string command, short expectedMap, string cultureName)
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(cultureName);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, command).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(expectedMap));
        });
    }

    /// <summary>
    /// Verifies that specific numbered warp names (like <c>/move aida2</c> or <c>/move devias-2</c>) are not shadowed by the map's first warp.
    /// </summary>
    /// <param name="command">The move command.</param>
    /// <param name="expectedMap">The expected destination map number.</param>
    /// <param name="expectedX">The expected gate X coordinate.</param>
    /// <returns>The task.</returns>
    [TestCase("/move aida2", (short)33, (byte)188)]
    [TestCase("/move devias-2", (short)2, (byte)72)]
    public async ValueTask MoveSpecificNumberedWarpIsNotShadowedAsync(string command, short expectedMap, byte expectedX)
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, command).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(expectedMap));
            Assert.That(player.SelectedCharacter.PositionX, Is.EqualTo(expectedX));
        });
    }

    /// <summary>
    /// Verifies that unknown map names and unknown numeric map IDs do not warp or deduct zen.
    /// </summary>
    /// <param name="command">The move command.</param>
    /// <returns>The task.</returns>
    [TestCase("/move nonexistentmap")]
    [TestCase("/move 9999")]
    public async ValueTask MoveUnknownTargetDoesNotWarpAsync(string command)
    {
        var player = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        var plugin = new MoveChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, command).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(0));
            Assert.That(player.Money, Is.EqualTo(100_000));
        });
    }

    /// <summary>
    /// Verifies that GameMaster two-argument commands remain in the GM player-warp branch while single-argument self-warps use fallback resolution.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MoveGameMasterBranchPreservesTwoArgAndSupportsSingleArgFallbackAsync()
    {
        var gm = await CreateConfiguredPlayerAsync().ConfigureAwait(false);
        gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        var plugin = new MoveChatCommandPlugIn();

        // Two-word argument must route through GM target-player branch rather than two-word non-GM warp fallback.
        await plugin.HandleCommandAsync(gm, "/move lost tower").ConfigureAwait(false);
        Assert.That(gm.SelectedCharacter.CurrentMap!.Number, Is.EqualTo(0));

        // Single-argument self-warp still benefits from fallback resolution.
        await plugin.HandleCommandAsync(gm, "/move aida").ConfigureAwait(false);
        Assert.That(gm.SelectedCharacter.CurrentMap!.Number, Is.EqualTo(33));
    }

    private static async ValueTask<Player> CreateConfiguredPlayerAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var config = gameContext.Configuration;

        var dungeon = CreateMap(1, "Dungeon");
        var devias = CreateMap(2, "Devias");
        var lostTower = CreateMap(4, "Lost Tower");
        var aida = CreateMap(33, "Aida");
        var kanturu = CreateMap(37, "Kanturu_I");
        var elveland = CreateMap(51, "Elvenland");
        var swamp = CreateMap(56, "Swamp Of Calmness");

        foreach (var map in new[] { dungeon, devias, lostTower, aida, kanturu, elveland, swamp })
        {
            config.Maps.Add(map);
        }

        config.WarpList.Add(CreateWarp(4, "Devias", 2000, 20, devias, 22));
        config.WarpList.Add(CreateWarp(5, "Devias2", 2500, 20, devias, 72));
        config.WarpList.Add(CreateWarp(8, "Dungeon||vi=ngục tối", 3000, 30, dungeon, 108));
        config.WarpList.Add(CreateWarp(14, "LostTower||vi=Tháp Bị Mất", 5000, 50, lostTower, 208));
        config.WarpList.Add(CreateWarp(25, "Aida1", 8500, 150, aida, 84, 12));
        config.WarpList.Add(CreateWarp(27, "Aida2", 8500, 150, aida, 188, 175));
        config.WarpList.Add(CreateWarp(28, "KanturuRuins1", 9000, 160, kanturu, 20));
        config.WarpList.Add(CreateWarp(31, "Elveland||vi=Elbeland", 2000, 10, elveland, 52));
        config.WarpList.Add(CreateWarp(32, "Elveland2", 2500, 10, elveland, 99));
        config.WarpList.Add(CreateWarp(33, "PeaceSwamp", 15000, 400, swamp, 138));

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.Normal;
        player.Culture = CultureInfo.GetCultureInfo("en");
        player.Attributes![Stats.Level] = 400;
        player.TryAddMoney(100_000);
        return player;
    }

    private static BasicModel.GameMapDefinition CreateMap(short number, string name)
    {
        return new BasicModel.GameMapDefinition
        {
            Number = number,
            Name = new LocalizedString(name),
            IsActive = true,
            TerrainData = new byte[ushort.MaxValue + 3],
        };
    }

    private static BasicModel.WarpInfo CreateWarp(ushort index, string name, int costs, int levelRequirement, GameMapDefinition map, byte x, byte y = 100)
    {
        return new BasicModel.WarpInfo
        {
            Index = index,
            Name = new LocalizedString(name),
            Costs = costs,
            LevelRequirement = levelRequirement,
            Gate = new BasicModel.ExitGate
            {
                Map = map,
                X1 = x,
                X2 = x,
                Y1 = y,
                Y2 = y,
                IsSpawnGate = true,
            },
        };
    }
}
