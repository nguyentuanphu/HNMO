// <copyright file="SeasonNineNpcTalkTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests what the NPCs of Season 9 do when a player talks to them, through <see cref="TalkNpcAction"/>.
/// </summary>
[TestFixture]
public class SeasonNineNpcTalkTest
{
    private const short Acheron = 91;

    private Func<bool> _elementMaster = null!;
    private Func<bool> _bulletinBoard = null!;

    /// <summary>These NPCs only do something in Season 9.</summary>
    [SetUp]
    public void SetUp()
    {
        this._elementMaster = ElementMasterTalkPlugIn.IsSeasonNineRealm;
        this._bulletinBoard = HNMO.GameLogic.PlugIns.S9StoreSearch.BulletinBoardTalkPlugIn.IsSeasonNineRealm;
        ElementMasterTalkPlugIn.IsSeasonNineRealm = () => true;
        HNMO.GameLogic.PlugIns.S9StoreSearch.BulletinBoardTalkPlugIn.IsSeasonNineRealm = () => true;
    }

    /// <summary>Puts the checks of the season back.</summary>
    [TearDown]
    public void TearDown()
    {
        ElementMasterTalkPlugIn.IsSeasonNineRealm = this._elementMaster;
        HNMO.GameLogic.PlugIns.S9StoreSearch.BulletinBoardTalkPlugIn.IsSeasonNineRealm = this._bulletinBoard;
    }

    /// <summary>Captain Slough brings the player to the village of Acheron.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CaptainSloughTakesThePlayerToAcheronAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        await TalkAsync(player, 580).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.EqualTo(Acheron));
            Assert.That(player.SelectedCharacter.PositionX, Is.InRange(51, 60));
            Assert.That(player.SelectedCharacter.PositionY, Is.InRange(190, 197));
            Assert.That(player.OpenedNpc, Is.Null);
        });
    }

    /// <summary>The player stays, and can go on playing, when the host has switched Acheron off or the server doesn't host it.</summary>
    /// <param name="hosted">Whether the map exists.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ThePlayerStaysWithoutAcheronAsync(bool hosted)
    {
        var player = await CreatePlayerAsync(addAcheron: hosted).ConfigureAwait(false);
        if (hosted)
        {
            player.GameContext.Configuration.Maps.Single(m => m.Number == Acheron).IsActive = false;
        }

        await TalkAsync(player, 580).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number, Is.Not.EqualTo(Acheron));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    /// <summary>
    /// Adniel and the chosen mix NPC open the pentagram window. The dialog ends at once: the installed game doesn't end it
    /// with its window, so the player couldn't trade or talk to anyone any more. A message says how to open the window there.
    /// </summary>
    /// <param name="mixNpc">The mix NPC of the settings.</param>
    /// <param name="npc">The NPC which is talked to.</param>
    /// <param name="opens">Whether the window opens.</param>
    /// <returns>A task.</returns>
    [TestCase(0, 582, true)]
    [TestCase(582, 582, true)]
    [TestCase(543, 543, true)]
    [TestCase(543, 582, true)]
    [TestCase(0, 543, false)]
    public async Task TheMixNpcOpensThePentagramWindowAsync(short mixNpc, short npc, bool opens)
    {
        var player = await CreatePlayerAsync(settings => settings.PentagramMixNpcNumber = mixNpc).ConfigureAwait(false);
        var states = States(player);
        var messages = Messages(player);
        await TalkAsync(player, npc).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(states.Any(s => s.GetProperty("open").GetBoolean()), Is.EqualTo(opens));
            Assert.That(messages.Any(m => m.Contains("Ctrl+P")), Is.EqualTo(opens));
            Assert.That(player.OpenedNpc is null, Is.EqualTo(opens));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    /// <summary>A requirement which the host sets for Acheron counts for the way with Captain Slough, too.</summary>
    /// <param name="requiredLevel">The level which the map requires.</param>
    /// <param name="enters">Whether the player gets there.</param>
    /// <returns>A task.</returns>
    [TestCase(1, true)]
    [TestCase(400, false)]
    public async Task CaptainSloughChecksTheRequirementsOfTheMapAsync(int requiredLevel, bool enters)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var messages = Messages(player);
        player.Attributes![Stats.Level] = 100;
        player.GameContext.Configuration.Maps.Single(m => m.Number == Acheron).MapRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.Level, MinimumValue = requiredLevel });
        await TalkAsync(player, 580).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter!.CurrentMap!.Number == Acheron, Is.EqualTo(enters));
            Assert.That(messages, Has.Count.EqualTo(enters ? 0 : 1));
            Assert.That(player.OpenedNpc, Is.Null);
        });
    }

    /// <summary>Adniel says that the system is off instead of "not implemented", and opens no window.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AdnielTellsThatTheSystemIsOffAsync()
    {
        var player = await CreatePlayerAsync(settings => settings.PentagramEnabled = false).ConfigureAwait(false);
        var states = States(player);
        var messages = Messages(player);
        await TalkAsync(player, 582).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(states.Any(s => s.TryGetProperty("open", out var open) && open.GetBoolean()), Is.False);
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(messages.Single(), Does.Contain("disabled"));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    /// <summary>Sir Lesnar tells about the Arca Battle and doesn't keep the dialog open.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SirLesnarTellsAboutTheArcaBattleAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var messages = Messages(player);
        await TalkAsync(player, 584).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(messages.Single(), Does.StartWith("Arca Battle"));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    private static async Task TalkAsync(Player player, short number)
        => await new TalkNpcAction().TalkToNpcAsync(player, new NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { Number = number, Designation = "NPC" }, null!)).ConfigureAwait(false);

    /// <summary>Talking to the Private Store Bulletin Board (651) opens the Personal Store search window.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BulletinBoardOpensStoreSearchWindowAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        string? capturedJson = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!)
            .Setup(p => p.ShowStoreSearchResultAsync(It.IsAny<string>()))
            .Callback((string json) => capturedJson = json)
            .Returns(ValueTask.CompletedTask);

        await TalkAsync(player, 651).ConfigureAwait(false);

        Assert.That(capturedJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedJson!);
        Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.GetProperty("query").GetString(), Is.EqualTo(string.Empty));
    }

    /// <summary>SeasonNineIdleNpcsUpdatePlugIn removes default 643 Mait spawns on Loren Market (79) while keeping host-moved ones.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task IdleNpcsUpdateRemovesDefault643MaitAndKeepsHostMovedOnesAsync()
    {
        var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        var lorenMarket = context.CreateNew<GameMapDefinition>();
        lorenMarket.Number = 79;
        config.Maps.Add(lorenMarket);
        var mait = context.CreateNew<MonsterDefinition>();
        mait.Number = 643;
        mait.NpcWindow = NpcWindow.Undefined;
        config.Monsters.Add(mait);

        foreach (var (x, y) in new (byte X, byte Y)[] { (113, 127), (113, 132), (113, 119), (120, 120) })
        {
            var spawn = context.CreateNew<MonsterSpawnArea>();
            spawn.GameMap = lorenMarket;
            spawn.MonsterDefinition = mait;
            spawn.X1 = x;
            spawn.X2 = x;
            spawn.Y1 = y;
            spawn.Y2 = y;
            lorenMarket.MonsterSpawns.Add(spawn);
        }

        await new HNMO.Persistence.Initialization.Updates.SeasonNine.SeasonNineIdleNpcsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(lorenMarket.MonsterSpawns, Has.Count.EqualTo(1));
        Assert.That(lorenMarket.MonsterSpawns.Single().X1, Is.EqualTo(120));
    }

    private static List<string> Messages(Player player)
    {
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<HNMO.Interfaces.MessageType>()))
            .Callback((string text, HNMO.Interfaces.MessageType _) => messages.Add(text))
            .Returns(ValueTask.CompletedTask);
        return messages;
    }

    private static List<JsonElement> States(Player player)
    {
        var states = new List<JsonElement>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoPentagramViewPlugIn>()!)
            .Setup(p => p.ShowPentagramAsync(It.IsAny<string>()))
            .Callback((string json) => states.Add(JsonDocument.Parse(json).RootElement))
            .Returns(ValueTask.CompletedTask);
        return states;
    }

    private static async Task<Player> CreatePlayerAsync(Action<SeasonNineSystemsConfiguration>? tweak = null, bool addAcheron = true)
    {
        var settings = new SeasonNineSystemsConfiguration { Enabled = true, PentagramEnabled = true };
        tweak?.Invoke(settings);
        var gameContext = GameContextTestHelper.CreateGameContext([
            new PlugInConfiguration { TypeId = typeof(SeasonNineSystemsPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(settings) },
            new PlugInConfiguration { TypeId = typeof(SeasonNineEventsPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new SeasonNineEventsConfiguration { Enabled = true, SeasonNineOnly = false }) },
        ]);
        SeasonNineSystemsPlugIn.Get(gameContext)!.IsSeasonNineRealm = () => true;
        if (addAcheron)
        {
            var map = new BasicModel.GameMapDefinition { Number = Acheron, Name = "Acheron", TerrainData = new byte[ushort.MaxValue + 3] };
            map.SafezoneMap = map;
            map.ExitGates.Add(new BasicModel.ExitGate { Map = map, X1 = 51, Y1 = 190, X2 = 60, Y2 = 197, IsSpawnGate = true });
            gameContext.Configuration.Maps.Add(map);
        }

        return await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
    }
}
