// <copyright file="ItemAwareAttributeSystemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Items;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Map;
using static HNMO.GameLogic.Tests.Bridge.ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the attributes of a character with its worn items.</summary>
[TestFixture]
internal class ItemAwareAttributeSystemTests
{
    private readonly TestLogger _logger = new();
    private Model.GameConfiguration _configuration = null!;
    private Model.Character _character = null!;
    private InventoryStorage _inventory = null!;
    private ItemAwareAttributeSystem _attributes = null!;

    /// <summary>Makes a character without items.</summary>
    [SetUp]
    public void SetUp()
    {
        this._configuration = new();
        this._configuration.GlobalBaseAttributeValues.Add(new Model.ConstValueAttribute(7, Stored(Stats.DefenseFinal)) { Id = Guid.NewGuid() });
        this._configuration.GlobalAttributeCombinations.Add(new Model.AttributeRelationship(Stored(Stats.DefensePvm), 2, Stored(Stats.DefenseFinal)) { Id = Guid.NewGuid() });
        var kind = new Model.CharacterClass();
        kind.BaseAttributeValues.Add(new Model.ConstValueAttribute(3, Stored(Stats.DefenseFinal)) { Id = Guid.NewGuid() });
        kind.AttributeCombinations.Add(new Model.AttributeRelationship(Stored(Stats.DefenseFinal), 1, Stored(Stats.DefenseBase)) { Id = Guid.NewGuid() });
        this._character = new Model.Character { CharacterClass = kind, Inventory = new Model.ItemStorage() };
        this._character.Attributes.Add(new Model.StatAttribute(Stored(Stats.Level), 42) { Id = Guid.NewGuid() });
        this._inventory = new(this._character.Inventory, 0);
        this.Create();
    }

    /// <summary>Releases the attributes.</summary>
    [TearDown]
    public void TearDown() => this._attributes.Dispose();

    /// <summary>The stored values, those of the class and those of all characters count, and a changed value is stored.</summary>
    [Test]
    public void OwnValues()
    {
        Assert.That((this._attributes[Stats.Level], this._attributes[Stats.DefenseFinal], this._attributes[Stats.DefensePvm]), Is.EqualTo((42f, 10f, 20f)));
        this._attributes[Stats.Level] = 43;
        Assert.That(this._character.Attributes.Single().Value, Is.EqualTo(43));
    }

    /// <summary>A stored value which is there twice counts once, so that the character can still be used.</summary>
    [Test]
    public void DoubledValue()
    {
        this._character.Attributes.Add(new Model.StatAttribute(Stored(Stats.Level), 1) { Id = Guid.NewGuid() });
        this.Create();
        Assert.That(this._attributes[Stats.Level], Is.EqualTo(42));
    }

    /// <summary>Values of the account count too, and are stored there. Those of the character go first.</summary>
    [Test]
    public void AccountValues()
    {
        var account = new Model.Account();
        account.Attributes.Add(new Model.StatAttribute(Stored(Stats.Level), 1) { Id = Guid.NewGuid() });
        account.Attributes.Add(new Model.StatAttribute(Stored(Stats.Resets), 5) { Id = Guid.NewGuid() });
        this.Create(account);
        Assert.That((this._attributes[Stats.Level], this._attributes[Stats.Resets]), Is.EqualTo((42f, 5f)));
        this._attributes[Stats.Resets] = 6;
        Assert.That(account.Attributes.Last().Value, Is.EqualTo(6));
    }

    /// <summary>A worn item counts from the time when it's put on until it's taken off, but not in the bag.</summary>
    [Test]
    public async Task WornItemAsync()
    {
        var item = Armor(50);
        await this._inventory.AddItemAsync(12, item).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
        await this._inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await this._inventory.AddItemAsync(3, item).ConfigureAwait(false);
        Assert.That((this._attributes[Stats.DefenseFinal], this._attributes[Stats.DefensePvm]), Is.EqualTo((60f, 120f)));
        await this._inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
    }

    /// <summary>Items which are worn when the character is loaded count too.</summary>
    [Test]
    public async Task LoadedItemsAsync()
    {
        await this._inventory.AddItemAsync(3, Armor(50)).ConfigureAwait(false);
        this.Create();
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(60));
    }

    /// <summary>A change of the item counts after a refresh. A broken item gives nothing.</summary>
    [Test]
    public async Task ChangedItemAsync()
    {
        var item = Armor(50);
        await this._inventory.AddItemAsync(3, item).ConfigureAwait(false);
        item.Durability = 0;
        this._attributes.Refresh(item);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
        item.Durability = 40;
        this._attributes.Refresh(item);
        this._attributes.Refresh(item);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(60));
    }

    /// <summary>What an effect adds counts each time, also through the interface.</summary>
    [Test]
    public void OtherValues()
    {
        IAttributeSystem attributes = this._attributes;
        for (var i = 0; i < 2; i++)
        {
            var element = new ConstantElement(5);
            attributes.AddElement(element, Stats.DefenseBase);
            Assert.That(attributes[Stats.DefenseFinal], Is.EqualTo(15));
            attributes.RemoveElement(element, Stats.DefenseBase);
            Assert.That(attributes[Stats.DefenseFinal], Is.EqualTo(10));
        }

        Assert.That(() => attributes.RemoveElement(new ConstantElement(1), Stats.Level), Throws.ArgumentException);
    }

    /// <summary>A set counts while it's complete.</summary>
    [Test]
    public async Task SetAsync()
    {
        var items = new[] { Item(Definition(3)), Item(Definition(4)) };
        var set = Set([.. items.Select(x => x.Definition!)], Option(ItemOptionTypes.AncientOption, Stats.DefenseBase, 5));
        foreach (var item in items)
        {
            item.ItemSetGroups.Add(set.Items.Single(x => x.ItemDefinition == item.Definition));
        }

        await this._inventory.AddItemAsync(3, items[0]).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
        await this._inventory.AddItemAsync(4, items[1]).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(15));
        items[0].Durability = 0;
        this._attributes.Refresh(items[0]);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
    }

    /// <summary>A value which can't be added is logged, and the others count.</summary>
    [Test]
    public async Task ImpossibleValueAsync()
    {
        var item = Armor(50);
        item.Definition!.BasePowerUpAttributes.Add(BaseValue(Stats.Level, 5));
        await this._inventory.AddItemAsync(3, item).ConfigureAwait(false);
        Assert.That((this._attributes[Stats.DefenseFinal], this._attributes[Stats.Level], this._logger.Errors.Count), Is.EqualTo((60f, 42f, 1)));
        await this._inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
    }

    /// <summary>After it's disposed, changes of the items don't count.</summary>
    [Test]
    public async Task DisposedAsync()
    {
        this._attributes.Dispose();
        await this._inventory.AddItemAsync(3, Armor(50)).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.Not.EqualTo(60));
    }

    /// <summary>When an item is put on and off by many at once, the values fit to what is worn at the end.</summary>
    [Test]
    public async Task AtOnceAsync()
    {
        var items = Enumerable.Range(0, 6).Select(_ => Armor(50)).ToArray();
        await Task.WhenAll(items.Select(item => Task.Run(async () =>
        {
            for (var i = 0; i < 300; i++)
            {
                if (await this._inventory.AddItemAsync(3, item).ConfigureAwait(false))
                {
                    await this._inventory.RemoveItemAsync(item).ConfigureAwait(false);
                }
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        Assert.That(this._attributes[Stats.DefenseFinal], Is.EqualTo(10));
    }

    private static Model.Item Armor(float defense, int slot = 3)
    {
        var definition = Definition(slot);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.DefenseBase, defense));
        return Item(definition);
    }

    private void Create(Model.Account? account = null)
    {
        this._attributes?.Dispose();
        var factory = new ItemPowerUpFactory(this._configuration, new ResolvedItemStatProfile(this._configuration));
        this._attributes = new(account, this._character, this._configuration, this._inventory, factory, this._logger);
    }
}
