// <copyright file="MiniGameTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Base class for the tests with mini games, which have the seeded values of the specification.</summary>
internal abstract class MiniGameTestBase : ActionTestBase
{
    private const string Definitions = """
        BloodCastle 1 11 0 15-80 10-60 13:18+1 13:47 0 10
        BloodCastle 2 12 0 81-130 61-110 13:18+2 13:47 0 10
        BloodCastle 3 13 0 131-180 111-160 13:18+3 13:47 0 10
        BloodCastle 4 14 0 181-230 161-210 13:18+4 13:47 0 10
        BloodCastle 5 15 0 231-280 211-260 13:18+5 13:47 0 10
        BloodCastle 6 16 0 281-330 261-310 13:18+6 13:47 0 10
        BloodCastle 7 17 0 331-400 311-400 13:18+7 13:47 0 10
        BloodCastle 8 52 0 331-400 0-400 13:18+8 13:47 0 10
        DevilSquare 1 9 1 15-130 10-110 14:19+1 13:46 0 15
        DevilSquare 2 9 2 131-180 111-160 14:19+2 13:46 0 15
        DevilSquare 3 9 3 181-230 161-210 14:19+3 13:46 0 15
        DevilSquare 4 9 4 231-280 211-260 14:19+4 13:46 0 15
        DevilSquare 5 32 5 281-330 261-310 14:19+5 13:46 0 15
        DevilSquare 6 32 6 331-400 311-400 14:19+6 13:46 0 15
        DevilSquare 7 32 7 0-400 0-400 14:19+7 13:46 0 15
        ChaosCastle 1 18 0 15-49 15-29 13:29+0 13:121 25000 70
        ChaosCastle 2 19 0 50-119 30-99 13:29+0 13:121 80000 70
        ChaosCastle 3 20 0 120-179 100-159 13:29+0 13:121 150000 70
        ChaosCastle 4 21 0 180-239 160-219 13:29+0 13:121 250000 70
        ChaosCastle 5 22 0 240-299 220-279 13:29+0 13:121 400000 70
        ChaosCastle 6 23 0 300-400 280-400 13:29+0 13:121 650000 70
        ChaosCastle 7 53 0 400-400 400-400 13:29+0 13:121 1000000 70
        IllusionTemple 1 45 0 220-270 220-270 13:51+1 13:61 3000000 10
        IllusionTemple 2 46 0 271-320 271-320 13:51+2 13:61 4000000 10
        IllusionTemple 3 47 0 321-350 321-350 13:51+3 13:61 5000000 10
        IllusionTemple 4 48 0 351-380 351-380 13:51+4 13:61 6000000 10
        IllusionTemple 5 49 0 381-399 381-399 13:51+5 13:61 7000000 10
        IllusionTemple 6 50 0 0-400 0-400 13:51+6 13:61 8000000 10
        Kanturu 0 39 0 350-400 350-400 - - 0 15
        Doppelganger 1 65 0 10-400 10-400 - - 0 5
        ImperialGuardian 1 69 0 150-400 150-400 - - 0 5
        """;

    private readonly Dictionary<string, Model.ItemDefinition> _kinds = [];

    /// <summary>Gets the running games.</summary>
    protected TestGames Games { get; private set; } = null!;

    /// <summary>Makes the mini games. All timetables say that they are open.</summary>
    [SetUp]
    public void SetUpGames()
    {
        this._kinds.Clear();
        this.World.MiniGames = this.Games = new();
        this.World.Configuration.MaximumInventoryMoney = 2000000000;
        foreach (var parts in Definitions.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().Split(' ')))
        {
            this.Define(parts);
        }

        foreach (var type in Enum.GetValues<MiniGameType>().Except([MiniGameType.Undefined, MiniGameType.Doppelganger, MiniGameType.ImperialGuardian]))
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(new TestStart(type, this.Games) { Time = TimeSpan.Zero });
        }
    }

    /// <summary>Gets a mini game.</summary>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <returns>The mini game.</returns>
    protected MiniGameDefinition Get(MiniGameType type, int level) => this.World.Configuration.MiniGameDefinitions.Single(x => x.Type == type && x.GameLevel == level);

    /// <summary>Makes the running game of a mini game.</summary>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <returns>The game.</returns>
    protected TestGame Run(MiniGameType type, int level)
    {
        var definition = this.Get(type, level);
        return this.Games.All[definition] = TestGames.Make(definition);
    }

    /// <summary>Gets the timetable.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The timetable.</returns>
    protected TestStart Start(MiniGameType type) => (TestStart)this.World.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(type)!;

    /// <summary>Gets a kind of item.</summary>
    /// <param name="key">Its group and number, such as 13:18.</param>
    /// <returns>The kind.</returns>
    protected Model.ItemDefinition Kind(string key)
    {
        if (!this._kinds.TryGetValue(key, out var kind))
        {
            var parts = key.Split(':');
            this._kinds.Add(key, kind = this.Kind(8));
            (kind.Group, kind.Number) = (byte.Parse(parts[0], CultureInfo.InvariantCulture), short.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        return kind;
    }

    /// <summary>Puts a ticket into the bag.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="ticket">Its group, number and level, such as 13:18+1.</param>
    /// <param name="durability">How often it can be used.</param>
    /// <returns>The ticket.</returns>
    protected async Task<Model.Item> AddTicketAsync(byte slot, string ticket, double durability = 1)
    {
        var parts = ticket.Split('+');
        var item = await this.AddAsync(slot, this.Kind(parts[0]), durability).ConfigureAwait(false);
        item.Level = byte.Parse(parts[1], CultureInfo.InvariantCulture);
        return item;
    }

    /// <summary>Raises the level of the player, which has none at first.</summary>
    /// <param name="level">The level.</param>
    /// <param name="player">The player; the first one by default.</param>
    protected void SetLevel(int level, Player? player = null) => (player ?? this.Player).Attributes!.AddElement(new SimpleElement(level, AggregateType.AddRaw), Stats.Level);

    /// <summary>Lets the player enter.</summary>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <param name="slot">The slot of the ticket.</param>
    /// <returns>What the client is told.</returns>
    protected async Task<string> EnterGameAsync(MiniGameType type, int level, byte slot = 0xFF)
    {
        this.Views.TakeLog();
        await new EnterMiniGameAction().TryEnterMiniGameAsync(this.Player, type, level, slot).ConfigureAwait(false);
        return string.Join(", ", this.Views.TakeLog());
    }

    /// <summary>Takes another player.</summary>
    /// <returns>The task.</returns>
    protected async Task RenewPlayerAsync()
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.Games.All.Clear();
        (this.Player, this.Views) = await this.EnterAsync().ConfigureAwait(false);
    }

    private void Define(string[] parts)
    {
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = short.Parse(parts[2], CultureInfo.InvariantCulture), Discriminator = int.Parse(parts[3], CultureInfo.InvariantCulture), TerrainData = this.World.FirstMap.Definition.TerrainData });
        var (type, level) = (Enum.Parse<MiniGameType>(parts[0]), byte.Parse(parts[1], CultureInfo.InvariantCulture));
        var levels = $"{parts[4]}-{parts[5]}".Split('-').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var hasTicket = parts[6] != "-";
        this.World.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Type = type,
            GameLevel = level,
            MapCreationPolicy = type is MiniGameType.Doppelganger or MiniGameType.ImperialGuardian ? MiniGameMapCreationPolicy.OnePerParty : MiniGameMapCreationPolicy.Shared,
            MinimumCharacterLevel = levels[0],
            MaximumCharacterLevel = levels[1],
            MinimumSpecialCharacterLevel = levels[2],
            MaximumSpecialCharacterLevel = levels[3],
            TicketItem = hasTicket ? this.Kind(parts[6].Split('+')[0]) : null,
            TicketItemLevel = hasTicket ? int.Parse(parts[6].Split('+')[1], CultureInfo.InvariantCulture) : 0,
            FreeTicketItem = hasTicket ? this.Kind(parts[7]) : null,
            EntranceFee = int.Parse(parts[8], CultureInfo.InvariantCulture),
            MaximumPlayerCount = int.Parse(parts[9], CultureInfo.InvariantCulture),
            RequiresMasterClass = (type, level) is (MiniGameType.BloodCastle, 8) or (MiniGameType.DevilSquare, 7) or (MiniGameType.ChaosCastle, 7) or (MiniGameType.IllusionTemple, 6),
            AllowParty = type is not (MiniGameType.ChaosCastle or MiniGameType.IllusionTemple),
            Entrance = PlayerWorld.Gate(map, 60, 60, 60, 60),
        });
    }
}
