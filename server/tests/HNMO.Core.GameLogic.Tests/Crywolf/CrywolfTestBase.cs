// <copyright file="CrywolfTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A world with the fortress of Crywolf.</summary>
internal abstract class CrywolfTestBase : MiniGameRunTestBase
{
    /// <summary>The number of a usual monster.</summary>
    protected const short Wolf = 300;

    /// <summary>The number of Balgass.</summary>
    protected const short Balgass = 349;

    /// <summary>The number of a dark elf.</summary>
    protected const short DarkElf = 340;

    /// <summary>The number of a merchant, who is hidden during the fight.</summary>
    protected const short Merchant = 250;

    /// <summary>The column of the first altar. The others follow every ten fields.</summary>
    protected const byte AltarColumn = 100;

    /// <summary>The row of the altars.</summary>
    protected const byte AltarRow = 100;

    /// <summary>Gets the plug-in.</summary>
    protected CrywolfPlugIn PlugIn { get; private set; } = null!;

    /// <summary>Gets the settings.</summary>
    protected CrywolfEventDefinition Settings => this.PlugIn.Configuration!;

    /// <summary>Gets the event.</summary>
    protected CrywolfContext Event => CrywolfPlugIn.GetContext(this.Game)!;

    /// <summary>Gets the fortress.</summary>
    protected GameMap Fortress => this.Game.Maps.Single(x => x.Definition == this.EventMap);

    /// <summary>Makes the fortress.</summary>
    [SetUp]
    public void SetUpCrywolf()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.World.HasStoredStates = false;
        this.World.Class.Number = 10;
        this.EventMap.Number = 34;
        this.World.Configuration.Maps.Add(this.EventMap);
        for (short i = 0; i < 3; i++)
        {
            // The first field tells which one it is.
            var data = new byte[3 + (256 * 256)];
            data[3] = i == 0 ? (byte)0 : i == 1 ? (byte)4 : (byte)8;
            this.EventMap.TerrainVariants.Add(new Model.GameMapTerrainVariant { Id = Guid.NewGuid(), Number = i, TerrainData = data });
        }

        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 61, SubType = 61, StopByDeath = true });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 });
        this.Spawn(Wolf, SpawnTrigger.Automatic, 0, 2);
        this.AddNpc(Merchant, 200);
        this.AddNpc(406, 210);
        this.AddNpc(this.CreateSettings().StatueNumber, 90);
        for (var i = 0; i < 5; i++)
        {
            this.AddNpc((short)(205 + i), (byte)(AltarColumn + (10 * i)));
        }

        this.Spawn(DarkElf, SpawnTrigger.OnceAtWaveStart, 1);
        this.Spawn(341, SpawnTrigger.OnceAtWaveStart, 6, 3);
        this.Spawn(Balgass, SpawnTrigger.OnceAtWaveStart, 5);
        this.PlugIn = new() { Configuration = this.CreateSettings() };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(this.PlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMonsterItemDropPlugIn>(this.PlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IExperienceCalculationPlugIn>(this.PlugIn);
    }

    /// <summary>Gets the numbers of everybody who lives in the fortress, except for the players, without the altars and the statue.</summary>
    protected int[] GetInhabitants() => [.. this.Fortress.GetObjects().OfType<NonPlayerCharacter>().Select(x => (int)x.Definition.Number).Where(x => x is not (>= 204 and <= 209)).Order()];

    /// <summary>Gets the terrain which is loaded: 0 for peace, 4 for an occupied fortress, 8 for a war.</summary>
    protected byte GetTerrain() => this.Fortress.Terrain.AttributeMap[0, 0];

    /// <summary>Gets something in the fortress.</summary>
    /// <param name="number">The number.</param>
    protected NonPlayerCharacter Get(int number) => this.Fortress.GetObjects().OfType<NonPlayerCharacter>().First(x => x.Definition.Number == number);

    /// <summary>Counts the jewels which lie around.</summary>
    /// <param name="map">The map; by default the fortress.</param>
    protected int CountRewards(GameMap? map = null) => (map ?? this.Fortress).GetObjects().OfType<DroppedItem>().Count(x => x.Item.Definition is { Group: 14, Number: 13 });

    /// <summary>Stores how the last fight ended.</summary>
    /// <param name="change">The change.</param>
    protected async Task StoreAsync(Action<CrywolfData> change)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CrywolfData), false, this.World.Configuration);
        var data = (await context.GetAsync<CrywolfData>().ConfigureAwait(false)).FirstOrDefault() ?? context.CreateNew<CrywolfData>();
        change(data);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>Reads what is stored.</summary>
    protected async Task<CrywolfData> LoadAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CrywolfData), false, this.World.Configuration);
        return (await context.GetAsync<CrywolfData>().ConfigureAwait(false)).Single();
    }

    /// <summary>Lets the event go on.</summary>
    /// <param name="seconds">The time which passes before.</param>
    protected async Task UpdateAsync(double seconds = 0)
    {
        this.World.Clock.Advance(seconds * 1000);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
    }

    /// <summary>Lets a player come to the fortress.</summary>
    /// <param name="name">The name.</param>
    /// <param name="altar">The index of the altar where the player stands.</param>
    /// <param name="level">The level.</param>
    protected async Task<(Player Player, PlayerViews Views)> ComeAsync(string name = "Elf", int altar = 0, int level = 260)
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        player.Attributes!.AddElement(new AttributeSystem.SimpleElement(level - player.Attributes[Stats.Level]), Stats.Level);
        await GoAsync(player, this.EventMap, (byte)(AltarColumn + (10 * altar))).ConfigureAwait(false);
        return (player, (PlayerViews)player.ViewPlugIns);
    }

    /// <summary>Brings a player somewhere.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    /// <param name="column">The column.</param>
    protected static Task GoAsync(Player player, GameMapDefinition map, byte column) => GoAsync(player, map, new Point(column, AltarRow));

    /// <summary>Brings a player somewhere.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    /// <param name="place">The place.</param>
    protected static async Task GoAsync(Player player, GameMapDefinition map, Point place)
    {
        Assert.That(await player.WarpToAsync(new Model.ExitGate { Id = Guid.NewGuid(), Map = (Model.GameMapDefinition)map, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition, Is.SameAs(map));
    }

    /// <summary>Begins the event and lets it go on until the altars are open.</summary>
    protected async Task GetReadyAsync()
    {
        await this.UpdateAsync().ConfigureAwait(false);
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(600).ConfigureAwait(false);
        await this.UpdateAsync(300).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Ready));
    }

    /// <summary>Lets a player protect an altar.</summary>
    /// <param name="player">The player.</param>
    /// <param name="altar">The index of the altar.</param>
    protected async Task ProtectAsync(Player player, int altar = 0)
    {
        Assert.That(await this.TryAsync(player, altar).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.Event.ContractedAltarCount, Is.GreaterThan(0));
    }

    /// <summary>Lets a player try to protect an altar.</summary>
    /// <param name="player">The player.</param>
    /// <param name="altar">The index of the altar.</param>
    protected async Task<CrywolfContractResult> TryAsync(Player player, int altar = 0)
        => await this.Event.ContractAltarAsync(player, this.Get(205 + altar).Id).ConfigureAwait(false);

    /// <summary>Lets a player protect the first altar, and the fight begin.</summary>
    protected async Task<(Player Player, PlayerViews Views)> FightAsync()
    {
        var result = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(result.Player).ConfigureAwait(false);
        await this.UpdateAsync(145).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(CrywolfState.Start));
        return result;
    }

    /// <summary>Lets a character stand in the row of the altars.</summary>
    /// <param name="number">The number.</param>
    /// <param name="column">The column.</param>
    protected void AddNpc(short number, byte column)
    {
        var definition = Npc(number);
        definition.ObjectKind = NpcObjectKind.PassiveNpc;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = definition, X1 = column, X2 = column, Y1 = AltarRow, Y2 = AltarRow, Quantity = 1, SpawnTrigger = SpawnTrigger.Automatic,
        });
    }

    private CrywolfEventDefinition CreateSettings() => (CrywolfEventDefinition)new CrywolfPlugIn().CreateDefaultConfig();
}
