// <copyright file="SettingsCopierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="SettingsCopier"/> across seasons and missing references.</summary>
[TestFixture]
public sealed class SettingsCopierTests
{
    [Test]
    public void Export_StripsRefAndIdMetadata_ResolvesSiblingRef_AndRejectsUnknownRef()
    {
        var json = """
                   {
                     "First": { "$id": "2", "Code": 7 },
                     "Second": { "$ref": "2" },
                     "Enabled": true,
                     "Amount": 42
                   }
                   """;

        var exported = SettingsCopier.Export(typeof(TestCopyConfig), json);
        Assert.That(exported, Is.Not.Null);
        var text = exported!.ToJsonString();
        Assert.That(text, Does.Not.Contain("$id"));
        Assert.That(text, Does.Not.Contain("$ref"));
        Assert.That(exported["Second"]?["Code"]?.GetValue<int>(), Is.EqualTo(7));
        Assert.That(exported["Amount"]?.GetValue<int>(), Is.EqualTo(42));
        Assert.That(exported["Enabled"]?.GetValue<bool>(), Is.True);

        var unknownRef = """{"Broken": {"$ref": "999"}}""";
        Assert.Throws<JsonException>(() => SettingsCopier.Export(typeof(TestCopyConfig), unknownRef));
    }

    [Test]
    public void ThingsOfAndMissingIn_DetectItemsAndMapsAcrossConfigurations()
    {
        var sourceGame = CreateGameConfig("Lorencia", 0, "Kris", 0, 0);
        var targetGame = CreateGameConfig("Noria", 3, "Short Sword", 0, 1);

        var copied = JsonNode.Parse("""{"ItemGroup":0,"ItemNumber":0,"MapNumber":0}""")!.AsObject();
        var things = SettingsCopier.ThingsOf(copied, sourceGame).ToList();
        var missing = SettingsCopier.MissingIn(things, targetGame);

        Assert.That(missing.Any(t => t.Kind == "item"), Is.True);
        Assert.That(missing.Any(t => t.Kind == "map"), Is.True);

        var sameMissing = SettingsCopier.MissingIn(things, sourceGame);
        Assert.That(sameMissing, Is.Empty);
    }

    [Test]
    public void Import_AppliesCopiedValuesAndRejectsIncompatibleValueTypes()
    {
        var stored = JsonSerializer.Serialize(new TestCopyConfig { Amount = 10 });
        var copied = JsonNode.Parse("""{"Amount": 99}""")!.AsObject();
        var imported = SettingsCopier.Import(typeof(TestCopyConfig), copied, stored, new HashSet<(string Kind, int Group, int Number)>(), null);
        var result = JsonSerializer.Deserialize<TestCopyConfig>(imported);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Amount, Is.EqualTo(99));

        var badCopied = JsonNode.Parse("""{"Amount": "not-an-integer"}""")!.AsObject();
        Assert.Throws<JsonException>(() =>
            SettingsCopier.Import(typeof(TestCopyConfig), badCopied, stored, new HashSet<(string, int, int)>(), null));
    }

    private static GameConfiguration CreateGameConfig(string mapName, short mapNumber, string itemName, byte group, short number)
    {
        var game = new HNMO.Persistence.BasicModel.GameConfiguration();
        game.Maps.Add(new HNMO.Persistence.BasicModel.GameMapDefinition { Name = mapName, Number = mapNumber, IsActive = true });
        game.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Name = itemName, Group = group, Number = number, IsActive = true });
        return game;
    }

    private sealed class TestCopyConfig
    {
        public bool Enabled { get; set; }

        public int Amount { get; set; }

        public ItemDefinition? RewardItem { get; set; }

        public GameMapDefinition? TargetMap { get; set; }
    }
}
