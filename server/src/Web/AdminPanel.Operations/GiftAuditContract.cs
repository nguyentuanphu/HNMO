// <copyright file="GiftAuditContract.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using HNMO.Persistence.AdminAuth;

/// <summary>What a gift audit row means for the reports (K3 writes it, K4 reads it).</summary>
public enum GiftAuditKind
{
    /// <summary>Not a gift: another operation, or a GM command that gives nothing (level, stats, resets).</summary>
    NotAGift,

    /// <summary>Items or currency that reached the recipient when the row was written.</summary>
    Delivered,

    /// <summary>A promise not delivered yet: a Gift Box letter (collected later, not audited) or a gift code (claimed later).</summary>
    Obligation,

    /// <summary>A delegate's limit reservation; it repeats the gift's own counts.</summary>
    Reservation,
}

/// <summary>
/// The amounts of one gift audit row, read from the argument JSON the K3 producers write. A field the row doesn't
/// carry is <c>null</c> (unknown), never a made-up zero.
/// </summary>
/// <param name="Items">Item pieces.</param>
/// <param name="Coins">Coins, of <paramref name="CoinType"/>.</param>
/// <param name="CoinType">The coin type (<c>WCoinC</c>, <c>WCoinP</c>, <c>GoblinPoints</c>); <c>null</c> when the row doesn't say.</param>
/// <param name="Zen">Zen.</param>
/// <param name="Points">Points (delegate reservations only).</param>
/// <param name="Bound">Whether the gift was bound; <c>null</c> when the row doesn't say.</param>
/// <param name="Invalid">The row had a negative or non-integer amount, or JSON that can't be read.</param>
public sealed record GiftAuditAmounts(long? Items, long? Coins, string? CoinType, long? Zen, long? Points, bool? Bound, bool Invalid);

/// <summary>
/// K3/K4 shared audit contract (schema version 1): the gift operation names the K3 producers write to the admin
/// audit, what each means, and a typed reader of their amounts. K3 stays the authority for permissions, limits and
/// the audit chain; K4 only reads. Mapping, from the producers at the time of writing:
/// <list type="bullet">
/// <item><c>players_give_item</c>, <c>characters_add_item</c>, <c>admin_inventory_edit</c>: items given at once (<c>itemCount</c>, <c>bound</c>).</item>
/// <item><c>cashshop_grant</c>: coins given at once (<c>coinCount</c>, <c>coinType</c>).</item>
/// <item><c>cashshop_set_balance</c>: sets a balance; only the increase (the result's <c>amount</c>) is a gift. The argument's <c>coinCount</c> is the new balance, not a gift.</item>
/// <item><c>gm_command</c>: a GM chat command, written when it is allowed (before it runs). Only rows with an <c>itemCount</c> or <c>coinCount</c> above 0 are gifts (<c>/item</c>); level, stat, reset and money commands write 0.</item>
/// <item><c>gift_code_claim</c>: one use of a gift code, written after the reward is delivered.</item>
/// <item><c>gift_box_send</c>: letters dispatched; their collection isn't audited, so they are an obligation.</item>
/// <item><c>gift_code_save</c>: a code made or edited; what it can give is an obligation (0 counts for an unlimited code).</item>
/// <item><c>gift_reservation</c>: a delegate's limit reservation; it repeats the counts of the gift itself.</item>
/// <item><c>characters_update</c>, <c>character_tools_edit_offline</c>: character edits; they carry no gift counts (Zen there is a new balance).</item>
/// </list>
/// </summary>
public static class GiftAuditContract
{
    /// <summary>The contract's schema version.</summary>
    public const int SchemaVersion = 1;

    /// <summary>GM gives an item to an online player.</summary>
    public const string PlayersGiveItem = "players_give_item";

    /// <summary>An item added to an offline character.</summary>
    public const string CharactersAddItem = "characters_add_item";

    /// <summary>An offline character edit (no gift counts).</summary>
    public const string CharactersUpdate = "characters_update";

    /// <summary>An offline character tools edit (no gift counts).</summary>
    public const string CharacterToolsEditOffline = "character_tools_edit_offline";

    /// <summary>The host's account editor.</summary>
    public const string AdminInventoryEdit = "admin_inventory_edit";

    /// <summary>Coins granted.</summary>
    public const string CashShopGrant = "cashshop_grant";

    /// <summary>A coin balance set.</summary>
    public const string CashShopSetBalance = "cashshop_set_balance";

    /// <summary>Gift Box letters sent.</summary>
    public const string GiftBoxSend = "gift_box_send";

    /// <summary>A gift code saved.</summary>
    public const string GiftCodeSave = "gift_code_save";

    /// <summary>A gift code claimed.</summary>
    public const string GiftCodeClaim = GiftCodeClaimAuditWriter.AuditOperation;

    /// <summary>An allowed GM chat command.</summary>
    public const string GmCommand = GmGiftAuthority.AuditOperation;

    /// <summary>A delegate's reservation.</summary>
    public const string Reservation = AdminGiftAuthorityService.ReservationOperation;

    /// <summary>Every operation the contract knows.</summary>
    public static readonly IReadOnlyCollection<string> Operations =
    [
        PlayersGiveItem, CharactersAddItem, CharactersUpdate, CharacterToolsEditOffline, AdminInventoryEdit, CashShopGrant,
        CashShopSetBalance, GiftBoxSend, GiftCodeSave, GiftCodeClaim, GmCommand, Reservation,
    ];

    /// <summary>Reads the amounts of a row.</summary>
    /// <param name="entry">The audit row.</param>
    /// <returns>The amounts.</returns>
    public static GiftAuditAmounts Read(AdminAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var args = ReadObject(entry.ArgumentsJson, out var argsInvalid);
        var invalid = argsInvalid;
        long? items = ReadCount(args, "itemCount", ref invalid);
        long? coins = ReadCount(args, "coinCount", ref invalid);
        long? zen = ReadCount(args, "zen", ref invalid) ?? ReadCount(args, "zenCount", ref invalid);
        long? points = ReadCount(args, "pointCount", ref invalid);
        var coinType = args is { } a && a.TryGetProperty("coinType", out var ct)
            ? ct.ValueKind switch
            {
                JsonValueKind.String => ct.GetString(),
                JsonValueKind.Number when ct.TryGetInt32(out var n) && Enum.IsDefined(typeof(HNMO.DataModel.Configuration.CashShopCoinType), n) => ((HNMO.DataModel.Configuration.CashShopCoinType)n).ToString(),
                _ => null,
            }
            : null;
        bool? bound = args is { } b && b.TryGetProperty("bound", out var bv) && bv.ValueKind is JsonValueKind.True or JsonValueKind.False ? bv.GetBoolean() : null;

        switch (entry.Operation)
        {
            case CashShopSetBalance:
                // The argument's coinCount is the new balance; the gift is only what the change added.
                var result = ReadObject(entry.ResultJson, out var resultInvalid);
                invalid |= resultInvalid;
                coins = result is { } r && r.TryGetProperty("amount", out var amount) && amount.ValueKind == JsonValueKind.Number && amount.TryGetInt64(out var change)
                    ? Math.Max(0, change)
                    : null;
                items = 0;
                break;
            case CharactersUpdate or CharacterToolsEditOffline:
                // Zen and the like there are new values, not amounts given.
                zen = null;
                break;
        }

        return new GiftAuditAmounts(items, coins, coinType, zen, points, bound, invalid);
    }

    /// <summary>Gets what a row means.</summary>
    /// <param name="entry">The audit row.</param>
    /// <param name="amounts">Its amounts (<see cref="Read"/>).</param>
    /// <returns>The kind.</returns>
    public static GiftAuditKind Classify(AdminAuditEntry entry, GiftAuditAmounts amounts)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(amounts);
        return entry.Operation switch
        {
            PlayersGiveItem or CharactersAddItem or AdminInventoryEdit or CashShopGrant or CashShopSetBalance or GiftCodeClaim => GiftAuditKind.Delivered,
            GmCommand => (amounts.Items ?? 0) > 0 || (amounts.Coins ?? 0) > 0 ? GiftAuditKind.Delivered : GiftAuditKind.NotAGift,
            GiftBoxSend or GiftCodeSave => GiftAuditKind.Obligation,
            Reservation => GiftAuditKind.Reservation,
            _ => GiftAuditKind.NotAGift,
        };
    }

    private static JsonElement? ReadObject(string? json, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                invalid = true;
                return null;
            }

            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            invalid = true;
            return null;
        }
    }

    private static long? ReadCount(JsonElement? root, string name, ref bool invalid)
    {
        if (root is not { } r || !r.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number >= 0)
        {
            return number;
        }

        invalid = true;
        return null;
    }
}
