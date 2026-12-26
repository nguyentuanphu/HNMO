// <copyright file="GameTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.InMemory;

/// <summary>Tests the tables of the content. Their rows are invented.</summary>
[TestFixture]
public class GameTableTests
{
    private static readonly Guid RootId = SeedIds.Create<GameConfiguration>(1);

    private InMemoryPersistenceContextProvider _provider = null!;
    private Dictionary<string, byte[]> _files = null!;

    /// <summary>Writes the tables of a small game.</summary>
    [SetUp]
    public void WriteTables()
    {
        this._provider = new();
        using var context = this._provider.CreateNewContext();
        this._files = GameTableWriter.Write(CreateGame(context)).ToDictionary();
    }

    /// <summary>Everything is the same after writing and reading, and the files don't depend on the order of the lists.</summary>
    [Test]
    public void GameIsTheSameAfterReading()
    {
        var configuration = this.ReadGame(out var later);
        var monster = configuration.Monsters.Single();
        var item = configuration.Items.Single();
        var maps = configuration.Maps.OrderBy(x => x.Number).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(configuration.MaximumLevel, Is.Zero, "The global settings aren't in the tables.");
            Assert.That(configuration.PlugInConfigurations, Is.Empty);
            Assert.That(item.Name.Value, Is.EqualTo("Sword||vi=Kiếm \"ngắn\""));
            Assert.That(item.ItemSlot, Is.SameAs(configuration.ItemSlotTypes.Single()));
            Assert.That(item.ItemSlot!.ItemSlots, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(item.BasePowerUpAttributes.Single().TargetAttribute, Is.SameAs(configuration.Attributes.Single()));
            Assert.That(monster.MerchantStore!.Items.Single().Definition, Is.SameAs(item));
            Assert.That(monster.MerchantStore.Items.Single().ItemSlot, Is.EqualTo(3));
            Assert.That(monster.RespawnDelay, Is.EqualTo(TimeSpan.FromMilliseconds(1500)));
            Assert.That(configuration.GlobalBaseAttributeValues.Single().Definition, Is.SameAs(configuration.Attributes.Single()));
            Assert.That((configuration.GlobalBaseAttributeValues.Single().Value, configuration.GlobalBaseAttributeValues.Single().AggregateType), Is.EqualTo((0.1f, AggregateType.Multiplicate)));
            Assert.That(configuration.Attributes.Single().GetId(), Is.EqualTo(new Guid("11111111-0000-0000-0000-000000000001")));
            Assert.That(maps.ConvertAll(x => x.SafezoneMap), Is.All.Null, "It has to wait.");
            Assert.That(maps[0].TerrainData, Is.EqualTo(new byte[] { 1, 2, 255 }));
            Assert.That(maps[1].TerrainData, Is.Null);
            Assert.That((maps[1].ExitGates.Single().Map, maps[1].ExitGates.Single().X1), Is.EqualTo((maps[1], 12)));
            Assert.That((maps[0].MonsterSpawns.Single().GameMap, maps[0].MonsterSpawns.Single().MonsterDefinition), Is.EqualTo((maps[0], monster)));
            Assert.That(configuration.ItemSetGroups.Single().Items.Single().ItemSetGroup, Is.SameAs(configuration.ItemSetGroups.Single()));
            Assert.That(item.PossibleItemSetGroups.Single(), Is.SameAs(configuration.ItemSetGroups.Single()));
        });

        var value = configuration.MagicEffects.Single().PowerUpDefinitions.Single().Boost!.ConstantValue;
        Assert.That((value.Value, value.AggregateType), Is.EqualTo((0.0000001f, AggregateType.AddFinal)));
        later();
        Assert.That(maps.ConvertAll(x => x.SafezoneMap), Is.EqualTo(new[] { maps[1], maps[0] }));

        var turned = configuration.Maps.Reverse().ToList();
        configuration.Maps.Clear();
        turned.ForEach(configuration.Maps.Add);
        Assert.That(GameTableWriter.Write(configuration), Is.EqualTo(this._files));
    }

    /// <summary>A person can read the files: each row has its line, and the names of enumerations and Vietnamese letters stay.</summary>
    [Test]
    public void FilesCanBeRead()
    {
        Assert.That(this._files, Has.Count.GreaterThan(70));
        Assert.That(Encoding.UTF8.GetString(this._files["ItemSlotType.json"]), Is.EqualTo($"{{\n\"columns\": [\"Id\",\"Description\",\"ItemSlots\"],\n\"rows\": [\n[\"{SeedIds.Create<ItemSlotType>(7)}\", \"Hands\", [0,1]]\n]\n}}\n"));
        Assert.That(Encoding.UTF8.GetString(this._files["Skill.json"]), Does.EndWith("],\n\"rows\": []\n}\n"));
        Assert.That(Encoding.UTF8.GetString(this._files["ItemDefinition.json"]), Does.Contain("Kiếm"));
        Assert.That(Encoding.UTF8.GetString(this._files["ConstValueAttribute.json"]), Does.Contain("\"Multiplicate\""));
        Assert.That(this._files.Keys, Does.Not.Contain("PlugInConfiguration.json"));
        Assert.That(this.GetColumns("GameConfiguration.json"), Does.Contain("Maps").And.Not.Contain("PlugInConfigurations").And.Not.Contain("MaximumLevel"));
        Assert.That(this.GetColumns("ExitGate.json"), Does.Not.Contain("Map"), "The list of the map says it already.");
    }

    /// <summary>Only references in a circle wait. A map before or behind the circle has its safe zone at once.</summary>
    /// <param name="first">The safe zone of the map 0.</param>
    /// <param name="second">The safe zone of the map 2.</param>
    /// <param name="waiting">The numbers of the maps which have to wait.</param>
    [TestCase(2, 0, "0 2")]
    [TestCase(0, 0, "0")]
    [TestCase(2, 2, "2")]
    public void OnlyCirclesWait(int first, int second, string waiting)
    {
        this.Change("GameMapDefinition.json", x =>
        {
            var column = this.GetColumns("GameMapDefinition.json").IndexOf("SafezoneMap");
            x["rows"]![0]![column] = GetId(first);
            x["rows"]![1]![column] = GetId(second);
        });
        var maps = this.ReadGame(out var later).Maps.OrderBy(x => x.Number).ToList();
        var expected = new short?[] { (short)first, (short)second };
        Assert.That(string.Join(' ', maps.Where((x, i) => x.SafezoneMap?.Number != expected[i]).Select(x => x.Number)), Is.EqualTo(waiting));
        later();
        Assert.That(maps.Select(x => x.SafezoneMap?.Number), Is.EqualTo(expected));

        static string GetId(int number) => $"{SeedIds.Create<GameMapDefinition>((short)number)}";
    }

    /// <summary>The columns can be in another order.</summary>
    [Test]
    public void OrderOfColumnsDoesNotMatter()
    {
        this.Change("ItemSlotType.json", x =>
        {
            x["columns"] = new JsonArray("ItemSlots", "Id", "Description");
            x["rows"] = new JsonArray(new JsonArray(new JsonArray(4), $"{SeedIds.Create<ItemSlotType>(7)}", "Feet"));
        });
        var type = this.ReadGame(out _).ItemSlotTypes.Single();
        Assert.That((type.Description.Value, type.ItemSlots.Single()), Is.EqualTo(("Feet", 4)));
    }

    /// <summary>Each mistake is found, with its place.</summary>
    /// <param name="file">The file.</param>
    /// <param name="column">The column; <c>null</c> for a whole row.</param>
    /// <param name="json">The wrong cell or row.</param>
    /// <param name="error">A part of the message.</param>
    [TestCase("ItemDefinition.json", "Group", "\"x\"", "ItemDefinition.json, row 1 (00000080-0001-0002-0000-000000000000), Group: ")]
    [TestCase("ItemDefinition.json", "Group", "256", ", Group: ")]
    [TestCase("ItemDefinition.json", "Group", "null", ", Group: ")]
    [TestCase("ItemDefinition.json", "Name", "5", ", Name: It isn't a text.")]
    [TestCase("ItemDefinition.json", "IntroducedIn", "\"Season99\"", ", IntroducedIn: ")]
    [TestCase("ItemDefinition.json", "ItemSlot", "\"abc\"", ", ItemSlot: ")]
    [TestCase("ItemDefinition.json", "ItemSlot", "\"11111111-0000-0000-0000-000000000009\"", ", ItemSlot: ItemSlotType has no row 11111111-0000-0000-0000-000000000009.")]
    [TestCase("ItemDefinition.json", "ItemSlot", "\"11111111-0000-0000-0000-000000000001\"", ", ItemSlot: ItemSlotType has no row 11111111-0000-0000-0000-000000000001.")]
    [TestCase("ItemDefinition.json", "QualifiedCharacters", "null", ", QualifiedCharacters: A list can be empty, but not null.")]
    [TestCase("GameConfiguration.json", "Attributes", "[\"11111111-0000-0000-0000-000000000001\",\"11111111-0000-0000-0000-000000000001\"]", ", Attributes: 11111111-0000-0000-0000-000000000001 is there 2 times.")]
    [TestCase("GameConfiguration.json", "Attributes", "[]", "AttributeDefinition.json (11111111-0000-0000-0000-000000000001): it belongs to nothing.")]
    [TestCase("PowerUpDefinitionValue.json", "ConstantValue", "null", ", ConstantValue: It's required.")]
    [TestCase("Item.json", "Definition", "null", ", Definition: It's required.")]
    [TestCase("ItemSlotType.json", null, "[1, 2]", "ItemSlotType.json, row 1: it needs 3 cells.")]
    [TestCase("ItemSlotType.json", null, "{}", "ItemSlotType.json, row 1: it needs 3 cells.")]
    [TestCase("ItemSlotType.json", null, "[\"x\", \"Hands\", []]", "ItemSlotType.json, row 1: it has no valid identifier.")]
    [TestCase("ItemSlotType.json", null, "[7, \"Hands\", []]", "ItemSlotType.json, row 1: it has no valid identifier.")]
    [TestCase("ItemSlotType.json", null, "[\"00000000-0000-0000-0000-000000000000\", \"Hands\", []]", "ItemSlotType.json, row 1: it has no valid identifier.")]
    [TestCase("ItemSlotType.json", null, "[\"11111111-0000-0000-0000-000000000001\", \"Hands\", []]", "the identifier is there already, in ")]
    public void MistakesInRowsAreFound(string file, string? column, string json, string error)
    {
        this.Change(file, x =>
        {
            if (column is null)
            {
                x["rows"]![0] = JsonNode.Parse(json);
            }
            else
            {
                x["rows"]![0]![this.GetColumns(file).IndexOf(column)] = JsonNode.Parse(json);
            }
        });
        Assert.That(this.GetErrors(), Has.Some.Contains(error));
    }

    /// <summary>A column or a file can't be forgotten, and all mistakes come at once.</summary>
    [Test]
    public void MistakesInFilesAreFound()
    {
        this._files.Remove("Skill.json");
        this._files["ItemOptionType.json"] = "{"u8.ToArray();
        this._files["JewelMix.json"] = "{ \"columns\": [] }"u8.ToArray();
        this._files["WarpInfo.json"] = "[]"u8.ToArray();
        this.Change("ItemSlotType.json", x => x["columns"] = new JsonArray("Id", "Slots", "ItemSlots"));
        this.Change("ItemDefinition.json", x => x["columns"]!.AsArray().Add("Name"));
        this.Change("Buff.json", x => x.AsObject().Remove("rows"));
        var errors = this.GetErrors();
        Assert.Multiple(() =>
        {
            Assert.That(errors, Does.Contain("Skill.json is missing."));
            Assert.That(errors, Has.Some.StartsWith("ItemOptionType.json: "));
            Assert.That(errors, Does.Contain("JewelMix.json: the column Id is missing."));
            Assert.That(errors, Has.Some.StartsWith("WarpInfo.json: "));
            Assert.That(errors, Has.Some.StartsWith("Buff.json: "));
            Assert.That(errors, Does.Contain("ItemSlotType.json: the column Description is missing."));
            Assert.That(errors, Does.Contain("ItemSlotType.json: the column Slots is unknown."));
            Assert.That(errors, Does.Contain("ItemDefinition.json: the column Name is there 2 times."));
        });
    }

    /// <summary>An object can't belong to two others, and there is one configuration.</summary>
    [Test]
    public void EachObjectHasOneOwner()
    {
        var effect = this.GetCell("PowerUpDefinition.json", "Id");
        this.Change("MagicEffectDefinition.json", x =>
        {
            var second = x["rows"]![0]!.DeepClone();
            second[0] = "11111111-0000-0000-0000-000000000077";
            x["rows"]!.AsArray().Add(second);
        });
        this.Change("GameConfiguration.json", x =>
        {
            x["rows"]![0]![this.GetColumns("GameConfiguration.json").IndexOf("MagicEffects")]!.AsArray().Add("11111111-0000-0000-0000-000000000077");
            var second = x["rows"]![0]!.DeepClone();
            second[0] = "11111111-0000-0000-0000-000000000078";
            x["rows"]!.AsArray().Add(second);
        });
        var errors = this.GetErrors();
        Assert.That(errors, Has.Some.Matches<string>(x => x.StartsWith("MagicEffectDefinition.json (11111111-0000-0000-0000-000000000077), PowerUpDefinitions: " + effect + " belongs to ", StringComparison.Ordinal)));
        Assert.That(errors, Does.Contain("GameConfiguration.json: it needs exactly one row."));
    }

    /// <summary>An option and its own level can have the same effect. Then the level gets a copy, which is the same each time.</summary>
    [Test]
    public void LevelGetsCopyOfEffect()
    {
        var effect = this.AddOption(true);
        var option = this.ReadGame(out _).ItemOptions.Single().PossibleOptions.Single();
        var copy = option.LevelDependentOptions.Single().PowerUpDefinition!;
        Assert.That(option.PowerUpDefinition!.GetId(), Is.EqualTo(new Guid(effect)));
        Assert.That(copy, Is.Not.EqualTo(option.PowerUpDefinition));
        Assert.That(copy.Boost, Is.Not.EqualTo(option.PowerUpDefinition?.Boost));
        Assert.That(copy.TargetAttribute, Is.SameAs(option.PowerUpDefinition!.TargetAttribute).And.Not.Null);
        Assert.That((copy.Boost!.ConstantValue.Value, copy.Boost.ConstantValue.AggregateType), Is.EqualTo((3f, AggregateType.AddRaw)));

        var again = this.ReadGame(out _).ItemOptions.Single().PossibleOptions.Single().LevelDependentOptions.Single().PowerUpDefinition!;
        Assert.That((again.GetId(), again.Boost!.GetId()), Is.EqualTo((copy.GetId(), copy.Boost!.GetId())));
    }

    /// <summary>An option can have its effects only in its levels.</summary>
    [Test]
    public void OptionCanBeWithoutEffect()
    {
        this.AddOption(false);
        var option = this.ReadGame(out _).ItemOptions.Single().PossibleOptions.Single();
        Assert.That((option.PowerUpDefinition, option.LevelDependentOptions.Single().PowerUpDefinition?.Boost?.ConstantValue.Value), Is.EqualTo(((PowerUpDefinition?)null, 3f)));
    }

    /// <summary>Another effect which has two owners stays a mistake.</summary>
    [Test]
    public void OtherSharedEffectsAreMistakes()
    {
        this.AddOption(false);
        var foreign = this.GetCell("MagicEffectDefinition.json", "Id");
        this.Change("ItemOptionOfLevel.json", x => x["rows"]![0]![this.GetColumns("ItemOptionOfLevel.json").IndexOf("PowerUpDefinition")] = "11111111-0000-0000-0000-000000000005");
        Assert.That(this.GetErrors(), Has.Some.Contains("11111111-0000-0000-0000-000000000005 belongs to ").And.Some.Contains(foreign));
    }

    /// <summary>The settings of the plug-ins replace the usual ones; the others stay, and new ones are added.</summary>
    [Test]
    public void SettingsOfPlugInsAreReplaced()
    {
        using var context = this._provider.CreateNewContext();
        var configuration = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        var ids = Enumerable.Range(1, 3).Select(x => new Guid($"22222222-0000-0000-0000-00000000000{x}")).ToList();
        foreach (var id in ids.Take(2))
        {
            var plugIn = context.CreateNew<PlugInConfiguration>();
            (plugIn.TypeId, plugIn.IsActive, plugIn.CustomConfiguration) = (id, true, "{}");
            configuration.PlugInConfigurations.Add(plugIn);
        }

        var known = new Guid("11111111-0000-0000-0000-000000000001");
        var table = PlugInTable.Read(
            WritePlugIns($$$"""["{{{ids[1]}}}", false, null], ["{{{ids[2]}}}", true, {"$id": "", "List": {"$id": "", "$values": [{"$ref": "{{{known}}}"}, 2]}}]"""),
            x => x == known);
        table.ApplyTo(context, configuration);
        Assert.That(configuration.PlugInConfigurations.Select(x => (x.TypeId, x.IsActive, x.CustomConfiguration?.ReplaceLineEndings("\n"))), Is.EqualTo(new[]
        {
            (ids[0], true, "{}"),
            (ids[1], false, null),
            (ids[2], true, $$$"""
                {
                  "$id": "1",
                  "List": {
                    "$id": "2",
                    "$values": [
                      {
                        "$ref": "{{{known}}}"
                      },
                      2
                    ]
                  }
                }
                """.ReplaceLineEndings("\n")),
        }));
        Assert.That(configuration.PlugInConfigurations.Last().GetId(), Is.EqualTo(ids[2]));
    }

    /// <summary>Each mistake in the settings of the plug-ins is found.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="errors">The messages.</param>
    [TestCase("""["22222222-0000-0000-0000-000000000001", true, null], ["22222222-0000-0000-0000-000000000001", true, null]""", "PlugInConfiguration.json, row 2: (22222222-0000-0000-0000-000000000001): the identifier is there already.")]
    [TestCase("""["22222222-0000-0000-0000-000000000001", true, {"Npc": {"$ref": "11111111-0000-0000-0000-000000000009"}, "B": [{"$ref": "x"}]}]""", "PlugInConfiguration.json, row 1: (22222222-0000-0000-0000-000000000001): the game has no object 11111111-0000-0000-0000-000000000009.|PlugInConfiguration.json, row 1: (22222222-0000-0000-0000-000000000001): the game has no object x.")]
    [TestCase("""["22222222-0000-0000-0000-000000000001", 1, null], ["x", true, null], ["00000000-0000-0000-0000-000000000000", true, null], [], 5, ["22222222-0000-0000-0000-000000000002", true, []]""", "PlugInConfiguration.json, row 1: #|PlugInConfiguration.json, row 2: #|PlugInConfiguration.json, row 3: #|PlugInConfiguration.json, row 4: #|PlugInConfiguration.json, row 5: #|PlugInConfiguration.json, row 6: #")]
    public void MistakesInSettingsAreFound(string rows, string errors)
        => Assert.That(
            Assert.Throws<GameTableException>(() => PlugInTable.Read(WritePlugIns(rows), _ => false))!.Errors,
            Is.EqualTo(errors.Replace("#", "it needs an identifier, true or false, and settings or null.", StringComparison.Ordinal).Split('|')));

    /// <summary>Without the right columns or rows the settings aren't read.</summary>
    /// <param name="json">The file.</param>
    [TestCase("""{"columns": ["TypeId", "IsActive"], "rows": []}""")]
    [TestCase("""{"columns": ["TypeId", "IsActive", "Settings"]}""")]
    [TestCase("""{"columns": ["TypeId", "IsActive", "Settings"], "rows": 1}""")]
    [TestCase("[]")]
    [TestCase("{")]
    public void WrongFileOfSettingsIsRefused(string json)
        => Assert.That(Assert.Throws<GameTableException>(() => PlugInTable.Read(Encoding.UTF8.GetBytes(json), _ => true))!.Errors.Single(), Does.StartWith("PlugInConfiguration.json: "));

    /// <summary>The message has the number of mistakes and the first ones.</summary>
    [Test]
    public void MessageIsNotTooLong()
    {
        var exception = new GameTableException([.. Enumerable.Range(1, 60).Select(x => $"Mistake {x}.")]);
        Assert.That(exception.Errors, Has.Count.EqualTo(60));
        Assert.That(exception.Message, Does.StartWith("The tables of the game have 60 mistake(s):").And.Contain("Mistake 50.").And.Not.Contain("Mistake 51."));
    }

    /// <summary>The tables are only for the configuration with their identifier.</summary>
    [Test]
    public void OtherConfigurationIsRefused()
    {
        using var context = this._provider.CreateNewContext();
        var reader = GameTableReader.Read(this._files.GetValueOrDefault);
        Assert.That(() => reader.AddTo(context, context.CreateNew<GameConfiguration>()), Throws.ArgumentException);
        var other = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), new("11111111-0000-0000-0000-000000000001"));
        Assert.That(() => reader.AddTo(context, other), Throws.ArgumentException, "It's an attribute.");
    }

    /// <summary>Texts without Vietnamese are listed.</summary>
    [Test]
    public void MissingTranslationsAreListed()
    {
        var texts = GameTableReader.Read(this._files.GetValueOrDefault).GetTextsWithoutTranslation().ToList();
        Assert.That(texts, Does.Contain($"ItemSlotType {SeedIds.Create<ItemSlotType>(7)}, Description: Hands"));
        Assert.That(texts, Has.Some.EndsWith(", Name: Map 0"), "It's the same in both languages.");
        Assert.That(texts, Has.None.Contains("Sword"));
        Assert.That(texts, Has.None.Contains("Designation: Guard"));
        Assert.That(texts, Has.None.EndsWith(": "), "There is no text at all.");
    }

    /// <summary>A good configuration has only empty tables, and lists which are empty everywhere.</summary>
    [Test]
    public void EmptyTablesAreFound()
    {
        var gaps = GameConfigurationCheck.FindGaps(this.ReadCompleteGame());
        Assert.That(gaps.SelectMany(x => x.Rows), Is.Empty);
        var tables = gaps.Where(x => x.Column is null).Select(x => x.Table).ToList();
        Assert.That(tables, Is.SupersetOf(new[] { "Skill", "WarpInfo", "MonsterAttribute", "DropItemGroup" }));
        Assert.That(tables.Intersect(["GameConfiguration", "MonsterDefinition", "ItemStorage", "Item", "PowerUpDefinitionValue", "GameMapDefinition", "ExitGate"]), Is.Empty);
        var lists = gaps.Where(x => x.Column is not null).Select(x => $"{x.Table}.{x.Column}").ToList();
        Assert.That(lists, Has.Member("ItemDefinition.QualifiedCharacters"));
        Assert.That(lists.Intersect(["ItemDefinition.PossibleItemSetGroups", "GameConfiguration.GlobalAttributeCombinations", "Item.ItemSetGroups", "MonsterDefinition.Attributes"]), Is.Empty);
    }

    /// <summary>A row without what it needs is named, with its owner. What it can be without isn't a gap.</summary>
    [Test]
    public void RowsWithoutTheirReferenceAreFound()
    {
        var game = this.ReadCompleteGame();
        game.Maps.Single(x => x.Number == 0).MonsterSpawns.Single().MonsterDefinition = null;
        game.Maps.Single(x => x.Number == 2).SafezoneMap = null;
        game.MagicEffects.Single().PowerUpDefinitions.Single().TargetAttribute = null;
        game.Items.Single().ItemSlot = null;
        Assert.That(GetRows(game), Is.EquivalentTo(new[]
        {
            $"GameMapDefinition.SafezoneMap: GameMapDefinition 2 \"Snow\" ({SeedIds.Create<GameMapDefinition>(2)})",
            $"MonsterSpawnArea.MonsterDefinition: GameMapDefinition 0 \"Map 0\" ({SeedIds.Create<GameMapDefinition>(0)}), MonsterSpawnArea (11111111-0000-0000-0000-00000000000a)",
            "PowerUpDefinition.TargetAttribute: MagicEffectDefinition 0 (11111111-0000-0000-0000-000000000004), PowerUpDefinition (11111111-0000-0000-0000-000000000005)",
        }));
    }

    /// <summary>The storage has an empty object for an identifier which isn't there. It isn't in the configuration, or has no values.</summary>
    [Test]
    public void EmptyObjectsAreNotRows()
    {
        const string Wrong = "11111111-0000-0000-0000-0000000000ff";
        var game = this.ReadCompleteGame();
        using var context = this._provider.CreateNewContext();
        var item = game.Items.Single();
        item.ItemSlot = Create<ItemSlotType>(context, Wrong);
        item.PossibleItemSetGroups.Add(Create<ItemSetGroup>(context, Wrong));
        game.Maps.Single(x => x.Number == 0).SafezoneMap = Create<GameMapDefinition>(context, Wrong);
        game.MagicEffects.Single().PowerUpDefinitions.Single().Boost = Create<PowerUpDefinitionValue>(context, Wrong);
        game.Monsters.Single().MerchantStore = Create<ItemStorage>(context, Wrong);
        game.DuelConfiguration = Create<DuelConfiguration>(context, Wrong);
        var sword = $"ItemDefinition 2 \"Sword\" ({item.GetId()}): there is no {Wrong}";
        Assert.That(GetRows(game), Is.EquivalentTo(new[]
        {
            $"ItemDefinition.ItemSlot: {sword}",
            $"ItemDefinition.PossibleItemSetGroups: {sword}",
            $"GameMapDefinition.SafezoneMap: GameMapDefinition 0 \"Map 0\" ({SeedIds.Create<GameMapDefinition>(0)}): there is no {Wrong}",
            $"GameConfiguration.DuelConfiguration: GameConfiguration ({RootId}): there is no {Wrong}",
        }));
        Assert.That(GameConfigurationCheck.FindGaps(game).Where(x => x.Column is null).Select(x => x.Table), Has.Member("DuelConfiguration").And.Member("Item").And.No.Member("ItemStorage").And.No.Member("PowerUpDefinitionValue"));
    }

    /// <summary>The content comes from the tables. Maps without a terrain get it from the files, and the safe zones come at the end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContentComesFromTablesAsync()
    {
        using var context = this._provider.CreateNewContext();
        var configuration = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        var asked = new List<string>();
        var content = new TableGameContent(this._files.GetValueOrDefault, Encoding.UTF8.GetBytes, new(x =>
        {
            asked.Add(x);
            return x == "Terrain3.att" ? [7] : null;
        }));
        Assert.That(content.GetClientSerial("ab"), Is.EqualTo("ab"u8.ToArray()));
        content.ConnectSafezones(configuration);
        await content.AddToAsync(context, configuration, false).ConfigureAwait(false);
        content.SetVersions(configuration);
        content.AddItemProfiles(context, configuration);
        var maps = configuration.Maps.OrderBy(x => x.Number).ToList();
        Assert.That(maps.ConvertAll(x => x.TerrainData), Is.EqualTo(new[] { new byte[] { 1, 2, 255 }, [7] }));
        Assert.That(asked, Is.EqualTo(new[] { "Terrain3_1.att", "Terrain3.att" }));
        Assert.That(maps.ConvertAll(x => x.SafezoneMap), Is.All.Null);
        content.ConnectSafezones(configuration);
        Assert.That(maps.ConvertAll(x => x.SafezoneMap), Is.EqualTo(new[] { maps[1], maps[0] }));

        this._files.Remove("Skill.json");
        Assert.That(async () => await content.AddToAsync(context, configuration, false).ConfigureAwait(false), Throws.TypeOf<GameTableException>());
    }

    private static byte[] WritePlugIns(string rows) => Encoding.UTF8.GetBytes($$"""{"columns": ["TypeId", "IsActive", "Settings"], "rows": [{{rows}}]}""");

    private static IEnumerable<string> GetRows(GameConfiguration game)
        => GameConfigurationCheck.FindGaps(game).SelectMany(x => x.Rows, (gap, row) => $"{gap.Table}.{gap.Column}: {row}");

    private static T Create<T>(IContext context, string id)
        where T : class
        => (T)context.CreateNewWithId(typeof(T), new(id));

    private static GameConfiguration CreateGame(IContext context)
    {
        var result = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        result.MaximumLevel = 400;
        result.PlugInConfigurations.Add(context.CreateNew<PlugInConfiguration>());

        var attribute = Create<AttributeDefinition>(context, "11111111-0000-0000-0000-000000000001");
        attribute.Designation = "Strength";
        result.Attributes.Add(attribute);
        var baseValue = context.CreateNew<ConstValueAttribute>(0.1f, attribute, AggregateType.Multiplicate);
        ((IIdentifiable)baseValue).Id = new("11111111-0000-0000-0000-000000000002");
        result.GlobalBaseAttributeValues.Add(baseValue);

        var slot = (ItemSlotType)context.CreateNewWithId(typeof(ItemSlotType), SeedIds.Create<ItemSlotType>(7));
        slot.Description = "Hands";
        slot.ItemSlots.Add(0);
        slot.ItemSlots.Add(1);
        result.ItemSlotTypes.Add(slot);

        var sword = (ItemDefinition)context.CreateNewWithId(typeof(ItemDefinition), SeedIds.Create<ItemDefinition>(1, 2));
        (sword.Group, sword.Number, sword.Name, sword.ItemSlot) = (1, 2, "Sword||vi=Kiếm \"ngắn\"", slot);
        var damage = Create<ItemBasePowerUpDefinition>(context, "11111111-0000-0000-0000-000000000003");
        (damage.TargetAttribute, damage.BaseValue) = (attribute, 5);
        sword.BasePowerUpAttributes.Add(damage);
        result.Items.Add(sword);

        var effect = Create<MagicEffectDefinition>(context, "11111111-0000-0000-0000-000000000004");
        var powerUp = Create<PowerUpDefinition>(context, "11111111-0000-0000-0000-000000000005");
        powerUp.TargetAttribute = attribute;
        powerUp.Boost = Create<PowerUpDefinitionValue>(context, "11111111-0000-0000-0000-000000000006");
        powerUp.Boost.ConstantValue.AggregateType = AggregateType.AddFinal;
        typeof(PowerUpDefinitionValue).GetProperty(nameof(PowerUpDefinitionValue.ConstantValue))!.SetValue(powerUp.Boost, new SimpleElement(0.0000001f, AggregateType.AddFinal));
        effect.PowerUpDefinitions.Add(powerUp);
        result.MagicEffects.Add(effect);

        var monster = (MonsterDefinition)context.CreateNewWithId(typeof(MonsterDefinition), SeedIds.Create<MonsterDefinition>(250));
        (monster.Designation, monster.RespawnDelay) = ("Guard||vi=Lính gác", TimeSpan.FromMilliseconds(1500));
        monster.MerchantStore = Create<ItemStorage>(context, "11111111-0000-0000-0000-000000000007");
        var item = Create<Item>(context, "11111111-0000-0000-0000-000000000008");
        (item.Definition, item.ItemSlot) = (sword, 3);
        monster.MerchantStore.Items.Add(item);
        result.Monsters.Add(monster);

        var maps = new short[] { 0, 2 }.Select(x => (GameMapDefinition)context.CreateNewWithId(typeof(GameMapDefinition), SeedIds.Create<GameMapDefinition>(x))).ToList();
        (maps[0].Number, maps[0].Name, maps[0].TerrainData, maps[0].SafezoneMap) = (0, "Map 0||vi=Map 0", [1, 2, 255], maps[1]);
        (maps[1].Number, maps[1].Name, maps[1].Discriminator, maps[1].SafezoneMap) = (2, "Snow||vi=Tuyết", 1, maps[0]);
        maps.ForEach(result.Maps.Add);
        var gate = (ExitGate)context.CreateNewWithId(typeof(ExitGate), new("11111111-0000-0000-0000-000000000009"));
        (gate.Map, gate.X1) = (maps[1], 12);
        maps[1].ExitGates.Add(gate);
        var spawn = Create<MonsterSpawnArea>(context, "11111111-0000-0000-0000-00000000000a");
        (spawn.GameMap, spawn.MonsterDefinition) = (maps[0], monster);
        maps[0].MonsterSpawns.Add(spawn);
        var set = Create<ItemSetGroup>(context, "11111111-0000-0000-0000-00000000000b");
        var part = Create<ItemOfItemSet>(context, "11111111-0000-0000-0000-00000000000c");
        (part.ItemSetGroup, part.ItemDefinition) = (set, sword);
        set.Items.Add(part);
        result.ItemSetGroups.Add(set);
        sword.PossibleItemSetGroups.Add(set);
        return result;
    }

    /// <summary>Adds an option with one level. The level has an effect, and the option can have the same.</summary>
    private string AddOption(bool optionHasEffect)
    {
        const string effectId = "11111111-0000-0000-0000-0000000000a4";
        using var context = this._provider.CreateNewContext();
        var game = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), Guid.NewGuid());
        var attribute = Create<AttributeDefinition>(context, "11111111-0000-0000-0000-000000000001");
        game.Attributes.Add(attribute);
        var definition = Create<ItemOptionDefinition>(context, "11111111-0000-0000-0000-0000000000a1");
        var option = Create<IncreasableItemOption>(context, "11111111-0000-0000-0000-0000000000a2");
        var level = Create<ItemOptionOfLevel>(context, "11111111-0000-0000-0000-0000000000a3");
        level.PowerUpDefinition = Create<PowerUpDefinition>(context, effectId);
        level.PowerUpDefinition.TargetAttribute = attribute;
        level.PowerUpDefinition.Boost = Create<PowerUpDefinitionValue>(context, "11111111-0000-0000-0000-0000000000a5");
        level.PowerUpDefinition.Boost.ConstantValue.Value = 3;
        option.LevelDependentOptions.Add(level);
        definition.PossibleOptions.Add(option);
        game.ItemOptions.Add(definition);
        foreach (var (name, file) in GameTableWriter.Write(game))
        {
            var rows = JsonNode.Parse(file)!["rows"]!.AsArray();
            if (name is not ("GameConfiguration.json" or "AttributeDefinition.json") && rows.Count > 0)
            {
                this.Change(name, x => rows.ToList().ForEach(y => x["rows"]!.AsArray().Add(y!.DeepClone())));
            }
        }

        this.Change("GameConfiguration.json", x => x["rows"]![0]![this.GetColumns("GameConfiguration.json").IndexOf("ItemOptions")]!.AsArray().Add("11111111-0000-0000-0000-0000000000a1"));
        this.Change("IncreasableItemOption.json", x => x["rows"]![0]![this.GetColumns("IncreasableItemOption.json").IndexOf("PowerUpDefinition")] = optionHasEffect ? effectId : null);
        return effectId;
    }

    private GameConfiguration ReadGame(out Action later)
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = (GameConfiguration)context.CreateNewWithId(typeof(GameConfiguration), RootId);
        later = GameTableReader.Read(this._files.GetValueOrDefault).AddTo(context, configuration);
        return configuration;
    }

    private GameConfiguration ReadCompleteGame()
    {
        var result = this.ReadGame(out var later);
        later();
        return result;
    }

    private IReadOnlyList<string> GetErrors()
        => Assert.Throws<GameTableException>(() => GameTableReader.Read(this._files.GetValueOrDefault))!.Errors;

    private void Change(string file, Action<JsonNode> change)
    {
        var node = JsonNode.Parse(this._files[file])!;
        change(node);
        this._files[file] = JsonSerializer.SerializeToUtf8Bytes(node);
    }

    private List<string> GetColumns(string file) => JsonNode.Parse(this._files[file])!["columns"]!.Deserialize<List<string>>()!;

    private string GetCell(string file, string column) => JsonNode.Parse(this._files[file])!["rows"]![0]![this.GetColumns(file).IndexOf(column)]!.GetValue<string>();
}
