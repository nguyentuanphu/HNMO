// <copyright file="Batch8MuunGameplayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Muun;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Comprehensive tests for Season 9 Muun gameplay, stat bonuses, skill refresh, validations, and persistence.</summary>
[TestFixture]
internal class Batch8MuunGameplayTests : ActionTestBase
{
    private SeasonNineSystemsPlugIn _plugIn = null!;
    private HnmoStateStore _store = null!;
    private string _tempDir = null!;
    private string _stateFile = null!;
    private MuunTestViews _muunViews = null!;

    /// <summary>Creates a fresh Season 9 world, isolated temp state file, and registered Muun plug-in.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpMuunAsync()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-muun-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        this._store = new HnmoStateStore("s9");
        this._plugIn = new SeasonNineSystemsPlugIn
        {
            StateStore = this._store,
            StateFileName = this._stateFile,
            Configuration = new()
            {
                Enabled = true,
                SeasonNineOnly = true,
                MuunEnabled = true,
                MuunExchangeEnabled = true,
                MuunExchangeEvolutionStones = 2,
                MuunEvoPointMultiplier = 1.5,
                MuunEnforceDatePeriod = true,
                MuunLevelUpEnergyCost = 10,
                MuunLevelUpEnergyCosts = [10, 20, 30, 40],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._plugIn);

        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Realm = RealmKind.SeasonNine;
        this.World.HasStoredStates = false;
        this.Views = new PlayerViews();
        this._muunViews = new MuunTestViews(this.Views);
        this.Player = new Player(this.World, this._muunViews, this.World.Random);
        this.Views.Player = this.Player;
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        this.Player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "muun" };
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = this.World.Character();
        character.Name = "MuunHero";
        Assert.That(await this.Player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        this.Views.TakeLog();
    }

    /// <summary>Cleans up the temporary state directory.</summary>
    [TearDown]
    public void TearDownMuun()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Equip applies bonuses only while energy is positive; draining to zero and unequipping remove bonuses and attack skill.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EquipEnergyDrainAndUnequipToggleBonusesAndSkillAsync()
    {
        var skill = new Model.Skill { Number = 701, Name = "Muun Strike" };
        this.World.Configuration.Skills.Add(skill);
        var muunDef = this.AddMuunDefinition(number: 1, name: "Rex", skill: skill);
        var item = ModelBuilder.Item(muunDef);
        await this.Player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        var baseDamage = this.Player.Attributes![Stats.BaseDamageBonus];
        var baseDefense = this.Player.Attributes[Stats.DefenseBase];
        var baseHp = this.Player.Attributes[Stats.MaximumHealth];

        var equipResult = await this._plugIn.Muuns.EquipAsync(this.Player, 12).ConfigureAwait(false);
        Assert.That(equipResult.Ok, Is.True);
        using (var doc = JsonDocument.Parse(equipResult.Json))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("inventory").GetArrayLength(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("energy").GetInt32(), Is.EqualTo(0));
            Assert.That(doc.RootElement.GetProperty("bonusActive").GetBoolean(), Is.False);
        }

        // Zero energy => no stat bonus yet
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage));

        // Adding positive energy activates bonuses and grants attack skill notification
        Assert.That(await this._plugIn.Muuns.AddEnergyAsync(this.Player, 50).ConfigureAwait(false), Is.True);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage + 10));
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseDefense + 8));
        Assert.That(this.Player.Attributes[Stats.MaximumHealth], Is.EqualTo(baseHp + 50));
        Assert.That(this._muunViews.AddedSkills, Has.Member((short)701));
        Assert.That(this._muunViews.StatUpdates, Is.GreaterThan(0));

        // Draining energy to zero removes bonuses and attack skill
        Assert.That(await this._plugIn.Muuns.DrainEnergyAsync(this.Player, 999).ConfigureAwait(false), Is.True);
        Assert.That(this._plugIn.Muuns.GetCharacterState(this.Player).Energy, Is.EqualTo(0));
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage));
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseDefense));
        Assert.That(this.Player.Attributes[Stats.MaximumHealth], Is.EqualTo(baseHp));
        Assert.That(this._muunViews.RemovedSkills, Has.Member((short)701));

        // Restore energy, then unequip cleanly removes bonuses
        await this._plugIn.Muuns.AddEnergyAsync(this.Player, 40).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage + 10));

        var unequipResult = await this._plugIn.Muuns.UnequipAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(unequipResult.Ok, Is.True);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage));
        Assert.That(this._plugIn.Muuns.GetCharacterState(this.Player).Equipped, Is.Empty);
    }

    /// <summary>Convert, FeedDuplicate, LevelUp, and Evolve apply multiplier scaling, bounds, and state updates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConvertFeedLevelUpAndEvolveFlowAsync()
    {
        var defA = this.AddMuunDefinition(number: 10, name: "Chiron");
        var defB = this.AddMuunDefinition(number: 11, name: "Nymph");

        await this.Player.Inventory!.AddItemAsync(12, ModelBuilder.Item(defA)).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(13, ModelBuilder.Item(defA)).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(14, ModelBuilder.Item(defB)).ConfigureAwait(false);

        Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 12).ConfigureAwait(false)).Ok, Is.True);

        // Cannot convert an equipped Muun
        Assert.That((await this._plugIn.Muuns.ConvertAsync(this.Player, 12).ConfigureAwait(false)).Ok, Is.False);

        // Cannot feed a Muun to itself
        Assert.That((await this._plugIn.Muuns.FeedDuplicateAsync(this.Player, 12).ConfigureAwait(false)).Ok, Is.False);

        // Convert unequipped Nymph (slot 14): +25 energy, +(20 * 1.5 = 30) evo points
        var convertRes = await this._plugIn.Muuns.ConvertAsync(this.Player, 14).ConfigureAwait(false);
        Assert.That(convertRes.Ok, Is.True);
        Assert.That(this.Player.Inventory.GetItem(14), Is.Null);
        Assert.That(this._muunViews.RemovedSlots, Has.Member((byte)14));
        var afterConvert = this._plugIn.Muuns.GetCharacterState(this.Player);
        Assert.That((afterConvert.Energy, afterConvert.EvoPoints), Is.EqualTo((25, 30)));

        // Feed duplicate Chiron (slot 13): +35 energy, +(40 * 1.5 = 60) evo points
        var feedRes = await this._plugIn.Muuns.FeedDuplicateAsync(this.Player, 13).ConfigureAwait(false);
        Assert.That(feedRes.Ok, Is.True);
        Assert.That(this.Player.Inventory.GetItem(13), Is.Null);
        var afterFeed = this._plugIn.Muuns.GetCharacterState(this.Player);
        Assert.That((afterFeed.Energy, afterFeed.EvoPoints), Is.EqualTo((60, 90)));

        // LevelUp consumes tier 0 cost (10), then tier 1 cost (20)
        var lvl1 = await this._plugIn.Muuns.LevelUpAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(lvl1.Ok, Is.True);
        var lvl2 = await this._plugIn.Muuns.LevelUpAsync(this.Player, 12).ConfigureAwait(false);
        Assert.That(lvl2.Ok, Is.True);
        var afterLvl = this._plugIn.Muuns.GetCharacterState(this.Player);
        Assert.That(afterLvl.Energy, Is.EqualTo(30));
        Assert.That(afterLvl.Equipped[0].Level, Is.EqualTo(2));

        // Evolve without enough points/stones fails
        Assert.That((await this._plugIn.Muuns.EvolveAsync(this.Player, 0).ConfigureAwait(false)).Ok, Is.False);

        // Add another Chiron to convert and reach >= 100 evo points, then evolve
        await this.Player.Inventory.AddItemAsync(15, ModelBuilder.Item(defA)).ConfigureAwait(false);
        Assert.That((await this._plugIn.Muuns.ConvertAsync(this.Player, 15).ConfigureAwait(false)).Ok, Is.True);
        var evolveRes = await this._plugIn.Muuns.EvolveAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(evolveRes.Ok, Is.True);
        var afterEvolve = this._plugIn.Muuns.GetCharacterState(this.Player);
        Assert.That(afterEvolve.Equipped[0].EvolutionStage, Is.EqualTo(1));
        Assert.That(afterEvolve.EvoPoints, Is.EqualTo(20));

        // Level 2, Stage 1 bonus: damage = 10 * 3 * 1.5 = 45
        Assert.That(this._plugIn.Muuns.GetActiveBonusSnapshot(this.Player).BaseDamageBonus, Is.EqualTo(45));
    }

    /// <summary>Exchange grants Evolution Stones (catalog item or stored balance) and deduplicates Action 8 intent IDs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExchangeGrantsStonesAndIsIdempotentWithIntentAsync()
    {
        var muunDef = this.AddMuunDefinition(number: 20, name: "Repen");
        await this.Player.Inventory!.AddItemAsync(12, ModelBuilder.Item(muunDef)).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(13, ModelBuilder.Item(muunDef)).ConfigureAwait(false);

        var intent = Guid.NewGuid();
        var ex1 = await this._plugIn.Muuns.ExchangeAsync(this.Player, 12, intent).ConfigureAwait(false);
        Assert.That(ex1.Ok, Is.True);
        Assert.That(this.Player.Inventory.GetItem(12), Is.Null);
        Assert.That(this._plugIn.Muuns.GetCharacterState(this.Player).EvolutionStones, Is.EqualTo(2));

        // Replaying the same intentId must not consume slot 13 or double-grant stones
        var exReplay = await this._plugIn.Muuns.ExchangeAsync(this.Player, 13, intent).ConfigureAwait(false);
        Assert.That(exReplay.Ok, Is.True);
        Assert.That(this.Player.Inventory.GetItem(13), Is.Not.Null);
        Assert.That(this._plugIn.Muuns.GetCharacterState(this.Player).EvolutionStones, Is.EqualTo(2));

        // Exchange disabled refuses cleanly
        this._plugIn.Configuration!.MuunExchangeEnabled = false;
        Assert.That((await this._plugIn.Muuns.ExchangeAsync(this.Player, 13).ConfigureAwait(false)).Ok, Is.False);
        Assert.That(this.Player.Inventory.GetItem(13), Is.Not.Null);
    }

    /// <summary>State survives full reload via a new <see cref="HnmoStateStore"/> and plug-in instance, and logout clears active modifiers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersistenceSurvivesReloadAndLogoutClearsEffectsAsync()
    {
        var muunDef = this.AddMuunDefinition(number: 30, name: "Tibet");
        var muun = ModelBuilder.Item(muunDef);
        await this.Player.Inventory!.AddItemAsync(12, muun).ConfigureAwait(false);

        var baseDamage = this.Player.Attributes![Stats.BaseDamageBonus];
        Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 12).ConfigureAwait(false)).Ok, Is.True);
        await this._plugIn.Muuns.AddEnergyAsync(this.Player, 120).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage + 10));

        // Logout clears dynamic modifiers
        await this._plugIn.PlayerStateChangedAsync(this.Player, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage));

        // Reload from disk using fresh store + plug-in instance
        var reloadedPlugIn = new SeasonNineSystemsPlugIn
        {
            StateStore = new HnmoStateStore("s9"),
            StateFileName = this._stateFile,
            Configuration = new() { Enabled = true, SeasonNineOnly = true, MuunEnabled = true },
        };

        var reloadedState = reloadedPlugIn.Muuns.GetCharacterState(this.Player);
        Assert.That(reloadedState.Energy, Is.EqualTo(120));
        Assert.That(reloadedState.Equipped, Has.Count.EqualTo(1));
        Assert.That(reloadedState.Equipped[0].ItemSerial, Is.EqualTo(muun.Serial));

        // Re-entering restores continuous bonuses automatically
        await reloadedPlugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDamage + 10));
    }

    /// <summary>Validation refuses invalid slots, non-Muun items, expired Muuns, negative energy, and busy trade windows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ValidationRefusesInvalidOperationsAsync()
    {
        // Invalid slot (< 12)
        Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 5).ConfigureAwait(false)).Ok, Is.False);

        // Non-Muun item
        var swordDef = this.Kind(EquipmentSlots.LeftHandSlot);
        swordDef.Group = 0;
        swordDef.Number = 1;
        await this.Player.Inventory!.AddItemAsync(12, ModelBuilder.Item(swordDef)).ConfigureAwait(false);
        Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 12).ConfigureAwait(false)).Ok, Is.False);

        // Expired Muun when enforceDatePeriod is true
        var muunDef = this.AddMuunDefinition(number: 40, name: "ExpiredPet");
        var expiredItem = ModelBuilder.Item(muunDef);
        expiredItem.ExpiresAtUtc = this.World.Clock.UtcNow.AddMinutes(-5);
        await this.Player.Inventory.AddItemAsync(15, expiredItem).ConfigureAwait(false);
        Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 15).ConfigureAwait(false)).Ok, Is.False);

        // Negative energy rejected and upper bound clamped
        Assert.That(await this._plugIn.Muuns.AddEnergyAsync(this.Player, -10).ConfigureAwait(false), Is.False);
        Assert.That(await this._plugIn.Muuns.DrainEnergyAsync(this.Player, -10).ConfigureAwait(false), Is.False);
        Assert.That(await this._plugIn.Muuns.AddEnergyAsync(this.Player, int.MaxValue).ConfigureAwait(false), Is.True);
        Assert.That(this._plugIn.Muuns.GetCharacterState(this.Player).Energy, Is.EqualTo(MuunConstants.MaxEnergy));

        // Busy trade window refuses item mutation
        var validItem = ModelBuilder.Item(muunDef);
        await this.Player.Inventory.AddItemAsync(16, validItem).ConfigureAwait(false);
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory);
        try
        {
            Assert.That((await this._plugIn.Muuns.EquipAsync(this.Player, 16).ConfigureAwait(false)).Ok, Is.False);
            Assert.That((await this._plugIn.Muuns.ConvertAsync(this.Player, 16).ConfigureAwait(false)).Ok, Is.False);
            Assert.That((await this._plugIn.Muuns.ExchangeAsync(this.Player, 16).ConfigureAwait(false)).Ok, Is.False);
        }
        finally
        {
            this.Player.BackupInventory = null;
        }
    }

    private Model.ItemDefinition AddMuunDefinition(short number, string name, Model.Skill? skill = null)
    {
        var def = this.World.Configuration.Items.OfType<Model.ItemDefinition>().FirstOrDefault(x => x.Group == MuunConstants.DefaultMuunItemGroup && x.Number == number);
        if (def is not null)
        {
            return def;
        }

        def = ModelBuilder.Definition();
        def.Group = MuunConstants.DefaultMuunItemGroup;
        def.Number = number;
        def.Width = 1;
        def.Height = 1;
        def.Name = name;
        def.Skill = skill;
        def.MaximumItemLevel = 5;
        this.World.Configuration.Items.Add(def);
        return def;
    }

    private sealed class MuunTestViews(PlayerViews inner) :
        ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>,
        IHnmoMuunViewPlugIn,
        ISkillListViewPlugIn,
        IUpdateCharacterStatsPlugIn,
        IItemRemovedPlugIn,
        IItemAppearPlugIn
    {
        public List<string> Payloads { get; } = [];

        public List<short> AddedSkills { get; } = [];

        public List<short> RemovedSkills { get; } = [];

        public List<byte> RemovedSlots { get; } = [];

        public int StatUpdates { get; private set; }

        public T? GetPlugIn<T>()
            where T : class, HNMO.Core.PlugIns.IViewPlugIn => (this as T) ?? inner.GetPlugIn<T>();

        public ValueTask ShowMuunAsync(string json, bool requested)
        {
            this.Payloads.Add(json);
            return default;
        }

        public ValueTask AddSkillAsync(HNMO.DataModel.Configuration.Skill skill)
        {
            this.AddedSkills.Add(skill.Number);
            return default;
        }

        public ValueTask RemoveSkillAsync(HNMO.DataModel.Configuration.Skill skill)
        {
            this.RemovedSkills.Add(skill.Number);
            return default;
        }

        public ValueTask UpdateSkillListAsync() => default;

        public HNMO.DataModel.Configuration.Skill? GetSkillByIndex(byte index) => null;

        public ValueTask UpdateCharacterStatsAsync()
        {
            this.StatUpdates++;
            return default;
        }

        public ValueTask RemoveItemAsync(byte inventorySlot)
        {
            this.RemovedSlots.Add(inventorySlot);
            return default;
        }

        public ValueTask ItemAppearAsync(Item newItem) => default;
    }
}
