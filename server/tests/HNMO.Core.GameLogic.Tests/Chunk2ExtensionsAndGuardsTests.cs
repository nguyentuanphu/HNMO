// <copyright file="Chunk2ExtensionsAndGuardsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for bag-consumed extension items and <c>IsActive == false</c> guards across NPC shop, mining, and reward helper.</summary>
[TestFixture]
internal sealed class Chunk2ExtensionsAndGuardsTests : ActionTestBase
{
    /// <summary>Magic Backpack (14:162) consumes 1 piece per use up to the maximum and preserves the item when maxed out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MagicBackpackConsumesFromBagAndRespectsMaxExtensionsAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, InventoryExtensionConsumeHandlerPlugIn>();
        var def = this.Kind();
        (def.Group, def.Number, def.Width, def.Height, def.Durability, def.IsActive) = (14, 162, 1, 1, 10, true);

        var item = await this.AddAsync(12, def, 2).ConfigureAwait(false);
        this.Player.SelectedCharacter!.InventoryExtensions = 3;
        var consume = new ItemConsumeAction();

        await consume.HandleConsumeRequestAsync(this.Player, 12, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter.InventoryExtensions, Is.EqualTo(4));
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(item));
            Assert.That(item.Durability, Is.EqualTo(1));
        });

        await consume.HandleConsumeRequestAsync(this.Player, 12, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter.InventoryExtensions, Is.EqualTo(4));
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(item));
            Assert.That(item.Durability, Is.EqualTo(1));
        });
    }

    /// <summary>Vault Expansion Certificate (14:163) unlocks the extended vault once and preserves the item if already unlocked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultExpansionCertificateConsumesFromBagAndPreservesWhenAlreadyExtendedAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, VaultExtensionConsumeHandlerPlugIn>();
        var def = this.Kind();
        (def.Group, def.Number, def.Width, def.Height, def.Durability, def.IsActive) = (14, 163, 1, 1, 1, true);

        var first = await this.AddAsync(12, def, 1).ConfigureAwait(false);
        var second = await this.AddAsync(13, def, 1).ConfigureAwait(false);
        var consume = new ItemConsumeAction();

        Assert.That(this.Player.Account!.IsVaultExtended, Is.False);
        await consume.HandleConsumeRequestAsync(this.Player, first.ItemSlot, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Account.IsVaultExtended, Is.True);
            Assert.That(this.Player.Inventory!.GetItem(12), Is.Null);
            Assert.That(this.Player.Inventory.GetItem(13), Is.SameAs(second));
        });

        await consume.HandleConsumeRequestAsync(this.Player, second.ItemSlot, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(13), Is.SameAs(second));
    }

    /// <summary>Deactivated items (<c>IsActive == false</c>) are refused by <see cref="BuyNpcItemAction"/> and excluded from mining rewards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeactivatedItemsAreExcludedFromNpcShopAndMiningAsync()
    {
        var inactiveDef = this.Kind();
        (inactiveDef.Group, inactiveDef.Number, inactiveDef.Width, inactiveDef.Height, inactiveDef.Durability, inactiveDef.IsActive) = (14, 210, 1, 1, 1, false);
        this.World.Configuration.Items.Add(inactiveDef);

        // NPC shop refuses deactivated offer.
        var store = new Model.ItemStorage();
        var offer = new Model.Item { Id = Guid.NewGuid(), Definition = inactiveDef, ItemSlot = 0, Durability = 1 };
        store.Items.Add(offer);
        var merchantDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.Merchant, Number = 251, Designation = "Smith", MerchantStore = store };
        var merchant = new NonPlayerCharacter(new Model.MonsterSpawnArea(), merchantDef, this.World.FirstMap) { Position = new Point(101, 100) };
        await new TalkNpcAction().TalkToNpcAsync(this.Player, merchant).ConfigureAwait(false);
        this.Player.TryAddMoney(100_000);
        var moneyBefore = this.Player.Money;
        await new BuyNpcItemAction().BuyItemAsync(this.Player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
            Assert.That(this.Player.Inventory!.GetItem(12), Is.Null);
        });

        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);

        // Mining excludes deactivated item rewards cleanly instead of reporting inventory full.
        var qol = new QolPlugIn
        {
            Configuration = new QolConfiguration
            {
                Enabled = true,
                MiningEnabled = true,
                MiningRequiredItemGroup = -1,
                MiningAllowedMapNumbers = [this.Player.CurrentMap!.Definition.Number],
                MiningRewards = [new QolMiningRewardConfig { ItemGroup = 14, ItemNumber = 210, Weight = 100 }],
            },
        };
        var (mineOk, mineMessage) = await qol.TryMineAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(mineOk, Is.False);
            Assert.That(mineMessage, Does.Contain("No mining rewards"));
        });
    }
}
