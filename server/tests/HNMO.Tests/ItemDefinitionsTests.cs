// <copyright file="ItemDefinitionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.ItemDefinitions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;

/// <summary>
/// Unit tests for <see cref="ItemDefinitionStateStore"/> and <see cref="ItemClientDataSync"/>.
/// </summary>
[TestFixture]
public class ItemDefinitionsTests
{
    private string? _statePath;

    /// <summary>Sets up an isolated temporary save file for <see cref="HNMO.GameLogic.PlugIns.HnmoStateStore"/>.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-items-state-{Guid.NewGuid():N}.json");
        ItemDefinitionStateStore.FilePath = this._statePath;
    }

    /// <summary>Cleans up temporary test state.</summary>
    [TearDown]
    public void TearDown()
    {
        ItemDefinitionStateStore.FilePath = ItemDefinitionStateStore.DefaultFilePath;
        if (this._statePath is not null && File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies glow color normalization for preset names, hex codes, and invalid values.</summary>
    [Test]
    public void NormalizesGlowColorsCorrectly()
    {
        Assert.That(ItemClientDataSync.NormalizeGlowColor(" GOLD "), Is.EqualTo("gold"));
        Assert.That(ItemClientDataSync.NormalizeGlowColor("#FF8800"), Is.EqualTo("#ff8800"));
        Assert.That(ItemClientDataSync.NormalizeGlowColor("invalid-color"), Is.EqualTo(string.Empty));
    }

    /// <summary>Verifies server <see cref="ItemDefinition"/> updates preserve existing non-target translations and sync requirements.</summary>
    [Test]
    public void AppliesAndExtractsMetadataOnItemDefinition()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var context = persistence.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        foreach (var stat in new[] { Stats.Level, Stats.TotalStrength, Stats.TotalAgility, Stats.TotalVitality, Stats.TotalEnergy, Stats.TotalLeadership })
        {
            var def = context.CreateNew<AttributeDefinition>();
            def.Id = stat.Id;
            def.Designation = stat.Designation;
            config.Attributes.Add(def);
        }

        var item = context.CreateNew<ItemDefinition>();
        item.Group = 0;
        item.Number = 0;
        item.Width = 1;
        item.Height = 2;
        item.DropLevel = 6;
        item.Name = new LocalizedString("Kris||de=KrisDe");
        config.Items.Add(item);

        var edit = new ItemClientMetadata
        {
            Group = 0,
            Number = 0,
            NameEn = "Crimson Kris",
            NameVi = "Dao Găm Đỏ",
            Width = 2,
            Height = 3,
            DropLevel = 25,
            MaximumItemLevel = 13,
            Durability = 40,
            BuyPrice = 55000,
            LevelRequirement = 120,
            StrengthRequirement = 240,
            AgilityRequirement = 180,
            GlowColor = "#ff4411",
            TooltipTextEn = "Boss forged blade",
            TooltipTextVi = "Vũ khí rèn từ Boss",
        };

        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);
        ItemDefinitionStateStore.Upsert(edit);

        Assert.That(item.Width, Is.EqualTo(2));
        Assert.That(item.Height, Is.EqualTo(3));
        Assert.That(item.DropLevel, Is.EqualTo(25));
        Assert.That(item.Name.ValueInNeutralLanguage, Is.EqualTo("Crimson Kris"));
        Assert.That(item.Name.GetTranslation(CultureInfo.GetCultureInfo("vi"), fallbackToNeutral: false), Is.EqualTo("Dao Găm Đỏ"));
        Assert.That(item.Name.GetTranslation(CultureInfo.GetCultureInfo("de"), fallbackToNeutral: false), Is.EqualTo("KrisDe"));

        var loaded = ItemDefinitionStateStore.GetAll();
        Assert.That(loaded, Has.Count.EqualTo(1));
        var preview = ItemDefinitionStateStore.FromDefinition(item, loaded[0]);
        Assert.That(preview.StrengthRequirement, Is.EqualTo(240));
        Assert.That(preview.AgilityRequirement, Is.EqualTo(180));
        Assert.That(preview.LevelRequirement, Is.EqualTo(120));
        Assert.That(preview.TooltipTextVi, Is.EqualTo("Vũ khí rèn từ Boss"));

        edit.AgilityRequirement = 0;
        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);
        Assert.That(item.Requirements.Any(r => r.Attribute?.Id == Stats.TotalAgility.Id), Is.False);
    }

    /// <summary>Verifies JSON sync writes valid EN/VI item, model glow, and GlowColors files.</summary>
    [Test]
    public void SyncsDataDirectoryForWebGame()
    {
        var tempData = Path.Combine(Path.GetTempPath(), $"hnmo-itemdata-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempData, "Items", "Models"));
        Directory.CreateDirectory(Path.Combine(tempData, "Effects"));
        try
        {
            File.WriteAllText(
                Path.Combine(tempData, "Effects", "GlowColors.json"),
                """{"formatVersion":1,"colors":{"gold":[1,0.7,0.2]}}""");
            File.WriteAllText(
                Path.Combine(tempData, "Items", "Group00_Sword.json"),
                """{"formatVersion":1,"group":0,"items":[{"number":0,"name":{"en":"Kris","de":"KrisDe"},"width":1,"height":2,"level":6}]}""");
            File.WriteAllText(
                Path.Combine(tempData, "Items", "Models", "Group00_Sword.json"),
                """{"formatVersion":1,"group":0,"models":[{"number":0,"file":"Data/Item/Sword01.bmd","textureFolders":["Item"]}]}""");

            var overrides = new List<ItemClientMetadata>
            {
                new()
                {
                    Group = 0,
                    Number = 0,
                    NameEn = "Sacred Kris",
                    NameVi = "Kris Thần",
                    Width = 2,
                    Height = 2,
                    DropLevel = 42,
                    StrengthRequirement = 300,
                    GlowColor = "#ff2288",
                    TooltipTextEn = "Admin forged",
                    TooltipTextVi = "Rèn bởi Admin",
                },
                new()
                {
                    Group = 0,
                    Number = 99,
                    NameEn = "Void Blade",
                    NameVi = "Kiếm Hư Không",
                    Width = 1,
                    Height = 4,
                    DropLevel = 80,
                    GlowColor = "gold",
                    ModelSourceGroup = 0,
                    ModelSourceNumber = 0,
                },
            };

            var written = ItemClientDataSync.ApplyOverridesToDataDirectory(tempData, overrides);
            Assert.That(written, Does.Contain("Effects/GlowColors.json"));
            Assert.That(written, Does.Contain("Items/Group00_Sword.json"));
            Assert.That(written, Does.Contain("Items/Models/Group00_Sword.json"));

            var swordRoot = JsonNode.Parse(File.ReadAllText(Path.Combine(tempData, "Items", "Group00_Sword.json")))!.AsObject();
            var items = swordRoot["items"]!.AsArray();
            Assert.That(items.Count, Is.EqualTo(2));
            Assert.That(items[0]!["name"]!["vi"]!.GetValue<string>(), Is.EqualTo("Kris Thần"));
            Assert.That(items[0]!["name"]!["de"]!.GetValue<string>(), Is.EqualTo("KrisDe"));
            Assert.That(items[0]!["tooltip"]!["vi"]!.GetValue<string>(), Is.EqualTo("Rèn bởi Admin"));

            var modelRoot = JsonNode.Parse(File.ReadAllText(Path.Combine(tempData, "Items", "Models", "Group00_Sword.json")))!.AsObject();
            var models = modelRoot["models"]!.AsArray();
            Assert.That(models.Count, Is.EqualTo(2));
            Assert.That(models[0]!["glow"]!["color"]!.GetValue<string>(), Is.EqualTo("custom_ff2288"));
            Assert.That(models[1]!["file"]!.GetValue<string>(), Is.EqualTo("Data/Item/Sword01.bmd"));
        }
        finally
        {
            if (Directory.Exists(tempData))
            {
                Directory.Delete(tempData, recursive: true);
            }
        }
    }

    /// <summary>The price which a host types is the price which the shop asks, and a higher level still costs more.</summary>
    [Test]
    public void TypedPriceIsTheShopPrice()
    {
        var (context, config, item) = CreateItem(0, 0, 40, null);
        var automatic = PriceOf(item, 0, 40);
        var automaticPlusSeven = PriceOf(item, 7, 40);

        Edit(item, config, context, automatic * 2);

        Assert.Multiple(() =>
        {
            Assert.That(PriceOf(item, 0, 40), Is.EqualTo(automatic * 2));
            Assert.That(PriceOf(item, 7, 40), Is.EqualTo(automaticPlusSeven * 2).Within(0.5).Percent);
            Assert.That(ItemDefinitionStateStore.FromDefinition(item).BuyPrice, Is.EqualTo(automatic * 2));
            Assert.That(item.Value, Is.Zero, "The value is an input of the formulas, not the price.");
        });
    }

    /// <summary>A price which wasn't touched stays with its former definition and follows the drop level.</summary>
    [Test]
    public void UntouchedPriceStaysAsItWas()
    {
        var (context, config, item) = CreateItem(0, 0, 40, null);
        var before = PriceOf(item, 0, 40);
        var edit = ItemDefinitionStateStore.FromDefinition(item);
        edit.DropLevel = 60;

        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);

        Assert.That(item.PriceDefinition, Is.Null);
        Assert.That(PriceOf(item, 0, 40), Is.GreaterThan(before));
        Assert.That(edit.HasOwnPrice, Is.False);
        Assert.That(edit.BuyPrice, Is.EqualTo(PriceOf(item, 0, 40)));
    }

    /// <summary>Only the edited item gets the price, each piece of a stack costs it, and a second change isn't nested.</summary>
    [Test]
    public void OwnPriceIsPerPieceAndNotShared()
    {
        var (context, config, item) = CreateItem(14, 1, 10, "floor(value^2 * 10 / 12) * (level + 1)");
        item.Value = 20;
        item.PriceDefinition!.QuantityScaling = ItemPriceQuantityScaling.PerPiece;
        var row = context.CreateNew<ItemLevelPrice>();
        row.Level = 2;
        row.Price = 990;
        item.PriceDefinition.PricePerLevel.Add(row);
        var other = context.CreateNew<ItemDefinition>();
        other.Group = 14;
        other.Number = 2;
        other.Value = 20;
        other.PriceDefinition = item.PriceDefinition;
        config.Items.Add(other);
        Assert.That(PriceOf(item, 0, 1), Is.EqualTo(330));

        Edit(item, config, context, 660);
        var own = item.PriceDefinition;
        Edit(item, config, context, 6600);

        Assert.Multiple(() =>
        {
            Assert.That(PriceOf(item, 0, 1), Is.EqualTo(6600));
            Assert.That(PriceOf(item, 0, 5), Is.EqualTo(33000));
            Assert.That(PriceOf(item, 2, 1), Is.EqualTo(19600).Within(1).Percent);
            Assert.That(PriceOf(other, 0, 1), Is.EqualTo(330));
            Assert.That(item.PriceDefinition, Is.SameAs(own));
            Assert.That(own!.BasePriceFormula, Is.EqualTo("floor((floor(value^2 * 10 / 12) * (level + 1)) * 6600 / 333)"));
            Assert.That(config.ItemPriceDefinitions, Has.Count.EqualTo(2));
        });
    }

    /// <summary>The page shows the points which the game asks for, not only the base value.</summary>
    [Test]
    public void NeededPointsAreThoseOfTheGame()
    {
        var (context, config, item) = CreateItem(0, 0, 40, null);
        item.ItemSlot = context.CreateNew<ItemSlotType>();
        item.ItemSlot.ItemSlots.Add(0);
        var requirement = context.CreateNew<AttributeRequirement>();
        requirement.Attribute = Stats.TotalStrengthRequirementValue;
        requirement.MinimumValue = 80;
        item.Requirements.Add(requirement);
        Assert.That(ItemDefinitionStateStore.GetNeededPoints(item, Stats.TotalStrength, 80, config), Is.EqualTo(80), "without the formulas the page shows the base value");
        var profile = context.CreateNew<ItemStatProfile>();
        profile.Name = ItemStatProfile.DefaultName;
        HNMO.Persistence.Initialization.Items.BuiltInItemStatProfiles.Fill(profile, () => context.CreateNew<ItemStatTerms>(), () => context.CreateNew<ItemRequirementFormula>(), _ => null, attribute => attribute);
        config.ItemStatProfiles.Add(profile);
        var asked = new TemporaryItem { Definition = item, Durability = 1 }.GetRequirements(config).Single().Value;

        Assert.That(ItemDefinitionStateStore.GetNeededPoints(item, Stats.TotalStrength, 80, config), Is.EqualTo(asked));
        Assert.That(asked, Is.Not.EqualTo(80), "the requirement grows with the drop level");
        Assert.That(ItemDefinitionStateStore.GetNeededPoints(item, Stats.Level, 80, config), Is.EqualTo(80));
    }

    /// <summary>Undoing the changes gives the server the values back which the item had before the first change.</summary>
    [Test]
    public void UndoRestoresTheFirstValues()
    {
        var (context, config, item) = CreateItem(0, 0, 40, null);
        var strength = context.CreateNew<AttributeRequirement>();
        strength.Attribute = Stats.TotalStrengthRequirementValue;
        strength.MinimumValue = 80;
        item.Requirements.Add(strength);
        var price = PriceOf(item, 0, 40);

        var edit = ItemDefinitionStateStore.FromDefinition(item);
        edit.Original = ItemDefinitionStateStore.FromDefinition(item);
        (edit.NameEn, edit.DropLevel, edit.Durability, edit.StrengthRequirement, edit.EnergyRequirement, edit.BuyPrice) = ("Other", 90, 200, 0, 50, price * 3);
        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);
        ItemDefinitionStateStore.Upsert(edit);

        // A second change keeps the first values.
        edit = ItemDefinitionStateStore.FromDefinition(item, ItemDefinitionStateStore.GetAll().Single());
        edit.DropLevel = 100;
        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);
        ItemDefinitionStateStore.Upsert(edit);

        ItemDefinitionStateStore.RestoreDefinition(item, ItemDefinitionStateStore.GetAll().Single().Original!, config, context);
        Assert.Multiple(() =>
        {
            Assert.That(item.Name.ValueInNeutralLanguage, Is.EqualTo("Test item"));
            Assert.That(item.DropLevel, Is.EqualTo(40));
            Assert.That(item.Durability, Is.EqualTo(40));
            Assert.That(item.Requirements.Select(r => (r.Attribute!.Id, r.MinimumValue)), Is.EqualTo(new[] { (Stats.TotalStrengthRequirementValue.Id, 80) }));
            Assert.That(PriceOf(item, 0, 40), Is.EqualTo(price));
        });
    }

    private static (IContext Context, GameConfiguration Configuration, ItemDefinition Item) CreateItem(byte group, short number, byte durability, string? formula)
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();
        var item = context.CreateNew<ItemDefinition>();
        item.Group = group;
        item.Number = number;
        item.Width = 1;
        item.Height = 1;
        item.DropLevel = 40;
        item.Durability = durability;
        item.Name = new LocalizedString("Test item");
        config.Items.Add(item);
        if (formula is not null)
        {
            item.PriceDefinition = context.CreateNew<ItemPriceDefinition>();
            item.PriceDefinition.BasePriceFormula = formula;
            config.ItemPriceDefinitions.Add(item.PriceDefinition);
        }

        return (context, config, item);
    }

    private static void Edit(ItemDefinition item, GameConfiguration config, IContext context, int price)
    {
        var edit = ItemDefinitionStateStore.FromDefinition(item);
        edit.BuyPrice = price;
        ItemDefinitionStateStore.ApplyToDefinition(item, edit, config, context);
        Assert.That(edit.HasOwnPrice, Is.True);
    }

    private static int PriceOf(ItemDefinition item, byte level, byte durability)
        => (int)new HNMO.GameLogic.ItemPriceCalculator().CalculateFinalBuyingPrice(new HNMO.GameLogic.TemporaryItem { Definition = item, Level = level, Durability = durability });
}
