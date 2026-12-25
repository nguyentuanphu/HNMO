// <copyright file="DeletionPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Things which players delete, against a real PostgreSQL database: what belongs to them is deleted with them, so the
/// save doesn't fail on it and no row stays behind.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class DeletionPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const byte BagSlot = 20;

    /// <summary>Removes what another test left behind.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public Task RemoveLeftoversAsync() => ExecuteAsync(
        this.DatabaseConnection,
        "DELETE FROM data.\"LetterBody\"; DELETE FROM data.\"LetterHeader\"; DELETE FROM data.\"AppearanceData\"; DELETE FROM data.\"ItemOptionLink\" WHERE \"ItemId\" IS NULL;");

    /// <summary>A deleted letter goes with its body and the appearance of its sender, whether it was read before or not.</summary>
    /// <param name="isReadBefore">If set to <c>true</c>, the player reads the letter before.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ADeletedLetterIsDeletedWithItsBodyAsync(bool isReadBefore)
    {
        var name = (await this.LoadAsync("test0").ConfigureAwait(false)).Name;
        await this.SendLetterAsync(name, "deleted").ConfigureAwait(false);
        await this.SendLetterAsync(name, "kept").ConfigureAwait(false);
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var letters = player.SelectedCharacter!.Letters;
        var letter = letters.Single(l => l.Subject == "deleted");
        if (isReadBefore)
        {
            await new LetterReadRequestAction().ReadRequestAsync(player, (ushort)letters.IndexOf(letter)).ConfigureAwait(false);
        }

        await new LetterDeleteAction().DeleteLetterAsync(player, letter).ConfigureAwait(false);

        Assert.That(letters.Select(l => l.Subject), Is.EqualTo(new[] { "kept" }));
        player.Money += 1;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the player can save");
        await this.AssertLettersAsync(1).ConfigureAwait(false);

        var remaining = letters.Single();
        await new LetterDeleteAction().DeleteLetterAsync(player, remaining).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await this.AssertLettersAsync(0).ConfigureAwait(false);
    }

    /// <summary>A deleted character goes with its letters.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ADeletedCharacterIsDeletedWithItsLettersAsync()
    {
        const string login = "test1";
        var name = (await this.LoadAsync(login).ConfigureAwait(false)).Name;
        await this.SendLetterAsync(name, "one").ConfigureAwait(false);
        await this.SendLetterAsync(name, "two").ConfigureAwait(false);
        var player = await this.LoadAccountAsync(login).ConfigureAwait(false);

        await new DeleteCharacterAction().DeleteCharacterAsync(player, name, login).ConfigureAwait(false);

        Assert.That(player.Account!.Characters.Any(c => c.Name == name), Is.False, "the character is deleted");
        Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True, "the account can be saved");
        Assert.That(await this.CountRowsAsync("Character", $"\"Name\" = '{name}'").ConfigureAwait(false), Is.Zero);
        await this.AssertLettersAsync(0).ConfigureAwait(false);
    }

    /// <summary>The option which a failed mix takes from an item is deleted, also when the first save after it fails.</summary>
    /// <param name="failResult">What happens to the item when the mix fails.</param>
    /// <param name="isFirstSaveRefused">If set to <c>true</c>, the database refuses the first save.</param>
    /// <returns>A task.</returns>
    [TestCase(MixResult.ThirdWingsDowngradedRandom, false)]
    [TestCase(MixResult.ThirdWingsDowngradedRandom, true)]
    [TestCase(MixResult.ChaosWeaponAndFirstWingsDowngradedRandom, false)]
    public async Task AFailedMixDeletesTheOptionItTakesAsync(MixResult failResult, bool isFirstSaveRefused)
    {
        var player = await this.LoadAsync("test2").ConfigureAwait(false);
        Item item;
        var tries = 0;
        do
        {
            // Whether the option gets lost is random for some items.
            Assert.That(++tries, Is.LessThan(100), "a failed mix takes the option at some time");
            item = this.CreateItemWithOption(player);
            item.Level = 9;
            Assert.That(await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

            var (result, _) = await new SimpleItemCraftingHandler(CreateFailingMix(item.Definition!, failResult)).DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(CraftingResult.Failed));
            await player.TemporaryStorage.RemoveItemAsync(item).ConfigureAwait(false);
        }
        while (item.ItemOptions.Any());

        if (isFirstSaveRefused)
        {
            await this.AssertRefusedSaveAsync(player, item).ConfigureAwait(false);
        }

        await this.AssertOptionIsDeletedAsync(player, item).ConfigureAwait(false);
    }

    /// <summary>The option which a failed upgrade with a jewel takes from an item is deleted.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedUpgradeDeletesTheOptionItTakesAsync()
    {
        var player = await this.LoadAsync("test3").ConfigureAwait(false);
        var item = this.CreateItemWithOption(player);
        Assert.That(await player.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = this.Configuration.Items.First(d => d is { Group: 14, Number: 13 }); // which jewel it is doesn't matter to the handler
        jewel.Durability = 1;
        Assert.That(await player.Inventory.AddItemAsync((byte)(BagSlot + 1), jewel).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var handler = new LifeJewelConsumeHandlerPlugIn();
        handler.Configuration = new ItemUpgradeConfiguration(ItemOptionTypes.Option, true, true, 0, ItemUpgradeConsumeHandlerPlugIn.ItemFailResult.RemoveOption);

        Assert.That(await handler.ConsumeItemAsync(player, jewel, item, FruitUsage.Undefined).ConfigureAwait(false), Is.True);

        Assert.That(item.ItemOptions, Is.Empty);
        await this.AssertOptionIsDeletedAsync(player, item).ConfigureAwait(false);
    }

    private static SimpleCraftingSettings CreateFailingMix(ItemDefinition definition, MixResult failResult)
    {
        var settings = new Persistence.EntityFramework.Model.SimpleCraftingSettings { SuccessPercent = 0 };
        var requiredItem = new Persistence.EntityFramework.Model.ItemCraftingRequiredItem
        {
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = 9,
            MaximumItemLevel = 9,
            Reference = 1,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = failResult,
        };
        requiredItem.PossibleItems.Add(definition);
        settings.RequiredItems.Add(requiredItem);
        return settings;
    }

    // The database refuses to delete the option: the rows of the item and its option stay as they were before the mix.
    private async Task AssertRefusedSaveAsync(Player player, Item item)
    {
        await ExecuteAsync(this.DatabaseConnection, """
            CREATE OR REPLACE FUNCTION data.refuse_option() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test' USING ERRCODE = '23514'; END $$;
            CREATE TRIGGER refuse_option BEFORE DELETE ON data."ItemOptionLink" FOR EACH ROW EXECUTE FUNCTION data.refuse_option();
            """).ConfigureAwait(false);
        try
        {
            Assert.That(await SaveAsync().ConfigureAwait(false), Is.False);
        }
        finally
        {
            await ExecuteAsync(this.DatabaseConnection, "DROP TRIGGER refuse_option ON data.\"ItemOptionLink\"").ConfigureAwait(false);
        }

        Assert.That(await this.CountRowsAsync("ItemOptionLink", $"\"ItemId\" = '{item.GetId()}'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.CountRowsAsync("Item", $"\"Id\" = '{item.GetId()}' AND \"Level\" = 9").ConfigureAwait(false), Is.EqualTo(1));

        async Task<bool> SaveAsync()
        {
            try
            {
                return await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException)
            {
                return false;
            }
        }
    }

    private async Task AssertOptionIsDeletedAsync(Player player, Item item)
    {
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the player can save");
        Assert.That(await this.CountRowsAsync("Item", $"\"Id\" = '{item.GetId()}' AND \"Level\" = {item.Level}").ConfigureAwait(false), Is.EqualTo(1), "the item is still there");
        Assert.That(await this.CountRowsAsync("ItemOptionLink", $"\"ItemId\" = '{item.GetId()}'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.CountRowsAsync("ItemOptionLink", "\"ItemId\" IS NULL").ConfigureAwait(false), Is.Zero, "no option without an item stays behind");
    }

    private async Task AssertLettersAsync(int expectedCount)
    {
        foreach (var table in new[] { "LetterHeader", "LetterBody", "AppearanceData" })
        {
            Assert.That(await this.CountRowsAsync(table).ConfigureAwait(false), Is.EqualTo(expectedCount), $"rows of {table}");
        }
    }

    private async Task SendLetterAsync(string receiver, string subject)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var header = context.CreateNew<LetterHeader>();
        header.LetterDate = DateTime.UtcNow;
        header.SenderName = "Sender";
        header.ReceiverName = receiver;
        header.Subject = subject;
        var body = context.CreateNew<LetterBody>();
        body.Header = header;
        body.Message = "Hello";
        body.SenderAppearance = context.CreateNew<AppearanceData>();
        body.SenderAppearance.CharacterClass = this.Configuration.CharacterClasses.First();
        Assert.That(await context.CanSaveLetterAsync(header).ConfigureAwait(false), Is.True);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }
}
