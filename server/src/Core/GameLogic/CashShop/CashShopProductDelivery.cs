// <copyright file="CashShopProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;

/// <summary>A product on its way from the storage of the shop to a character.</summary>
/// <param name="player">The player.</param>
/// <param name="product">The product.</param>
/// <remarks>Unconfirmed: the members.</remarks>
public sealed class CashShopProductDelivery(Player player, CashShopProduct product)
{
    /// <summary>Gets the player.</summary>
    public Player Player { get; } = player;

    /// <summary>Gets the product.</summary>
    public CashShopProduct Product { get; } = product;

    /// <summary>Gets the result; <c>null</c> as long as nobody has delivered or refused the product.</summary>
    public CashShopUseResult? Result { get; private set; }

    /// <summary>Gets what takes the delivery back, if it can't be saved.</summary>
    internal Func<ValueTask>? TakeBack { get; private set; }

    /// <summary>Gets what follows when the delivery is saved.</summary>
    internal Func<ValueTask>? Finish { get; private set; }

    /// <summary>Determines whether the product is a certain kind of item, and nobody has cared for it yet.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><c>true</c> if it is.</returns>
    public bool IsWaitingFor(ItemIdentifier kind)
        => this.Result is null && this.Product.ItemDefinition is { } item && new ItemIdentifier(item.Group, item.Number) == kind;

    /// <summary>Refuses the delivery. The product stays in the storage.</summary>
    /// <param name="reason">The reason.</param>
    public void Refuse(CashShopUseResult reason) => this.Result = reason;

    /// <summary>Notes that the player has got the product.</summary>
    /// <param name="takeBack">Takes it back, if it can't be saved.</param>
    /// <param name="finish">What follows when it's saved.</param>
    public void Complete(Func<ValueTask> takeBack, Func<ValueTask> finish)
        => (this.Result, this.TakeBack, this.Finish) = (CashShopUseResult.Success, takeBack, finish);
}
