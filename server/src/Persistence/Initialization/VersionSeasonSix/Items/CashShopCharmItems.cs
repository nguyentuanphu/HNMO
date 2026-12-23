// <copyright file="CashShopCharmItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix.Items;

using System.Linq.Expressions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Initializer for the figurines and charms of the cash shop, which give their bonus while they are in the bag, the
/// Talismans of Resurrection and Mobility, the Open Access Ticket to Varka Map 7 and the Goblin Gold Coin, which stands
/// for the Goblin Points of a package.
/// </summary>
/// <remarks>
/// The bonuses and sizes are the ones which the game client defines for these items.
/// Existing items aren't changed, so it can be used by an update, too.
/// The rules which block trading and selling them are applied by the <see cref="ItemRules"/>.
/// </remarks>
internal class CashShopCharmItems : InitializerBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopCharmItems"/> class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public CashShopCharmItems(IContext context, GameConfiguration gameConfiguration)
        : base(context, gameConfiguration)
    {
    }

    /// <summary>
    /// Gets the Goblin Points of the products with the Goblin Gold Coin, by their product sequence.
    /// </summary>
    internal static IReadOnlyDictionary<int, int> GoblinPointsOfProducts { get; } = new Dictionary<int, int>
    {
        { 509, 25 },
        { 511, 35 },
        { 512, 40 },
        { 514, 70 },
        { 516, 105 },
        { 517, 115 },
    };

    /// <inheritdoc />
    public override void Initialize()
    {
        this.CreateItems();
    }

    /// <summary>
    /// Creates the items which don't exist yet.
    /// </summary>
    /// <returns>The created items.</returns>
    internal IReadOnlyList<ItemDefinition> CreateItems()
    {
        return new[]
            {
                this.CreateItem(13, 69, 1, 1, () => ItemNames.TalismanOfResurrection),
                this.CreateItem(13, 70, 1, 2, () => ItemNames.TalismanOfMobility),
                this.CreateItem(13, 127, 1, 10, () => ItemNames.OpenAccessTicketToVarka7),
                this.CreateItem(13, 128, 1, 1, () => ItemNames.HawkFigurine, (Stats.CriticalDamageBonus, 10f)),
                this.CreateItem(13, 129, 1, 1, () => ItemNames.GoatFigurine, (Stats.ExcellentDamageBonus, 10f)),
                this.CreateItem(13, 130, 1, 1, () => ItemNames.OakCharm, (Stats.MaximumHealth, 50f)),
                this.CreateItem(13, 132, 2, 1, () => ItemNames.GoldenOakCharm, (Stats.MaximumHealth, 150f), (Stats.MaximumShield, 50f)),
                this.CreateItem(13, 134, 1, 1, () => ItemNames.WornHorseshoe, (Stats.ItemDropRateBonus, 0.2f)),
                this.CreateItem(14, 120, 1, 1, () => ItemNames.GoblinGoldCoin),
            }
            .OfType<ItemDefinition>()
            .ToList();
    }

    private ItemDefinition? CreateItem(byte group, short number, byte height, byte durability, Expression<Func<string>> name, params (AttributeDefinition Target, float Value)[] bonuses)
    {
        if (this.GameConfiguration.Items.Any(item => item.Group == group && item.Number == number))
        {
            return null;
        }

        var item = this.Context.CreateNew<ItemDefinition>();
        item.Group = group;
        item.Number = number;
        item.Name = LocalizedString.FromResource(name);
        item.Width = 1;
        item.Height = height;
        item.Durability = durability;
        item.SetGuid(item.Group, item.Number);
        this.GameConfiguration.Items.Add(item);

        foreach (var (target, value) in bonuses)
        {
            this.AddAttributeIfMissing(target);
            item.BasePowerUpAttributes.Add(this.CreateItemBasePowerUpDefinition(target, value, AggregateType.AddRaw));
        }

        return item;
    }

    /// <summary>
    /// Adds an attribute which was introduced after an existing database was created.
    /// </summary>
    private void AddAttributeIfMissing(AttributeDefinition attribute)
    {
        if (this.GameConfiguration.Attributes.All(a => a.Id != attribute.Id))
        {
            this.GameConfiguration.Attributes.Add(this.Context.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description));
        }
    }
}
