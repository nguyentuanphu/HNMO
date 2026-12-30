// <copyright file="FenrirCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the options of the Horn of Fenrir.</summary>
[TestFixture]
internal sealed class FenrirCraftingTests : CraftingTestBase
{
    private static readonly Model.IncreasableItemOption Option = ModelBuilder.Option(ItemOptionTypes.Option);
    private static readonly Model.IncreasableItemOption Excellent = ModelBuilder.Option(ItemOptionTypes.Excellent);
    private static readonly Model.IncreasableItemOption Black = ModelBuilder.Option(ItemOptionTypes.BlackFenrir);
    private static readonly Model.IncreasableItemOption Blue = ModelBuilder.Option(ItemOptionTypes.BlueFenrir);
    private static readonly Model.IncreasableItemOption Gold = ModelBuilder.Option(ItemOptionTypes.GoldFenrir);

    /// <summary>Weapons make a black one, armor a blue one, and excellent things a gold one.</summary>
    /// <param name="isGold">Whether it's the recipe for the gold one.</param>
    /// <param name="group">The group of the things.</param>
    /// <param name="slot">The slot of the things.</param>
    /// <param name="option">The option.</param>
    [TestCase(false, 0, 0, "black")]
    [TestCase(false, 5, 0, "black")]
    [TestCase(false, 6, 1, "blue")]
    [TestCase(false, 8, 3, "blue")]
    [TestCase(true, 0, 0, "gold")]
    [TestCase(true, 8, 3, "gold")]
    public async Task SuccessAsync(bool isGold, byte group, int slot, string option)
    {
        var material = this.Kind(group, 1, slot);
        var horn = await this.PutAllAsync(isGold, [79], [material, material]).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 79% 10000000"));
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Success 0 +0", "money 0" }));
        Assert.That(this.Left, Is.EqualTo(new[] { horn }));
        Assert.That(horn.ItemOptions.Single().ItemOption, Is.EqualTo(option switch { "black" => Black, "blue" => Blue, _ => Gold }));
    }

    /// <summary>CRAFT-FENRIR-001 and CRAFT-FENRIR-GOLD-001: a failure destroys everything.</summary>
    /// <param name="isGold">Whether it's the recipe for the gold one.</param>
    [Test]
    public async Task FailsAsync([Values] bool isGold)
    {
        await this.PutAllAsync(isGold, [80], [this.Kind(0, 1, 0)]).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Failed", "money 0" }));
        Assert.That(this.Left, Is.Empty);
    }

    /// <summary>A sum of selling prices of 10,000 is one percent.</summary>
    [Test]
    public async Task ChanceAsync()
    {
        var gear = this.Kind(0, 1, 0);
        gear.DropLevel = 70;
        await this.PutAllAsync(false, [], [gear]).ConfigureAwait(false);
        var price = this.World.ItemPrices.GetSellingPrice(this.Left[^1])!.Value;
        Assert.That(price, Is.InRange(10_000, 789_999));
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo($"preview 3 {price / 10_000}% 10000000"));
    }

    /// <summary>BUG-ACTIONS-08: a horn which already has a color option cannot gain a second color option.</summary>
    /// <param name="isGold">Whether it's the recipe for the gold one.</param>
    /// <param name="existingColor">The color already on the horn.</param>
    [TestCase(false, "black")]
    [TestCase(false, "blue")]
    [TestCase(false, "gold")]
    [TestCase(true, "black")]
    [TestCase(true, "blue")]
    [TestCase(true, "gold")]
    public async Task SecondOptionRefusedAsync(bool isGold, string existingColor)
    {
        var horn = await this.PutAllAsync(isGold, [0], [this.Kind(0, 1, 0)]).ConfigureAwait(false);
        var existing = existingColor switch { "black" => Black, "blue" => Blue, _ => Gold };
        horn.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = existing });
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "mix IncorrectMixItems" }));
        Assert.That(horn.ItemOptions.Select(x => x.ItemOption), Is.EqualTo(new[] { existing }));
        Assert.That(this.Player.Money, Is.EqualTo(10_000_000));
    }

    /// <summary>What isn't good enough.</summary>
    /// <param name="isGold">Whether it's the recipe for the gold one.</param>
    /// <param name="reason">What is wrong.</param>
    /// <param name="result">The result.</param>
    [TestCase(false, "level", "mix IncorrectMixItems")]
    [TestCase(false, "option", "mix IncorrectMixItems")]
    [TestCase(false, "mixed", "mix IncorrectMixItems")]
    [TestCase(false, "ammunition", "mix IncorrectMixItems")]
    [TestCase(false, "ring", "mix IncorrectMixItems")]
    [TestCase(false, "talisman", "mix IncorrectMixItems")]
    [TestCase(false, "not wearable", "mix IncorrectMixItems")]
    [TestCase(false, "nothing", "mix LackingMixItems")]
    [TestCase(false, "four", "mix LackingMixItems")]
    [TestCase(false, "two horns", "mix TooManyItems")]
    [TestCase(false, "no option", "mix IncorrectMixItems")]
    [TestCase(true, "level", "mix IncorrectMixItems")]
    [TestCase(true, "option", "mix IncorrectMixItems")]
    [TestCase(true, "excellent", "mix IncorrectMixItems")]
    [TestCase(true, "no option", "mix IncorrectMixItems")]
    public async Task RefusedAsync(bool isGold, string reason, string result)
    {
        var gear = this.Kind(0, 1, 0);
        gear.IsAmmunition = reason == "ammunition";
        var horn = await this.PutAllAsync(isGold, [], reason == "nothing" ? [] : [gear]).ConfigureAwait(false);
        var items = this.Left;
        switch (reason)
        {
            case "level":
                items[^1].Level--;
                break;
            case "option":
                items[^1].ItemOptions.Remove(items[^1].ItemOptions.First());
                break;
            case "excellent":
                items[^1].ItemOptions.Remove(items[^1].ItemOptions.Last());
                break;
            case "mixed":
                await this.PutAsync(20, this.Kind(8, 1, 3), 4, 255, (Option, 1)).ConfigureAwait(false);
                break;
            case "ring":
                await this.PutAsync(20, this.Kind(13, 8, 10), 4, 255, (Option, 1)).ConfigureAwait(false);
                break;
            case "talisman":
                await this.PutAsync(20, this.Kind(14, 53)).ConfigureAwait(false);
                break;
            case "not wearable":
                await this.PutAsync(20, this.Kind(0, 5), 4, 1, (Option, 1)).ConfigureAwait(false);
                break;
            case "four":
                items[2].Durability = 2;
                break;
            case "six":
                items[2].Durability = 4;
                break;
            case "two horns":
                await this.PutAsync(20, horn.Definition!).ConfigureAwait(false);
                break;
            case "no option":
                horn.Definition!.PossibleItemOptions.Clear();
                break;
        }

        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { result }));
        Assert.That(this.Player.Money, Is.EqualTo(10_000_000));
    }

    /// <summary>Fenrir upgrade consumes exactly 1 Chaos and 5 Life from larger stacks and leaves leftover pieces.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LargerStacksConsumeOnlyRequiredPiecesAsync()
    {
        var material = this.Kind(0, 1, 0);
        var horn = await this.PutAllAsync(false, [79], [material, material]).ConfigureAwait(false);
        this.Left[1].Durability = 5; // 5 Chaos -> consume 1, leave 4
        this.Left[2].Durability = 4; // 4 + 1 + 1 = 6 Life -> consume 5, leave 1

        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 0 +0"));
        Assert.Multiple(() =>
        {
            Assert.That(this.Left, Contains.Item(horn));
            Assert.That(this.Left.Single(x => x.Definition?.Group == 12 && x.Definition?.Number == 15).Durability, Is.EqualTo(4));
            Assert.That(this.Left.Single(x => x.Definition?.Group == 14 && x.Definition?.Number == 16).Durability, Is.EqualTo(1));
        });
    }

    private async Task<Model.Item> PutAllAsync(bool isGold, double[] script, Model.ItemDefinition[] material)
    {
        if (isGold)
        {
            this.Use<FenrirUpgradeCraftingGold>(false);
        }
        else
        {
            this.Use<FenrirUpgradeCrafting>(false);
        }

        await this.OpenAsync(script).ConfigureAwait(false);
        this.Money = 10_000_000;
        var kind = this.Kind(13, 37, 8);
        kind.PossibleItemOptions.Add(ModelBuilder.Options(Black, Blue, Gold));
        var life = this.Kind(14, 16);
        var result = await this.PutAsync(0, kind, durability: 255).ConfigureAwait(false);
        await this.PutAsync(1, this.Kind(12, 15)).ConfigureAwait(false);
        await this.PutAsync(2, life, durability: 3).ConfigureAwait(false);
        await this.PutAsync(3, life, durability: 1).ConfigureAwait(false);
        await this.PutAsync(4, life, durability: 1).ConfigureAwait(false);
        for (byte i = 0; i < material.Length; i++)
        {
            material[i].DropLevel = material[i].DropLevel == 30 ? (byte)200 : material[i].DropLevel;
            await this.PutAsync((byte)(5 + i), material[i], (byte)(isGold ? 11 : 4), 255, isGold ? [(Option, 1), (Excellent, 0)] : [(Option, 1)]).ConfigureAwait(false);
        }

        return result;
    }
}
