// <copyright file="Batch8PentagramGameplayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests full Season 9 Pentagram and Errtel gameplay, persistence, combat clash math, and material drops.</summary>
[TestFixture]
internal class Batch8PentagramGameplayTests : ActionTestBase
{
    private string _tempDir = null!;
    private string _stateFile = null!;
    private PentagramService _service = null!;

    /// <summary>Creates an isolated temp state file for each test.</summary>
    [SetUp]
    public void SetUpPentagram()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-pentagram-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._stateFile = Path.Combine(this._tempDir, "pentagram-state.json");
        this._service = new PentagramService(new FileHnmoStateStore(), this._stateFile);
    }

    /// <summary>Removes the temp state file.</summary>
    [TearDown]
    public void TearDownPentagram()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Full F5:5B lifecycle: equip, attach, level-up (with material), rank-up, remove, unequip, and state JSON.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullLifecycleAndPersistenceWorkEndToEndAsync()
    {
        var settings = CreateEnabledSettings();
        settings.ErrtelLevelUpBaseRatePct = 100;
        settings.ErrtelRankUpRatePct = 100;
        settings.ErrtelLevelUpZenPerLevel = 1_000;
        settings.ErrtelRankUpZen = 2_000;
        settings.ErrtelExtractZen = 500;
        settings.ErrtelLevelUpMaterials = [new { level = 2, group = 14, number = 13, count = 1 }];

        await this.EnterSeasonNineAsync(settings).ConfigureAwait(false);
        this.Money = 50_000;

        var pentDef = this.RegisterItem(12, 200, EquipmentSlots.PentagramSlot);
        var errtelDef = this.RegisterItem(12, 221);
        var blessDef = this.RegisterItem(14, 13);

        var pentItem = ModelBuilder.Item(pentDef);
        pentItem.PentagramElement = (byte)PentagramElement.Fire;
        pentItem.Serial = Guid.NewGuid();
        var errtelItem = ModelBuilder.Item(errtelDef, level: 1);
        errtelItem.PentagramElement = (byte)PentagramElement.Fire;
        var blessItem = ModelBuilder.Item(blessDef);

        await this.Player.Inventory!.AddItemAsync(20, pentItem).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(21, errtelItem).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(22, blessItem).ConfigureAwait(false);

        // Equip pentagram
        var equip = await this._service.HandleCommandAsync(this.Player, PentagramAction.Equip, 20, 0, 0, settings).ConfigureAwait(false);
        Assert.That(equip.Ok, Is.True, equip.Message);
        Assert.That(this.Player.Inventory.GetItem(EquipmentSlots.PentagramSlot), Is.EqualTo(pentItem));

        // Attach Errtel into slot 0
        var attach = await this._service.HandleCommandAsync(this.Player, PentagramAction.AttachErrtel, 21, 0, PentagramService.EquippedSentinel, settings).ConfigureAwait(false);
        Assert.That(attach.Ok, Is.True, attach.Message);
        Assert.That(this.Player.Inventory.GetItem(21), Is.Null);

        // Level up Errtel option 0 from 1 -> 2 consuming Bless + 2000 Zen
        var levelUp = await this._service.HandleCommandAsync(this.Player, PentagramAction.LevelUpErrtel, 0, 0, PentagramService.EquippedSentinel, settings).ConfigureAwait(false);
        Assert.That(levelUp.Ok, Is.True, levelUp.Message);
        Assert.That(this.Player.Inventory.GetItem(22), Is.Null);

        // Rank up Errtel adding option index 1 at level 1
        var rankUp = await this._service.HandleCommandAsync(this.Player, PentagramAction.RankUpErrtel, 0, 0, PentagramService.EquippedSentinel, settings).ConfigureAwait(false);
        Assert.That(rankUp.Ok, Is.True, rankUp.Message);

        // Reload via fresh PentagramService instance to prove persistence survives restart
        var reloaded = new PentagramService(new FileHnmoStateStore(), this._stateFile);
        var state = reloaded.LoadItemState(this.Player, pentItem);
        var parsed = ErrtelSlotText.Parse(state.Errtels);
        Assert.That(parsed[0], Is.Not.Null);
        Assert.That(parsed[0]!.Options, Has.Count.EqualTo(2));
        Assert.That(parsed[0]!.Options[0], Is.EqualTo(new ErrtelOption(0, 2)));
        Assert.That(parsed[0]!.Options[1], Is.EqualTo(new ErrtelOption(1, 1)));

        // Verify live F5:5C JSON reports enabled: true and non-null arrays
        using (var doc = JsonDocument.Parse(rankUp.PayloadJson))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("pentagrams").GetArrayLength(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("slots").GetArrayLength(), Is.EqualTo(5));
            Assert.That(doc.RootElement.GetProperty("grades").GetArrayLength(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("errtels").ValueKind, Is.EqualTo(JsonValueKind.Array));
            Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        }

        // Extract Errtel back to bag
        var remove = await this._service.HandleCommandAsync(this.Player, PentagramAction.RemoveErrtel, 0, PentagramService.EquippedSentinel, 0, settings).ConfigureAwait(false);
        Assert.That(remove.Ok, Is.True, remove.Message);
        Assert.That(ErrtelSlotText.Parse(this._service.LoadItemState(this.Player, pentItem).Errtels)[0], Is.Null);
        Assert.That(this.Player.Inventory.Items.Any(x => x.Definition == errtelDef), Is.True);

        // Unequip pentagram back to bag
        var unequip = await this._service.HandleCommandAsync(this.Player, PentagramAction.Unequip, 25, 0, 0, settings).ConfigureAwait(false);
        Assert.That(unequip.Ok, Is.True, unequip.Message);
        Assert.That(this.Player.Inventory.GetItem(EquipmentSlots.PentagramSlot), Is.Null);
        Assert.That(this.Player.Inventory.GetItem(25), Is.EqualTo(pentItem));
    }

    /// <summary>Material mix enforces PentagramMaterialsEnabled and consumes required ingredients atomically.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MaterialMixAndGuardsWorkAsync()
    {
        var settings = CreateEnabledSettings();
        settings.PentagramMixes = [new { requiredGroup = 14, requiredNumber = 14, requiredCount = 1, resultGroup = 12, resultNumber = 221, zen = 1_000, rate = 100 }];

        await this.EnterSeasonNineAsync(settings).ConfigureAwait(false);
        this.Money = 10_000;

        var soulDef = this.RegisterItem(14, 14);
        var errtelDef = this.RegisterItem(12, 221);
        await this.Player.Inventory!.AddItemAsync(20, ModelBuilder.Item(soulDef)).ConfigureAwait(false);

        // Materials disabled -> refused without consuming
        settings.PentagramMaterialsEnabled = false;
        var disabled = await this._service.HandleCommandAsync(this.Player, PentagramAction.Mix, 0, (byte)PentagramElement.Water, 0, settings).ConfigureAwait(false);
        Assert.That(disabled.Ok, Is.False);
        Assert.That(disabled.Code, Is.EqualTo("materials_disabled"));
        Assert.That(this.Player.Inventory.GetItem(20), Is.Not.Null);

        // Re-enable and run mix -> consumes Soul and grants Water Errtel
        settings.PentagramMaterialsEnabled = true;
        var mixed = await this._service.HandleCommandAsync(this.Player, PentagramAction.Mix, 0, (byte)PentagramElement.Water, 0, settings).ConfigureAwait(false);
        Assert.That(mixed.Ok, Is.True, mixed.Message);
        Assert.That(this.Player.Inventory.GetItem(20), Is.Null);
        Assert.That(this.Player.Inventory.Items.Any(x => x.Definition == errtelDef && x.PentagramElement == (byte)PentagramElement.Water), Is.True);
        Assert.That(this.Player.Money, Is.EqualTo(9_000));

        // Busy trade/crafting window blocks actions
        this.Player.BackupInventory = new(this.Player.Inventory);
        var busy = await this._service.HandleCommandAsync(this.Player, PentagramAction.Mix, 0, 0, 0, settings).ConfigureAwait(false);
        Assert.That(busy.Ok, Is.False);
        Assert.That(busy.Code, Is.EqualTo("busy"));
        this.Player.BackupInventory = null;
    }

    /// <summary>Validation refuses mismatched Errtel elements, locked slots, and wrong-realm equips.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ValidationRefusesInvalidOperationsAsync()
    {
        var settings = CreateEnabledSettings();
        await this.EnterSeasonNineAsync(settings).ConfigureAwait(false);

        var pentDef = this.RegisterItem(12, 200, EquipmentSlots.PentagramSlot);
        var errtelDef = this.RegisterItem(12, 221);
        var pentItem = ModelBuilder.Item(pentDef);
        pentItem.PentagramElement = (byte)PentagramElement.Fire;
        var wrongErrtel = ModelBuilder.Item(errtelDef, level: 1);
        wrongErrtel.PentagramElement = (byte)PentagramElement.Water;
        await this.Player.Inventory!.AddItemAsync(EquipmentSlots.PentagramSlot, pentItem).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(20, wrongErrtel).ConfigureAwait(false);

        // Element mismatch rejected
        var mismatch = await this._service.HandleCommandAsync(this.Player, PentagramAction.AttachErrtel, 20, 0, PentagramService.EquippedSentinel, settings).ConfigureAwait(false);
        Assert.That(mismatch.Ok, Is.False);
        Assert.That(mismatch.Code, Is.EqualTo("element_mismatch"));

        // Grade 0 has 2 usable slots (0, 1); slot 4 is locked
        wrongErrtel.PentagramElement = (byte)PentagramElement.Fire;
        var locked = await this._service.HandleCommandAsync(this.Player, PentagramAction.AttachErrtel, 20, 4, PentagramService.EquippedSentinel, settings).ConfigureAwait(false);
        Assert.That(locked.Ok, Is.False);
        Assert.That(locked.Code, Is.EqualTo("invalid_slot"));

        // Non-Season 9 realm reports disabled
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Realm = RealmKind.SeasonSix;
        (this.Player, this.Views) = await this.EnterAsync("S6Refuse").ConfigureAwait(false);
        var wrongRealm = await this._service.HandleCommandAsync(this.Player, PentagramAction.Refresh, 0, 0, 0, settings).ConfigureAwait(false);
        Assert.That(wrongRealm.Ok, Is.False);
        Assert.That(wrongRealm.Code, Is.EqualTo("disabled"));
    }

    /// <summary>BuildClash applies elemental advantage, set critical bonus, and zero overhead without a worn pentagram.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ElementalDamageClashAndSetBonusWorkAsync()
    {
        var settings = CreateEnabledSettings();
        settings.PentagramElementalAdvantageBonusPct = 20;
        settings.PentagramCriticalBonusPct = 25;
        settings.PentagramElementalDamageMultiplier = 1.0;
        settings.PentagramMonstersHaveElements = true;
        settings.MonsterElements = [new { monster = 10, element = (int)PentagramElement.Darkness }];

        await this.EnterSeasonNineAsync(settings).ConfigureAwait(false);

        // No pentagram equipped -> null clash (zero overhead, zero RNG draws)
        Assert.That(PentagramService.BuildClash(this.Player, this.Player), Is.Null);

        // Equip Fire pentagram with 3 matching Fire Errtels (unlocks set bonus +25%)
        var pentDef = this.RegisterItem(12, 200, EquipmentSlots.PentagramSlot);
        var pentItem = ModelBuilder.Item(pentDef);
        pentItem.PentagramElement = (byte)PentagramElement.Fire;
        pentItem.PentagramErrtels = ErrtelSlotText.Format(
        [
            new ErrtelSlot(221, (byte)PentagramElement.Fire, [new ErrtelOption(0, 10)]),
            new ErrtelSlot(222, (byte)PentagramElement.Fire, [new ErrtelOption(0, 10)]),
            new ErrtelSlot(223, (byte)PentagramElement.Fire, [new ErrtelOption(0, 10)]),
        ]);
        await this.Player.Inventory!.AddItemAsync(EquipmentSlots.PentagramSlot, pentItem).ConfigureAwait(false);

        var clash = PentagramService.BuildClash(this.Player, this.Player);
        Assert.That(clash, Is.Not.Null);
        Assert.That(clash!.AttackerElement, Is.EqualTo(PentagramElement.Fire));
        Assert.That(clash.Attacker.GetSum(0), Is.EqualTo(30));
        Assert.That(clash.DamageMultiplier, Is.EqualTo(1.25).Within(0.0001));

        // Fire beats Darkness -> +20% advantage on top of 1.25x set bonus
        var fireVsDark = clash with { DefenderElement = PentagramElement.Darkness };
        Assert.That(ElementalDamage.Get(fireVsDark, isPvp: false), Is.EqualTo(45)); // 30 * 1.20 * 1.25 = 45

        // Water beats Fire -> disadvantage (-10%) on top of 1.25x set bonus
        var fireVsWater = clash with { DefenderElement = PentagramElement.Water };
        Assert.That(ElementalDamage.Get(fireVsWater, isPvp: false), Is.EqualTo(34)); // round(30 * 0.90 * 1.25) = 34
    }

    /// <summary>Material drops are zero-RNG when disabled/unconfigured and honor PentagramMaterialDrops when enabled.</summary>
    [Test]
    public void MaterialDropHonorsConfigAndRealm()
    {
        var def = this.RegisterItem(12, 221);
        var disabled = new SeasonNineSystemsConfiguration();
        var emptyRng = new ScriptedRandomSource();
        this.World.Realm = RealmKind.SeasonNine;
        Assert.That(PentagramService.TryRollMaterialDrop(this.World, 100, 91, emptyRng, disabled), Is.Null);
        Assert.That(emptyRng.Draws, Is.Empty);

        var enabled = CreateEnabledSettings();
        enabled.PentagramMaterialDrops = [new { map = 91, minLevel = 50, group = 12, number = 221, chance = 1.0 }];
        Assert.That(PentagramService.TryRollMaterialDrop(this.World, 40, 91, new ScriptedRandomSource(), enabled), Is.Null);
        Assert.That(PentagramService.TryRollMaterialDrop(this.World, 60, 91, new ScriptedRandomSource(0.0), enabled), Is.EqualTo(def));

        // PentagramMaterialsEnabled = false suppresses drops
        enabled.PentagramMaterialsEnabled = false;
        Assert.That(PentagramService.TryRollMaterialDrop(this.World, 60, 91, new ScriptedRandomSource(), enabled), Is.Null);
    }

    private static SeasonNineSystemsConfiguration CreateEnabledSettings() => new()
    {
        Enabled = true,
        SeasonNineOnly = true,
        PentagramEnabled = true,
        PentagramMaterialsEnabled = true,
    };

    private async Task EnterSeasonNineAsync(SeasonNineSystemsConfiguration settings)
    {
        var plugIn = new SeasonNineSystemsPlugIn { Configuration = settings };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Realm = RealmKind.SeasonNine;
        (this.Player, this.Views) = await this.EnterAsync("PentPlayer").ConfigureAwait(false);
    }

    private Model.ItemDefinition RegisterItem(byte group, short number, params int[] slots)
    {
        var def = this.Kind(slots);
        (def.Group, def.Number, def.Durability, def.MaximumItemLevel) = (group, number, 10, 10);
        this.World.Configuration.Items.Add(def);
        return def;
    }
}
