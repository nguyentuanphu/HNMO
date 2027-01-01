// <copyright file="CashShopBoughtProduct.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Text.Json;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The content of a bought product, which is saved with its storage item. So the player gets what was bought,
/// even if the server owner changes, moves or deletes the product before the player uses it.
/// </summary>
/// <remarks>
/// It's saved in <see cref="CashShopStorageItem.GiftMessage"/> together with the message of the sender, so the
/// database doesn't need another column. A player can type any text as message. That's why the message is always
/// put inside of this data, and the data is only accepted if it names the storage item it was made for.
/// </remarks>
/// <param name="Kind">The versioned kind of the data.</param>
/// <param name="StorageItemId">The identifier of the storage item for which it was made.</param>
/// <param name="ItemGroup">The group of the item.</param>
/// <param name="ItemNumber">The number of the item.</param>
/// <param name="ItemLevel">The level of the item.</param>
/// <param name="Quantity">The number of items, or the durability of a stackable item.</param>
/// <param name="Duration">The duration for which the item is usable.</param>
/// <param name="Price">The price of the product.</param>
/// <param name="Message">The message of the sender, if it's a gift.</param>
public sealed record CashShopBoughtProduct(string Kind, Guid StorageItemId, byte ItemGroup, short ItemNumber, byte ItemLevel, int Quantity, TimeSpan Duration, int Price, string? Message)
{
    private const string CurrentKind = "cash-shop-bought-product-v1";
    private const string ContentStart = $"{{\"{nameof(Kind)}\":\"{CurrentKind}\"";

    /// <summary>
    /// Saves the content of the product with the storage item. A message which is already set is kept.
    /// </summary>
    /// <param name="storageItem">The storage item. It must have its identifier already.</param>
    /// <param name="product">The product.</param>
    public static void Attach(CashShopStorageItem storageItem, CashShopProduct product)
    {
        if (product.ItemDefinition is not { } definition)
        {
            return;
        }

        storageItem.GiftMessage = JsonSerializer.Serialize(new CashShopBoughtProduct(
            CurrentKind,
            storageItem.Id,
            definition.Group,
            definition.Number,
            product.ItemLevel,
            product.Quantity,
            product.Duration,
            product.Price,
            storageItem.GiftMessage));
    }

    /// <summary>
    /// Reads the content which was saved with the storage item.
    /// </summary>
    /// <param name="storageItem">The storage item.</param>
    /// <returns>The content; <c>null</c>, if the item was bought before contents were saved.</returns>
    public static CashShopBoughtProduct? Read(CashShopStorageItem storageItem)
    {
        if (storageItem.GiftMessage is not { } text || !text.StartsWith('{'))
        {
            return null;
        }

        try
        {
            var content = JsonSerializer.Deserialize<CashShopBoughtProduct>(text);
            return content?.Kind == CurrentKind && content.StorageItemId == storageItem.Id ? content : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the message which the sender of a gift wrote. A saved content which can't be read (anymore) is no message, so
    /// it isn't shown to the player.
    /// </summary>
    /// <param name="storageItem">The storage item.</param>
    /// <returns>The message, or an empty text.</returns>
    public static string GetGiftMessage(CashShopStorageItem storageItem)
    {
        var message = Read(storageItem) is { } content ? content.Message : storageItem.GiftMessage;
        return message is null || IsOwnContent(storageItem, message) ? string.Empty : message;
    }

    /// <summary>
    /// Gets the product which the storage item delivers: the bought one, or the one of the current catalog if
    /// the item was bought before contents were saved.
    /// </summary>
    /// <param name="storageItem">The storage item.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The product; <c>null</c>, if it or its item doesn't exist.</returns>
    public static CashShopProduct? GetProduct(CashShopStorageItem storageItem, GameConfiguration gameConfiguration)
    {
        var current = FindInCatalog(storageItem, gameConfiguration.CashShopConfiguration);
        if (Read(storageItem) is not { } content)
        {
            return current;
        }

        var definition = gameConfiguration.Items.FirstOrDefault(content.IsItem)
                         ?? (current?.ItemDefinition is { } currentItem && content.IsItem(currentItem) ? currentItem : null);
        return definition is null
            ? null
            : new CashShopProduct
            {
                ProductSequence = storageItem.ProductSequence,
                PriceSequence = storageItem.PriceSequence,
                Price = content.Price,
                ItemDefinition = definition,
                ItemLevel = content.ItemLevel,
                Quantity = content.Quantity,
                Duration = content.Duration,
            };
    }

    /// <summary>
    /// Finds the product of a storage item in the current catalog by its sequence numbers.
    /// </summary>
    /// <param name="storageItem">The storage item.</param>
    /// <param name="configuration">The current catalog.</param>
    /// <returns>The product, if it exists.</returns>
    internal static CashShopProduct? FindInCatalog(CashShopStorageItem storageItem, CashShopConfiguration? configuration)
    {
        return configuration?.Packages
            .SelectMany(package => package.Products)
            .FirstOrDefault(p => p.PriceSequence == storageItem.PriceSequence && p.ProductSequence == storageItem.ProductSequence);
    }

    /// <summary>
    /// Whether a text is a content which <see cref="Attach"/> wrote for this storage item. A player can't type one, because
    /// the identifier is created with the purchase, so a message which only looks like a content is still a message. It's
    /// also asked for the message inside of a content, because <see cref="CashShopWaitingPurchases"/> puts a text which it
    /// can't read there.
    /// </summary>
    private static bool IsOwnContent(CashShopStorageItem storageItem, string text)
    {
        var start = $"{ContentStart},\"{nameof(StorageItemId)}\":\"{storageItem.Id}\"";
        return text.StartsWith(start, StringComparison.Ordinal)
               || (text.StartsWith(ContentStart, StringComparison.Ordinal) && start.StartsWith(text, StringComparison.Ordinal));
    }

    private bool IsItem(ItemDefinition definition) => definition.Group == this.ItemGroup && definition.Number == this.ItemNumber;
}
