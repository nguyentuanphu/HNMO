// <copyright file="EventEntryHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Actions.MiniGames;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets with which players enter mini games.</summary>
[TestFixture]
internal class EventEntryHandlerTests : HandlerTestBase
{
    private readonly TestGames _games = new();

    private DataModel.Entities.ItemStorage Bag => this.Character.Inventory!;

    /// <summary>The level and the slot of the ticket, as the client counts them.</summary>
    /// <param name="packet">The packet; "MAP" is the map of the game.</param>
    /// <param name="type">The mini game.</param>
    /// <param name="level">Its level.</param>
    /// <param name="slot">The slot of the ticket which is used; 0 if the player doesn't enter.</param>
    [TestCase("C1 90 02 20", MiniGameType.DevilSquare, 3, 20)]
    [TestCase("C1 90 02 05", MiniGameType.DevilSquare, 3, 14)]
    [TestCase("C1 90 03 20", MiniGameType.DevilSquare, 3, 0)]
    [TestCase("C1 90 02", MiniGameType.DevilSquare, 3, 0)]
    [TestCase("C1 9A 03 14", MiniGameType.BloodCastle, 3, 20)]
    [TestCase("C1 9A 02 14", MiniGameType.BloodCastle, 3, 0)]
    [TestCase("C1 9A 03", MiniGameType.BloodCastle, 3, 0)]
    [TestCase("C1 AF 01 07 14", MiniGameType.ChaosCastle, 3, 20)]
    [TestCase("C1 AF 02 03 14", MiniGameType.ChaosCastle, 3, 0)]
    [TestCase("C1 AF 01 03", MiniGameType.ChaosCastle, 3, 0)]
    [TestCase("C1 BF 00 03 20", MiniGameType.IllusionTemple, 3, 20)]
    [TestCase("C1 BF 00 MAP 20", MiniGameType.IllusionTemple, 3, 20)]
    [TestCase("C1 BF 00 04 20", MiniGameType.IllusionTemple, 3, 0)]
    [TestCase("C1 BF 00 03 0C", MiniGameType.IllusionTemple, 3, 14)]
    [TestCase("C1 BF 00 03 0B", MiniGameType.IllusionTemple, 3, 0)]
    [TestCase("C1 BF 00 03", MiniGameType.IllusionTemple, 3, 0)]
    public async Task EnterGameAsync(string packet, MiniGameType type, int level, int slot)
    {
        var (first, second) = (this.Jewel(14, this.Bag), this.Jewel(20, this.Bag));
        this.World.MiniGames = this._games;
        var map = new GameLogic.GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 45, TerrainData = this.World.FirstMap.Definition.TerrainData });
        var definition = new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Type = type,
            GameLevel = (byte)level,
            MaximumCharacterLevel = 400,
            MaximumSpecialCharacterLevel = 400,
            MaximumPlayerCount = 10,
            TicketItem = first.Definition,
            Entrance = PlayerWorld.Gate(map, 60, 60, 60, 60),
        };
        this.World.Configuration.MiniGameDefinitions.Add(definition);
        this._games.All[definition] = TestGames.Make(definition);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync(packet.Replace("MAP", "2D", StringComparison.Ordinal)).ConfigureAwait(false);
        var left = this.Bag.Items.Select(x => (int)x.ItemSlot).Order();
        Assert.That(left, Is.EqualTo(new[] { (int)first.ItemSlot, second.ItemSlot }.Where(x => x != slot)));
        Assert.That(this.Player.CurrentMiniGame is not null, Is.EqualTo(slot > 0));
    }

    /// <summary>The Doppelganger event is only entered at its NPC.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="window">The window of the NPC.</param>
    /// <param name="isIn">Whether the player enters.</param>
    [TestCase("C1 BF 0E 14", NpcWindow.LugardDoppelgangerEntry, true)]
    [TestCase("C1 BF 0E", NpcWindow.LugardDoppelgangerEntry, false)]
    [TestCase("C1 BF 0E 14", NpcWindow.NpcDialog, false)]
    [TestCase("C1 BF 0E 14", null, false)]
    public async Task EnterDoppelgangerAsync(string packet, NpcWindow? window, bool isIn)
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, DoppelgangerFeaturePlugIn>();
        this.World.MiniGames = this._games;
        var ticket = this.Make(20, 14, 111, 1, this.Bag);
        var map = new GameLogic.GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 65, TerrainData = this.World.FirstMap.Definition.TerrainData });
        this.World.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Type = MiniGameType.Doppelganger,
            GameLevel = 1,
            MapCreationPolicy = MiniGameMapCreationPolicy.OnePerParty,
            MaximumCharacterLevel = 400,
            MaximumSpecialCharacterLevel = 400,
            MaximumPlayerCount = 5,
            TicketItem = ticket.Definition,
            Entrance = PlayerWorld.Gate(map, 60, 60, 60, 60),
        });
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        if (window is { } opened)
        {
            await this.TalkAsync(opened, 540).ConfigureAwait(false);
        }

        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((this.Player.CurrentMiniGame is not null, this.Bag.Items.Contains(ticket), this.Player.OpenedNpc is not null), Is.EqualTo((isIn, !isIn, !isIn && window is not null)));
        Assert.That(packets, isIn ? Is.Not.Empty : Is.Empty);
    }

    /// <summary>The fortress of the Imperial Guardian is only entered at its NPC. The slot in the packet doesn't matter.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="window">The window of the NPC.</param>
    /// <param name="hasParty">Whether the player has a party, or doesn't need one.</param>
    /// <param name="answer">The answer; <c>null</c> for none.</param>
    [TestCase("C1 F7 01 63", NpcWindow.JerintGaionEvententry, true, "in")]
    [TestCase("C1 F7 01 63", NpcWindow.JerintGaionEvententry, false, "C1-0C-F7-02-05-01-01-00-00-00-00-00")]
    [TestCase("C1 F7 01", NpcWindow.JerintGaionEvententry, true, null)]
    [TestCase("C1 F7 01 63", NpcWindow.NpcDialog, true, null)]
    [TestCase("C1 F7 01 63", null, true, null)]
    public async Task EnterImperialGuardianAsync(string packet, NpcWindow? window, bool hasParty, string? answer)
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<ImperialGuardianFeaturePlugIn>()!.Configuration = new() { FixedDay = 1, IsPartyRequired = !hasParty };
        this.World.MiniGames = this._games;
        var ticket = this.Jewel(20, this.Bag);
        ((Model.ItemDefinition)ticket.Definition!).Group = 14;
        ((Model.ItemDefinition)ticket.Definition!).Number = 102;
        var map = new GameLogic.GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 69, TerrainData = this.World.FirstMap.Definition.TerrainData });
        this.World.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Type = MiniGameType.ImperialGuardian,
            GameLevel = 1,
            MapCreationPolicy = MiniGameMapCreationPolicy.OnePerParty,
            MaximumCharacterLevel = 400,
            MaximumSpecialCharacterLevel = 400,
            MaximumPlayerCount = 5,
            Entrance = PlayerWorld.Gate(map, 60, 60, 60, 60),
        });
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        if (window is { } opened)
        {
            await this.TalkAsync(opened, 522).ConfigureAwait(false);
        }

        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        var isIn = answer == "in";
        Assert.That((this.Player.CurrentMiniGame is not null, this.Bag.Items.Contains(ticket)), Is.EqualTo((isIn, !isIn)));
        if (isIn)
        {
            Assert.That(packets, Is.Not.Empty);
        }
        else
        {
            Assert.That(packets.Select(x => BitConverter.ToString(x)), Is.EqualTo(answer is null ? [] : new[] { answer }));
        }
    }

    /// <summary>When a mini game opens. The clients have their own numbers for the games.</summary>
    /// <param name="number">The number of the client.</param>
    /// <param name="type">The mini game.</param>
    [TestCase(1, MiniGameType.DevilSquare)]
    [TestCase(2, MiniGameType.BloodCastle)]
    [TestCase(3, MiniGameType.IllusionTemple)]
    [TestCase(4, MiniGameType.ChaosCastle)]
    [TestCase(5, MiniGameType.IllusionTemple)]
    [TestCase(6, MiniGameType.Doppelganger)]
    [TestCase(0, null)]
    [TestCase(7, null)]
    public async Task OpeningStateAsync(int number, MiniGameType? type)
    {
        foreach (var kind in Enum.GetValues<MiniGameType>().Where(x => x != MiniGameType.Undefined))
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(new TestStart(kind, this._games) { Time = TimeSpan.FromMinutes(10 + (int)kind) });
            this.World.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Id = Guid.NewGuid(), Type = kind, GameLevel = 1, MaximumCharacterLevel = 400, MaximumSpecialCharacterLevel = 400 });
        }

        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync($"C1 91 {number:X2}").ConfigureAwait(false), Is.Empty);
        var packets = await this.SendAsync($"C1 91 {number:X2} 01").ConfigureAwait(false);
        if (type is null)
        {
            Assert.That(this.Problems, Is.Empty);
            Assert.That(packets, Is.Empty);
        }
        else
        {
            Assert.That(packets.Single()[2..], Does.Contain((byte)(10 + (int)type)));
        }
    }

    /// <summary>The settings of the helper are kept as they are, and read.</summary>
    [Test]
    public async Task HelperSettingsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var data = new byte[257];
        (data[2], data[5]) = (0x35, 7);
        await this.Connection.ReceiveAsync([0xC2, 0x01, 0x04, 0xAE, .. data[1..]]).ConfigureAwait(false);
        Assert.That((this.Character.MuHelperConfiguration, this.Player.MuHelperSettings), Is.EqualTo(((byte[]?)null, (GameLogic.MuHelper.IMuHelperSettings?)null)));
        await this.Connection.ReceiveAsync([0xC2, 0x01, 0x05, 0xAE, .. data]).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(this.Character.MuHelperConfiguration, Is.EqualTo(data));
        Assert.That((this.Player.MuHelperSettings!.HuntingRange, this.Player.MuHelperSettings.BasicSkillId), Is.EqualTo((5, 7)));
        Assert.That(this.Connection.TakePackets().Select(CodeOf), Is.EqualTo(new[] { "AE" }));
    }

    /// <summary>The client starts and stops the helper: 1 is a pause.</summary>
    [Test]
    public async Task HelperStateAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();

        // The settings are read when the player comes.
        this.Player = new(this.World, this.Connection, SeasonSix, this.World.Random) { Account = this.Account };
        this.SetStat(GameLogic.Attributes.Stats.Level, 400);
        this.SetStat(GameLogic.Attributes.Stats.MaximumHealth, 100);
        this.Bag.Money = 1000000;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync("C1 BF 51").ConfigureAwait(false);
        Assert.That(this.Player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
        await this.SendAsync("C1 BF 51 00").ConfigureAwait(false);
        Assert.That(this.Player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Enabled));
        await this.SendAsync("C1 BF 51 01").ConfigureAwait(false);
        Assert.That(this.Player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
    }

    /// <summary>From the town to the market with an NPC, and not without one.</summary>
    [Test]
    public async Task MarketAsync()
    {
        var map = new GameLogic.GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 79, TerrainData = this.World.FirstMap.Definition.TerrainData });
        this.World.AddMap(map);
        this.World.Configuration.Maps.Add(map.Definition);
        map.Definition.ExitGates.Add(PlayerWorld.Gate(map, 60, 60, 60, 60));
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 BF 17").ConfigureAwait(false), Is.Empty);
        await this.TalkAsync(NpcWindow.NpcDialog, 547).ConfigureAwait(false);
        Assert.That((await this.SendAsync("C1 BF 17").ConfigureAwait(false)).Select(CodeOf), Does.Contain("1C"));
    }
}
