// <copyright file="ItemAwareAttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Attributes;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>
/// The attributes of a character: its stored values, those of its class, and what its worn items add.
/// </summary>
/// <remarks>
/// It follows the items which are put on and taken off. Whoever changes the level, the durability, the options or the set of a worn
/// item has to call <see cref="Refresh"/>, because an item doesn't tell of its changes. Unconfirmed: the values of the account
/// count too, and of a value which is stored twice only the first one counts, with those of the character before.
/// </remarks>
public sealed class ItemAwareAttributeSystem : AttributeSystem, IAttributeSystem, IDisposable
{
    private readonly Lock _refreshLock = new();
    private readonly Dictionary<Item, IReadOnlyList<ItemPowerUp>> _powerUps = new(ReferenceEqualityComparer.Instance);
    private readonly IInventoryStorage _inventory;
    private readonly IItemPowerUpFactory _factory;
    private readonly ILogger _logger;
    private IReadOnlyList<ItemPowerUp> _setPowerUps = [];
    private bool _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="ItemAwareAttributeSystem"/> class.</summary>
    /// <param name="account">The account, if it has own values.</param>
    /// <param name="character">The character.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="inventory">The inventory with the worn items.</param>
    /// <param name="factory">Calculates what the items add.</param>
    /// <param name="logger">The logger.</param>
    public ItemAwareAttributeSystem(Account? account, Character character, GameConfiguration configuration, IInventoryStorage inventory, IItemPowerUpFactory factory, ILogger logger)
        : base(
            character.Attributes.Concat(account?.Attributes ?? []).DistinctBy(x => x.Definition),
            (character.CharacterClass?.BaseAttributeValues ?? []).Concat(configuration.GlobalBaseAttributeValues),
            (character.CharacterClass?.AttributeCombinations ?? []).Concat(configuration.GlobalAttributeCombinations))
    {
        this._inventory = inventory;
        this._factory = factory;
        this._logger = logger;
        inventory.EquippedItemsChanged += this.OnEquippedItemsChanged;
        foreach (var item in inventory.EquippedItems)
        {
            this.Refresh(item);
        }
    }

    /// <summary>Calculates again what an item adds, and what the sets of the worn items add.</summary>
    /// <param name="item">The item, whether it's still worn or not.</param>
    public void Refresh(Item item)
    {
        lock (this._refreshLock)
        {
            if (this._isDisposed)
            {
                return;
            }

            // What is worn now counts, because the notice of an older change can come later than the one of a newer change.
            var wornItems = this._inventory.EquippedItems;
            this._powerUps.Remove(item, out var old);
            if (wornItems.Contains(item, ReferenceEqualityComparer.Instance))
            {
                this._powerUps[item] = this.Add(() => this._factory.GetPowerUps(item, this));
            }

            var oldSets = this._setPowerUps;
            this._setPowerUps = this.Add(() => this._factory.GetSetPowerUps(wornItems, this));

            // The new values come before the old ones go, so that for example the maximum health doesn't drop in between.
            this.Remove([.. old ?? [], .. oldSets]);
        }
    }

    /// <inheritdoc cref="IAttributeSystem.RemoveElement" />
    /// <remarks>
    /// An attribute which has no value left stays. If it went, the values which are calculated from it would never see
    /// what is added later, for example when an item is taken off and put on again.
    /// Unconfirmed: the spec of the attribute system lets it go.
    /// </remarks>
    public new void RemoveElement(IElement element, AttributeDefinition targetAttribute)
    {
        if (this.GetComposableAttribute(targetAttribute) is { } attribute)
        {
            attribute.RemoveElement(element);
        }
        else
        {
            base.RemoveElement(element, targetAttribute);
        }
    }

    /// <inheritdoc />
    void IAttributeSystem.RemoveElement(IElement element, AttributeDefinition targetAttribute) => this.RemoveElement(element, targetAttribute);

    /// <inheritdoc />
    void IDisposable.Dispose() => this.Dispose();

    /// <inheritdoc cref="IDisposable.Dispose" />
    public new void Dispose()
    {
        this._inventory.EquippedItemsChanged -= this.OnEquippedItemsChanged;
        lock (this._refreshLock)
        {
            this._isDisposed = true;
            this.Remove([.. this._powerUps.Values.SelectMany(x => x), .. this._setPowerUps]);
            this._powerUps.Clear();
            this._setPowerUps = [];
        }

        base.Dispose();
    }

    private void OnEquippedItemsChanged(object? sender, EquippedItemsChangedEventArgs e) => this.Refresh(e.Item);

    private IReadOnlyList<ItemPowerUp> Add(Func<IReadOnlyList<ItemPowerUp>> calculate)
    {
        var result = new List<ItemPowerUp>();
        try
        {
            foreach (var powerUp in calculate())
            {
                if (this.TryAdd(powerUp))
                {
                    result.Add(powerUp);
                }
            }
        }
#pragma warning disable CA1031 // A mistake in the configuration of an item must not lock out its owner.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger.LogError(ex, "What the worn items add couldn't be calculated.");
        }

        return result;
    }

    private bool TryAdd(ItemPowerUp powerUp)
    {
        try
        {
            this.AddElement(powerUp.Element, powerUp.Target);
            return true;
        }
        catch (ArgumentException ex)
        {
            this._logger.LogError(ex, "An item can't change the attribute {Attribute}.", powerUp.Target);
            (powerUp.Element as IDisposable)?.Dispose();
            return false;
        }
    }

    private void Remove(IEnumerable<ItemPowerUp> powerUps)
    {
        foreach (var (target, element) in powerUps)
        {
            this.RemoveElement(element, target);
            (element as IDisposable)?.Dispose();
        }
    }
}
