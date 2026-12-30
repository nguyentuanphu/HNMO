// <copyright file="CashShopBoughtProduct.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Immutable snapshot of a purchased cash-shop product captured at buy time so later catalog edits or removals do not alter waiting purchases.</summary>
/// <param name="ProductSequence">The product sequence number.</param>
/// <param name="PriceSequence">The price option sequence number.</param>
/// <param name="ItemDefinition">The item definition captured at purchase time.</param>
/// <param name="ItemLevel">The item level captured at purchase time.</param>
/// <param name="Quantity">The quantity captured at purchase time.</param>
/// <param name="Duration">The duration captured at purchase time.</param>
public sealed record CashShopBoughtProduct(
    int ProductSequence,
    int PriceSequence,
    ItemDefinition? ItemDefinition,
    byte ItemLevel,
    int Quantity,
    TimeSpan Duration)
{
    /// <summary>Required exact ordinal <c>Kind</c> marker for verified legacy 1.0.9 bought-product snapshots.</summary>
    public const string LegacyGiftSnapshotKind = "cash-shop-bought-product-v1";

    private static readonly ConcurrentDictionary<Guid, CashShopBoughtProduct> Snapshots = new();

    /// <summary>Determines whether <paramref name="storageItem"/> has persisted snapshot columns populated.</summary>
    /// <param name="storageItem">The storage item row.</param>
    /// <returns><c>true</c> if all snapshot fields are populated; otherwise, <c>false</c>.</returns>
    public static bool HasSnapshot(CashShopStorageItem storageItem)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        return storageItem.ItemGroup is not null
            && storageItem.ItemNumber is not null
            && storageItem.ItemLevel is not null
            && storageItem.Quantity is not null
            && storageItem.Duration is not null;
    }

    /// <summary>Writes the purchased product snapshot fields directly onto <paramref name="storageItem"/> for durable database persistence.</summary>
    /// <param name="storageItem">The owning storage item entity.</param>
    /// <param name="product">The catalog product at purchase time.</param>
    /// <returns>The captured snapshot.</returns>
    public static CashShopBoughtProduct CaptureTo(CashShopStorageItem storageItem, CashShopProduct product)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        ArgumentNullException.ThrowIfNull(product);
        if (product.ItemDefinition is { } definition)
        {
            storageItem.ItemGroup = definition.Group;
            storageItem.ItemNumber = definition.Number;
            storageItem.ItemLevel = product.ItemLevel;
            storageItem.Quantity = product.Quantity;
            storageItem.Duration = product.Duration;
        }

        return new CashShopBoughtProduct(
            product.ProductSequence,
            product.PriceSequence,
            product.ItemDefinition,
            product.ItemLevel,
            product.Quantity,
            product.Duration);
    }

    /// <summary>Attempts to reconstruct an immutable product snapshot from persisted columns on <paramref name="storageItem"/>.</summary>
    /// <param name="storageItem">The storage item entity loaded from persistence.</param>
    /// <param name="configuration">The active game configuration used to resolve the item definition by group and number.</param>
    /// <param name="snapshot">The reconstructed snapshot, if complete and resolvable.</param>
    /// <returns><c>true</c> if reconstructed; otherwise, <c>false</c>.</returns>
    public static bool TryReadFrom(CashShopStorageItem storageItem, GameConfiguration? configuration, out CashShopBoughtProduct? snapshot)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        snapshot = null;
        if (!HasSnapshot(storageItem))
        {
            return false;
        }

        var group = storageItem.ItemGroup!.Value;
        var number = storageItem.ItemNumber!.Value;
        var definition = configuration?.Items.FirstOrDefault(x => x.Group == group && x.Number == number);
        if (definition is null)
        {
            return false;
        }

        snapshot = new CashShopBoughtProduct(
            storageItem.ProductSequence,
            storageItem.PriceSequence,
            definition,
            storageItem.ItemLevel!.Value,
            storageItem.Quantity!.Value,
            storageItem.Duration!.Value);
        return true;
    }

    /// <summary>Attempts to parse a legacy 1.0.9 JSON snapshot payload embedded in <see cref="CashShopStorageItem.GiftMessage"/>.</summary>
    /// <param name="storageItem">The storage item loaded from persistence.</param>
    /// <param name="configuration">The active game configuration used to resolve the item definition by group and number.</param>
    /// <param name="snapshot">The reconstructed snapshot when valid and resolvable.</param>
    /// <param name="hasLegacySnapshot"><c>true</c> when <c>GiftMessage</c> contains a machine JSON snapshot object (even if its item definition is missing).</param>
    /// <returns><c>true</c> if a usable snapshot was reconstructed; otherwise, <c>false</c>.</returns>
    public static bool TryReadLegacyGiftMessage(
        CashShopStorageItem storageItem,
        GameConfiguration? configuration,
        out CashShopBoughtProduct? snapshot,
        out bool hasLegacySnapshot)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        snapshot = null;
        hasLegacySnapshot = false;
        if (!TryParseLegacySnapshotObject(storageItem.GiftMessage, storageItem.Id, out var root))
        {
            return false;
        }

        using (root)
        {
            var obj = root.RootElement;
            var hasGroup = TryReadByte(obj, out var group, "itemGroup", "group");
            var hasNumber = TryReadInt16(obj, out var number, "itemNumber", "number");
            if (!hasGroup || !hasNumber)
            {
                return false;
            }

            hasLegacySnapshot = true;
            var definition = configuration?.Items.FirstOrDefault(x => x.Group == group && x.Number == number);
            if (definition is null)
            {
                return false;
            }

            var level = TryReadByte(obj, out var parsedLevel, "itemLevel", "level") ? parsedLevel : (byte)0;
            var quantity = TryReadInt32(obj, out var parsedQuantity, "quantity", "count") && parsedQuantity > 0 ? parsedQuantity : 1;
            var duration = TryReadDuration(obj);
            snapshot = new CashShopBoughtProduct(
                storageItem.ProductSequence,
                storageItem.PriceSequence,
                definition,
                level,
                quantity,
                duration);
            return true;
        }
    }

    /// <summary>Returns user-facing gift text, stripping verified legacy 1.0.9 JSON snapshot payloads so raw JSON is never sent to clients.</summary>
    /// <param name="giftMessage">The stored gift message.</param>
    /// <param name="storageItemId">The owning <see cref="CashShopStorageItem.Id"/> used to verify the snapshot marker.</param>
    /// <returns>The sanitized plain-text gift message, or empty string when a verified snapshot payload has no user message.</returns>
    public static string SanitizeGiftMessage(string? giftMessage, Guid storageItemId)
    {
        if (string.IsNullOrEmpty(giftMessage))
        {
            return string.Empty;
        }

        if (!TryParseLegacySnapshotObject(giftMessage, storageItemId, out var root))
        {
            return giftMessage;
        }

        using (root)
        {
            var obj = root.RootElement;
            if (TryGetPropertyIgnoreCase(obj, "message", out var msg) && msg.ValueKind == JsonValueKind.String)
            {
                return msg.GetString() ?? string.Empty;
            }

            if (TryGetPropertyIgnoreCase(obj, "giftMessage", out var nested) && nested.ValueKind == JsonValueKind.String)
            {
                return nested.GetString() ?? string.Empty;
            }

            return string.Empty;
        }
    }

    /// <summary>Determines whether <paramref name="giftMessage"/> contains a verified legacy bought-product JSON snapshot payload for <paramref name="storageItemId"/>.</summary>
    /// <param name="giftMessage">The stored gift message.</param>
    /// <param name="storageItemId">The owning <see cref="CashShopStorageItem.Id"/>.</param>
    /// <returns><c>true</c> if it parses as a verified legacy snapshot JSON object; otherwise, <c>false</c>.</returns>
    public static bool IsLegacySnapshotPayload(string? giftMessage, Guid storageItemId)
    {
        if (!TryParseLegacySnapshotObject(giftMessage, storageItemId, out var doc))
        {
            return false;
        }

        doc.Dispose();
        return true;
    }

    /// <summary>Captures and stores an in-process snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The owning <see cref="CashShopStorageItem.Id"/>.</param>
    /// <param name="product">The catalog product at purchase time.</param>
    /// <returns>The stored snapshot.</returns>
    public static CashShopBoughtProduct Capture(Guid storageItemId, CashShopProduct product)
    {
        ArgumentNullException.ThrowIfNull(product);
        var snapshot = new CashShopBoughtProduct(
            product.ProductSequence,
            product.PriceSequence,
            product.ItemDefinition,
            product.ItemLevel,
            product.Quantity,
            product.Duration);
        Snapshots[storageItemId] = snapshot;
        return snapshot;
    }

    /// <summary>Attempts to retrieve an in-process snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    /// <param name="snapshot">The stored snapshot, if present.</param>
    /// <returns><c>true</c> if found; otherwise, <c>false</c>.</returns>
    public static bool TryGet(Guid storageItemId, out CashShopBoughtProduct? snapshot)
        => Snapshots.TryGetValue(storageItemId, out snapshot);

    /// <summary>Removes an in-process snapshot associated with <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    public static void Remove(Guid storageItemId) => Snapshots.TryRemove(storageItemId, out _);

    /// <summary>Clears all in-process snapshots (for restart simulation in tests).</summary>
    public static void ClearCacheForTests() => Snapshots.Clear();

    /// <summary>Materializes a detached <see cref="CashShopProduct"/> matching the snapshotted values.</summary>
    /// <returns>A new detached <see cref="CashShopProduct"/>.</returns>
    public CashShopProduct ToCashShopProduct() => new()
    {
        ProductSequence = this.ProductSequence,
        PriceSequence = this.PriceSequence,
        ItemDefinition = this.ItemDefinition,
        ItemLevel = this.ItemLevel,
        Quantity = this.Quantity,
        Duration = this.Duration,
    };

    private static bool TryParseLegacySnapshotObject(string? raw, Guid storageItemId, out JsonDocument document)
    {
        document = null!;
        if (storageItemId == Guid.Empty || string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.AsSpan().TrimStart();
        if (trimmed.IsEmpty || trimmed[0] != '{')
        {
            return false;
        }

        try
        {
            var parsed = JsonDocument.Parse(raw);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                parsed.Dispose();
                return false;
            }

            var obj = parsed.RootElement;
            if (!TryGetPropertyIgnoreCase(obj, "kind", out var kindProp)
                || kindProp.ValueKind != JsonValueKind.String
                || !string.Equals(kindProp.GetString(), LegacyGiftSnapshotKind, StringComparison.Ordinal))
            {
                parsed.Dispose();
                return false;
            }

            if (!TryGetPropertyIgnoreCase(obj, "storageItemId", out var idProp)
                || idProp.ValueKind != JsonValueKind.String
                || !Guid.TryParse(idProp.GetString(), out var payloadStorageItemId)
                || payloadStorageItemId != storageItemId)
            {
                parsed.Dispose();
                return false;
            }

            var looksLikeSnapshot =
                HasProperty(obj, "itemGroup")
                || HasProperty(obj, "itemNumber")
                || HasProperty(obj, "productSequence")
                || HasProperty(obj, "priceSequence")
                || (HasProperty(obj, "group") && HasProperty(obj, "number"))
                || (HasProperty(obj, "duration") && (HasProperty(obj, "quantity") || HasProperty(obj, "level") || HasProperty(obj, "itemLevel")));
            if (!looksLikeSnapshot)
            {
                parsed.Dispose();
                return false;
            }

            document = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasProperty(JsonElement obj, string name) => TryGetPropertyIgnoreCase(obj, name, out _);

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryReadByte(JsonElement obj, out byte result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetByte(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && byte.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryReadInt16(JsonElement obj, out short result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt16(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && short.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryReadInt32(JsonElement obj, out int result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static TimeSpan TryReadDuration(JsonElement obj)
    {
        if (TryGetPropertyIgnoreCase(obj, "durationSeconds", out var secProp))
        {
            if (secProp.ValueKind == JsonValueKind.Number && secProp.TryGetDouble(out var secs) && secs >= 0)
            {
                return TimeSpan.FromSeconds(secs);
            }

            if (secProp.ValueKind == JsonValueKind.String && double.TryParse(secProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSecs) && parsedSecs >= 0)
            {
                return TimeSpan.FromSeconds(parsedSecs);
            }
        }

        if (!TryGetPropertyIgnoreCase(obj, "duration", out var prop))
        {
            return TimeSpan.Zero;
        }

        if (prop.ValueKind == JsonValueKind.String && TimeSpan.TryParse(prop.GetString(), CultureInfo.InvariantCulture, out var span) && span >= TimeSpan.Zero)
        {
            return span;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var numericSeconds) && numericSeconds >= 0)
        {
            return TimeSpan.FromSeconds(numericSeconds);
        }

        return TimeSpan.Zero;
    }
}
