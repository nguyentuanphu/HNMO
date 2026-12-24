// <copyright file="BaseEventTicketCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Base class for a crafting of Event Tickets.
/// </summary>
public abstract class BaseEventTicketCrafting : BaseItemCraftingHandler
{
    private readonly string _requiredEventItemName1;

    private readonly string _requiredEventItemName2;

    private readonly string _resultItemName;

    /// <summary>
    /// Initializes a new instance of the <see cref="BaseEventTicketCrafting" /> class.
    /// </summary>
    /// <param name="resultItemName">Name of the result item.</param>
    /// <param name="requiredEventItemName1">The name of the first required item.</param>
    /// <param name="requiredEventItemName2">The name of the second required item.</param>
    protected BaseEventTicketCrafting(string resultItemName, string requiredEventItemName1, string requiredEventItemName2)
    {
        this._resultItemName = resultItemName;
        this._requiredEventItemName1 = requiredEventItemName1;
        this._requiredEventItemName2 = requiredEventItemName2;
    }

    /// <summary>
    /// Gets the <see cref="CraftingResult"/> for a incorrect mix items result.
    /// </summary>
    protected virtual CraftingResult IncorrectMixItemsResult => CraftingResult.IncorrectMixItems;

    /// <summary>
    /// Gets the maximum success rate, which also limits the additional success rate of a defended crywolf fortress.
    /// </summary>
    protected virtual byte MaximumSuccessRate => 100;

    /// <summary>
    /// Gets the event for which the ticket is.
    /// </summary>
    protected abstract MiniGameType EventType { get; }

    /// <summary>
    /// Determines whether the item definitions are in the state this crafting expects. A crafting which finds its items by
    /// name must not run on data which is waiting for an update (it would make the wrong item).
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <returns><c>true</c> if the crafting may run.</returns>
    protected virtual bool IsConfigurationReady(GameConfiguration configuration) => true;

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> itemLinks, out byte successRate)
    {
        successRate = 0;
        itemLinks = new List<CraftingRequiredItemLink>(3);
        if (!this.IsConfigurationReady(player.GameContext.Configuration))
        {
            return this.IncorrectMixItemsResult;
        }

        var resultDefinition = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Name.ValueInNeutralLanguage == this._resultItemName);
        if (resultDefinition is not { IsActive: true })
        {
            return this.IncorrectMixItemsResult;
        }

        var item1 = player.TemporaryStorage!.Items.FirstOrDefault(item => item.Definition?.Name.ValueInNeutralLanguage == this._requiredEventItemName1);
        var item2 = player.TemporaryStorage.Items.FirstOrDefault(item => item.Definition?.Name.ValueInNeutralLanguage == this._requiredEventItemName2);
        var chaos = player.TemporaryStorage.Items.FirstOrDefault(item => item.Definition?.Name.ValueInNeutralLanguage == "Jewel of Chaos");
        if (item1 is null || item2 is null || item1.Level != item2.Level || chaos is null)
        {
            return this.IncorrectMixItemsResult;
        }

        if (!ClassicRules.IsMiniGameAllowed(this.EventType, item1.Level))
        {
            // No gate would take the ticket.
            return this.IncorrectMixItemsResult;
        }

        Item[] mixItems = [item1, item2, chaos];
        if (player.TemporaryStorage.Items.Any(item => !mixItems.Any(mixItem => ReferenceEquals(mixItem, item))))
        {
            // Other items have no part in this mix.
            return this.IncorrectMixItemsResult;
        }

        if (mixItems.Any(item => item.IsStackable() && item.Durability > 1))
        {
            // The mix takes exactly one piece of each item, and it uses up the whole stack.
            return CraftingResult.TooManyItems;
        }

        itemLinks.Add(new CraftingRequiredItemLink(
            item1.GetAsEnumerable(),
            new TransientItemCraftingRequiredItem
            {
                PossibleItems = { item1.Definition! },
                MaximumAmount = 1,
                MinimumAmount = 1,
            }));
        itemLinks.Add(new CraftingRequiredItemLink(
            item2.GetAsEnumerable(),
            new TransientItemCraftingRequiredItem
            {
                PossibleItems = { item2.Definition! },
                MaximumAmount = 1,
                MinimumAmount = 1,
            }));
        itemLinks.Add(new CraftingRequiredItemLink(
            chaos.GetAsEnumerable(),
            new TransientItemCraftingRequiredItem
            {
                PossibleItems = { chaos.Definition! },
                MaximumAmount = 1,
                MinimumAmount = 1,
            }));

        var crywolfBenefit = CrywolfPlugIn.GetContext(player.GameContext)?.ChaosRateBenefit ?? 0;
        successRate = (byte)Math.Min(this.GetSuccessRate(item1.Level) + crywolfBenefit, this.MaximumSuccessRate);
        return default;
    }

    /// <inheritdoc />
    protected sealed override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems)
    {
        return this.GetPrice(this.GetEventLevel(requiredItems));
    }

    /// <summary>
    /// Gets the price of the crafting for the specified event level.
    /// </summary>
    /// <param name="eventLevel">The event level.</param>
    /// <returns>The price of the crafting for the specified event level.</returns>
    protected abstract int GetPrice(int eventLevel);

    /// <summary>
    /// Gets the success rate of the crafting for the specified event level.
    /// </summary>
    /// <param name="eventLevel">The event level.</param>
    /// <returns>The success rate of the crafting for the specified event level.</returns>
    protected abstract byte GetSuccessRate(int eventLevel);

    /// <inheritdoc />
    protected override async ValueTask<List<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketIndex, byte successRate)
    {
        var resultDefinition = player.GameContext.Configuration.Items.FirstOrDefault(i => i.IsActive && i.Name.ValueInNeutralLanguage == this._resultItemName);
        if (resultDefinition is null)
        {
            return [];
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = resultDefinition;
        item.Level = this.GetEventLevel(requiredItems);
        item.Durability = 1;
        if (player.TemporaryStorage is { } temporaryStorage)
        {
            await temporaryStorage!.AddItemAsync(item).ConfigureAwait(false);
        }

        return new List<Item> { item };
    }

    private byte GetEventLevel(IList<CraftingRequiredItemLink> requiredItems)
    {
        var item = requiredItems.First(ri => ri.Items.Any(i => i.Definition?.Name.ValueInNeutralLanguage == this._requiredEventItemName1));
        return item.Items.First().Level;
    }
}