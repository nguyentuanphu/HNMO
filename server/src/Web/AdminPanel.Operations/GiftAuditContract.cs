// <copyright file="GiftAuditContract.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using HNMO.DataModel.Configuration;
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
/// <param name="Invalid">The row had a negative, non-integer, duplicate-key, or out-of-range amount, or JSON that can't be read.</param>
/// <param name="Incomplete">A required operation field or coin type is missing from a historical row.</param>
public sealed record GiftAuditAmounts(
    long? Items,
    long? Coins,
    string? CoinType,
    long? Zen,
    long? Points,
    bool? Bound,
    bool Invalid,
    bool Incomplete = false);

/// <summary>
/// K3/K4 shared audit contract (schema version 1): the gift operation names the K3 producers write to the admin
/// audit, what each means, and a typed reader of their amounts. K3 stays the authority for permissions, limits and
/// the audit chain; K4 only reads.
/// </summary>
public static class GiftAuditContract
{
    /// <summary>The contract's schema version.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Bucket key for historical coin grants that lack a known currency.</summary>
    public const string UnknownCurrency = "UnknownCurrency";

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

    /// <summary>A Gift Box letter collected in game.</summary>
    public const string GiftBoxCollect = GiftBoxCollectAuditWriter.AuditOperation;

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
        CashShopSetBalance, GiftBoxSend, GiftBoxCollect, GiftCodeSave, GiftCodeClaim, GmCommand, Reservation,
    ];

    /// <summary>Reads and validates the amounts of a row according to its operation-specific applicability.</summary>
    /// <param name="entry">The audit row.</param>
    /// <returns>The amounts.</returns>
    public static GiftAuditAmounts Read(AdminAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var args = ReadObject(entry.ArgumentsJson, out var argsInvalid);
        var invalid = argsInvalid;
        long? items = ReadCount(args, "itemCount", ref invalid);
        long? coins = ReadCount(args, "coinCount", ref invalid);
        long? zenDirect = ReadCount(args, "zen", ref invalid);
        long? zenCount = ReadCount(args, "zenCount", ref invalid);
        if (zenDirect is not null && zenCount is not null && zenDirect != zenCount)
        {
            invalid = true;
        }

        long? zen = zenDirect ?? zenCount;
        long? points = ReadCount(args, "pointCount", ref invalid);
        var coinType = ReadCoinType(args, ref invalid);
        bool? bound = ReadBound(args, ref invalid);
        var incomplete = false;

        switch (entry.Operation)
        {
            case PlayersGiveItem or CharactersAddItem or AdminInventoryEdit:
                if (items is null)
                {
                    incomplete = true;
                }

                break;

            case CashShopGrant:
                if (coins is null || (coins > 0 && coinType is null))
                {
                    incomplete = true;
                }

                break;

            case CashShopSetBalance:
                var result = ReadObject(entry.ResultJson, out var resultInvalid);
                invalid |= resultInvalid;
                if (result is not { } r || !r.TryGetProperty("amount", out var amount)
                    || amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt64(out var change))
                {
                    invalid = true;
                    coins = null;
                }
                else
                {
                    coins = change > 0 ? change : 0;
                    if (coins > 0 && coinType is null)
                    {
                        incomplete = true;
                    }
                }

                items = null;
                zen = null;
                break;

            case GiftCodeClaim or GiftBoxSend or GiftBoxCollect or GiftCodeSave:
                if (items is null && coins is null && zen is null)
                {
                    incomplete = true;
                }

                if ((coins ?? 0) > 0 && coinType is null)
                {
                    incomplete = true;
                }

                items ??= 0;
                coins ??= 0;
                zen ??= 0;
                break;

            case GmCommand:
                if ((coins ?? 0) > 0 && coinType is null)
                {
                    incomplete = true;
                }

                items ??= 0;
                coins ??= 0;
                zen ??= 0;
                break;

            case CharactersUpdate or CharacterToolsEditOffline:
                zen = null;
                break;
        }

        return new GiftAuditAmounts(items, coins, coinType, zen, points, bound, invalid, incomplete);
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
            PlayersGiveItem or CharactersAddItem or AdminInventoryEdit or CashShopGrant or GiftCodeClaim or GiftBoxCollect => GiftAuditKind.Delivered,
            CashShopSetBalance => amounts.Invalid || (amounts.Coins ?? 0) > 0 ? GiftAuditKind.Delivered : GiftAuditKind.NotAGift,
            GmCommand => (string.Equals(entry.Outcome, "Succeeded", StringComparison.OrdinalIgnoreCase) || string.Equals(entry.Outcome, "Pending", StringComparison.OrdinalIgnoreCase)) && (amounts.Invalid || (amounts.Items ?? 0) > 0 || (amounts.Coins ?? 0) > 0) ? GiftAuditKind.Delivered : GiftAuditKind.NotAGift,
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
            var bytes = System.Text.Encoding.UTF8.GetBytes(json);
            if (HasDuplicateObjectProperties(bytes))
            {
                invalid = true;
                return null;
            }

            using var doc = JsonDocument.Parse(bytes);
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

    private static bool HasDuplicateObjectProperties(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8);
        var stack = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    stack.Push(new HashSet<string>(StringComparer.Ordinal));
                    break;
                case JsonTokenType.EndObject:
                    if (stack.Count > 0)
                    {
                        stack.Pop();
                    }

                    break;
                case JsonTokenType.PropertyName:
                    var name = reader.GetString() ?? string.Empty;
                    if (stack.Count > 0 && !stack.Peek().Add(name))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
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

    private static string? ReadCoinType(JsonElement? root, ref bool invalid)
    {
        if (root is not { } r || !r.TryGetProperty("coinType", out var ct) || ct.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        switch (ct.ValueKind)
        {
            case JsonValueKind.String:
                var s = ct.GetString()?.Trim();
                if (!string.IsNullOrEmpty(s) && char.IsLetter(s[0])
                    && Enum.TryParse<CashShopCoinType>(s, ignoreCase: true, out var parsed)
                    && Enum.IsDefined(parsed))
                {
                    return parsed.ToString();
                }

                invalid = true;
                return null;

            case JsonValueKind.Number:
                if (ct.TryGetInt32(out var n) && Enum.IsDefined(typeof(CashShopCoinType), n))
                {
                    return ((CashShopCoinType)n).ToString();
                }

                invalid = true;
                return null;

            default:
                invalid = true;
                return null;
        }
    }

    private static bool? ReadBound(JsonElement? root, ref bool invalid)
    {
        if (root is not { } r || !r.TryGetProperty("bound", out var bv) || bv.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (bv.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return bv.GetBoolean();
        }

        invalid = true;
        return null;
    }
}
