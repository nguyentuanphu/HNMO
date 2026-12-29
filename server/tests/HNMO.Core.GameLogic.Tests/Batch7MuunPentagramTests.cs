// <copyright file="Batch7MuunPentagramTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Muun and Pentagram safe-off payloads, settings compatibility, slot validation, and master level cap.</summary>
[TestFixture]
internal class Batch7MuunPentagramTests : ActionTestBase
{
    /// <summary>Decimal and integer values deserialize into <see cref="SeasonNineSystemsConfiguration.MuunEvoPointMultiplier"/>, and unknown fields round-trip.</summary>
    [Test]
    public void SettingsDeserializeDecimalMultiplierAndPreserveExtensionData()
    {
        const string decimalJson = """
            {
              "MuunEvoPointMultiplier": 1.5,
              "PentagramMaterialsEnabled": false,
              "PentagramMonstersHaveElements": false,
              "PentagramCriticalBonusPct": 22,
              "ErrtelRankUps": [{ "rank": 2 }],
              "ErrtelLevelUpMaterials": [{ "group": 14, "number": 16 }],
              "PentagramMaterialDrops": [{ "map": 91 }],
              "PentagramMixes": [{ "mix": 1 }],
              "FutureLegacyKey": "keep-me"
            }
            """;

        var loaded = JsonSerializer.Deserialize<SeasonNineSystemsConfiguration>(decimalJson)!;
        Assert.That(loaded.MuunEvoPointMultiplier, Is.EqualTo(1.5).Within(0.0001));
        Assert.That(loaded.PentagramMaterialsEnabled, Is.False);
        Assert.That(loaded.PentagramMonstersHaveElements, Is.False);
        Assert.That(loaded.PentagramCriticalBonusPct, Is.EqualTo(22));
        Assert.That(loaded.ErrtelRankUps, Has.Count.EqualTo(1));
        Assert.That(loaded.ErrtelLevelUpMaterials, Has.Count.EqualTo(1));
        Assert.That(loaded.PentagramMaterialDrops, Has.Count.EqualTo(1));
        Assert.That(loaded.PentagramMixes, Has.Count.EqualTo(1));
        Assert.That(loaded.ExtensionData, Is.Not.Null);
        Assert.That(loaded.ExtensionData!["FutureLegacyKey"].GetString(), Is.EqualTo("keep-me"));

        var roundTripped = JsonSerializer.Serialize(loaded);
        Assert.That(roundTripped, Does.Contain("\"FutureLegacyKey\":\"keep-me\""));

        const string intJson = """{ "MuunEvoPointMultiplier": 2 }""";
        var fromInt = JsonSerializer.Deserialize<SeasonNineSystemsConfiguration>(intJson)!;
        Assert.That(fromInt.MuunEvoPointMultiplier, Is.EqualTo(2.0).Within(0.0001));

        var defaults = new SeasonNineSystemsConfiguration();
        Assert.That(defaults.MuunEvoPointMultiplier, Is.EqualTo(1.0));
        Assert.That(defaults.ErrtelRankUps, Is.Not.Null.And.Empty);
        Assert.That(defaults.ErrtelLevelUpMaterials, Is.Not.Null.And.Empty);
        Assert.That(defaults.PentagramMaterialDrops, Is.Not.Null.And.Empty);
        Assert.That(defaults.PentagramMixes, Is.Not.Null.And.Empty);
    }

    /// <summary>Safe-off payloads always report <c>enabled: false</c> and non-null empty arrays.</summary>
    [Test]
    public void DisabledPayloadsExposeEmptyArraysAndEnabledFalse()
    {
        using var muun = JsonDocument.Parse(SeasonNineSystemsPlugIn.CreateDisabledMuunPayload("off"));
        Assert.That(muun.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(muun.RootElement.GetProperty("equipped").ValueKind, Is.EqualTo(JsonValueKind.Array));
        Assert.That(muun.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(0));
        Assert.That(muun.RootElement.GetProperty("inventory").GetArrayLength(), Is.EqualTo(0));
        Assert.That(muun.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(0));
        Assert.That(muun.RootElement.GetProperty("pets").GetArrayLength(), Is.EqualTo(0));

        using var pentagram = JsonDocument.Parse(SeasonNineSystemsPlugIn.CreateDisabledPentagramPayload("off"));
        Assert.That(pentagram.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(pentagram.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(0));
        Assert.That(pentagram.RootElement.GetProperty("pentagrams").GetArrayLength(), Is.EqualTo(0));
        Assert.That(pentagram.RootElement.GetProperty("errtels").GetArrayLength(), Is.EqualTo(0));
        Assert.That(pentagram.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(0));
        Assert.That(pentagram.RootElement.GetProperty("slots").GetArrayLength(), Is.EqualTo(0));
        Assert.That(pentagram.RootElement.GetProperty("grades").GetArrayLength(), Is.EqualTo(0));
    }

    /// <summary>Equipping into the pentagram slot is governed by <see cref="PentagramSlotRules.Accepts"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveItemEnforcesPentagramSlotRulesAsync()
    {
        // Season 6 rejects even valid pentagram item ID (12, 200)
        var s6Pentagram = this.Kind(EquipmentSlots.PentagramSlot);
        (s6Pentagram.Group, s6Pentagram.Number) = (12, 200);
        await this.Player.Inventory!.AddItemAsync(20, ModelBuilder.Item(s6Pentagram)).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, EquipmentSlots.PentagramSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(EquipmentSlots.PentagramSlot), Is.Null);

        // Season 9 rejects invalid item ID (12, 199) in pentagram slot
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Realm = RealmKind.SeasonNine;
        (this.Player, this.Views) = await this.EnterAsync("S9Pent").ConfigureAwait(false);
        var invalid = this.Kind(EquipmentSlots.PentagramSlot);
        (invalid.Group, invalid.Number) = (12, 199);
        await this.Player.Inventory!.AddItemAsync(20, ModelBuilder.Item(invalid)).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, EquipmentSlots.PentagramSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(EquipmentSlots.PentagramSlot), Is.Null);

        // Season 9 accepts valid pentagram item ID (12, 200)
        var valid = this.Kind(EquipmentSlots.PentagramSlot);
        (valid.Group, valid.Number) = (12, 200);
        await this.Player.Inventory!.AddItemAsync(21, ModelBuilder.Item(valid)).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, EquipmentSlots.PentagramSlot, Storages.Inventory).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(EquipmentSlots.PentagramSlot)?.Definition, Is.EqualTo(valid));
    }

    /// <summary>When active on Season 9, <see cref="SeasonNineSystemsConfiguration.MasterLevelMaxCap"/> caps master level progress.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterLevelMaxCapIsEnforcedOnSeasonNineAsync()
    {
        var plugIn = new SeasonNineSystemsPlugIn
        {
            Configuration = new() { Enabled = true, SeasonNineOnly = true, MasterLevelMaxCap = 150 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Realm = RealmKind.SeasonNine;
        this.World.Class.IsMasterClass = true;
        var character = this.World.Character();
        character.Name = "MasterCap";
        character.Inventory!.Money = 500;
        var levelAttr = character.Attributes.FirstOrDefault(x => x.Definition?.Id == Stats.Level.Id);
        if (levelAttr is not null)
        {
            levelAttr.Value = 400;
        }
        else
        {
            character.Attributes.Add(new Model.StatAttribute(Stats.Level, 400));
        }

        var masterAttr = character.Attributes.FirstOrDefault(x => x.Definition?.Id == Stats.MasterLevel.Id);
        if (masterAttr is not null)
        {
            masterAttr.Value = 150;
        }
        else
        {
            character.Attributes.Add(new Model.StatAttribute(Stats.MasterLevel, 150));
        }

        (this.Player, this.Views) = await this.World.EnterAsync(character).ConfigureAwait(false);

        Assert.That(SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(this.Player, 200), Is.EqualTo(150));

        var beforeXp = this.Player.SelectedCharacter!.MasterExperience;
        await this.Player.AddExperienceAsync(1_000_000, null).ConfigureAwait(false);
        Assert.That((int)this.Player.Attributes![Stats.MasterLevel], Is.EqualTo(150));
        Assert.That(this.Player.SelectedCharacter.MasterExperience, Is.EqualTo(beforeXp));
    }
}
