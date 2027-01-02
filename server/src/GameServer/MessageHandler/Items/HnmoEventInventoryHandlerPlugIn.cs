// <copyright file="HnmoEventInventoryHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.EventInventory;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Handles HNMO 32-slot Event Inventory requests (<c>F5 80</c>) and sends updated state (<c>F5 81</c>).
/// Depositing requires <see cref="EventInventoryFeaturePlugIn"/> enabled (Season 9 only by default);
/// withdrawing already-stored items always works even if the host later disables the switch.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.EventInventoryFeaturePlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.EventInventoryFeaturePlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("D7A4C2E1-8F5B-4B9E-A3D1-6E9F0C4B2A7D")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoEventInventoryHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request subcode (<c>F5 80</c>).</summary>
    public const byte RequestSubCode = 0x80;

    /// <summary>Server-to-client response subcode (<c>F5 81</c>).</summary>
    public const byte ResponseSubCode = 0x81;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 16, perSecond: 5.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => RequestSubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || !RateLimiter.TryTake(player))
        {
            return;
        }

        var jsonText = ExtractJsonPayload(packet.Span);
        var action = "list";
        Guid entryId = Guid.Empty;
        byte mainBagSlot = 0;
        var hasMainBagSlot = false;
        int? targetEventSlot = null;

        if (!string.IsNullOrWhiteSpace(jsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("action", out var actEl) && actEl.ValueKind == JsonValueKind.String)
                    {
                        action = actEl.GetString()?.Trim().ToLowerInvariant() ?? "list";
                    }

                    if (root.TryGetProperty("entryId", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        _ = Guid.TryParse(idEl.GetString(), out entryId);
                    }

                    if (root.TryGetProperty("mainBagSlot", out var bagEl) && bagEl.ValueKind == JsonValueKind.Number && bagEl.TryGetByte(out var parsedBag))
                    {
                        mainBagSlot = parsedBag;
                        hasMainBagSlot = true;
                    }

                    if (root.TryGetProperty("slot", out var slotEl) && slotEl.ValueKind == JsonValueKind.Number && slotEl.TryGetInt32(out var parsedSlot))
                    {
                        targetEventSlot = parsedSlot;
                    }
                }
            }
            catch (JsonException)
            {
                // Treat malformed JSON as a safe list refresh.
            }
        }

        if (string.Equals(action, "deposit", StringComparison.Ordinal) && hasMainBagSlot)
        {
            var res = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot, targetEventSlot).ConfigureAwait(false);
            var (en, vi) = DescribeResult(res.Succeeded, res.Error, isDeposit: true);
            await SendStateAsync(player, res.Succeeded ? "Deposited" : res.Error ?? "Error", en, vi).ConfigureAwait(false);
            return;
        }

        if (string.Equals(action, "withdraw", StringComparison.Ordinal) && entryId != Guid.Empty)
        {
            var res = await EventInventoryStore.MoveToMainBagAsync(player, entryId).ConfigureAwait(false);
            var (en, vi) = DescribeResult(res.Succeeded, res.Error, isDeposit: false);
            await SendStateAsync(player, res.Succeeded ? "Withdrawn" : res.Error ?? "Error", en, vi).ConfigureAwait(false);
            return;
        }

        await SendStateAsync(player, status: "List", messageEn: null, messageVi: null).ConfigureAwait(false);
    }

    internal static async ValueTask SendStateAsync(Player player, string? status, string? messageEn, string? messageVi)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var enabled = EventInventoryStore.IsActiveForPlayer(player);
        var entries = await BuildEntryViewsAsync(player).ConfigureAwait(false);
        var payload = new
        {
            enabled,
            capacity = EventInventoryStore.Capacity,
            status = status ?? "List",
            messageEn,
            messageVi,
            entries,
        };

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        var totalLength = 5 + jsonBytes.Length;
        if (totalLength > ushort.MaxValue)
        {
            return;
        }

        var buffer = new byte[totalLength];
        buffer[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1, 2), (ushort)totalLength);
        buffer[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        buffer[4] = ResponseSubCode;
        jsonBytes.CopyTo(buffer, 5);

        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(buffer).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets.
        }
    }

    internal static async ValueTask<IReadOnlyList<object>> BuildEntryViewsAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character || player.Account is not { } account)
        {
            return [];
        }

        var accountId = account.GetId();
        if (accountId == Guid.Empty)
        {
            return [];
        }

        var list = await EventInventoryStore.ListAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            character.Id).ConfigureAwait(false);

        return list.Select(e =>
        {
            var def = e.Record.Item.FindDefinition(player.GameContext.Configuration);
            return (object)new
            {
                entryId = e.Id.ToString("D"),
                slot = e.Record.Slot,
                group = e.Record.Item.Group,
                number = e.Record.Item.Number,
                itemName = def?.Name.ToString() ?? $"Item {e.Record.Item.Group}:{e.Record.Item.Number}",
                level = e.Record.Item.Level,
                durability = e.Record.Item.Durability,
                source = e.Record.Source,
            };
        }).ToList();
    }

    private static string ExtractJsonPayload(ReadOnlySpan<byte> span)
    {
        var payloadStart = span.Length >= 4 && (span[0] == 0xC1 || span[0] == 0xC3)
            ? 4
            : span.Length >= 5 && (span[0] == 0xC2 || span[0] == 0xC4)
                ? 5
                : span.Length;
        return payloadStart < span.Length
            ? Encoding.UTF8.GetString(span[payloadStart..]).TrimEnd('\0')
            : string.Empty;
    }

    private static (string En, string Vi) DescribeResult(bool succeeded, string? error, bool isDeposit)
    {
        if (succeeded)
        {
            return isDeposit
                ? ("Moved item to Event Inventory.", "Đã chuyển vật phẩm vào Túi đồ sự kiện.")
                : ("Moved item to your bag.", "Đã lấy vật phẩm về túi chính.");
        }

        return error switch
        {
            "disabled" => ("Event Inventory is currently turned off.", "Túi đồ sự kiện hiện đang tắt."),
            "funClone" => ("[Fun/Clone] items cannot be moved into Event Inventory.", "Vật phẩm [Fun/Clone] không thể cất vào Túi đồ sự kiện."),
            "missingItemParts" => ("This item has missing option data and was kept safely in Event Inventory.", "Vật phẩm thiếu dữ liệu dòng tính năng nên vẫn được giữ an toàn trong Túi đồ sự kiện."),
            "busy" => ("Close trade, vault, or crafting first.", "Hãy đóng giao dịch, rương đồ hoặc ép đồ trước."),
            "full" => ("Event Inventory is full (32/32).", "Túi đồ sự kiện đã đầy (32/32)."),
            "bagFull" => ("Not enough space in your main bag.", "Túi chính không đủ chỗ trống."),
            "locked" => ("Locked items cannot be moved.", "Không thể chuyển vật phẩm đang khóa."),
            "invalidSlot" => ("Invalid inventory slot.", "Ô túi đồ không hợp lệ."),
            "slotOccupied" => ("That Event Inventory slot is occupied.", "Ô Túi đồ sự kiện này đã có vật phẩm."),
            "notFound" => ("Item not found.", "Không tìm thấy vật phẩm."),
            "uncertain" => ("Database connection interrupted. Please log in again.", "Kết nối dữ liệu bị gián đoạn. Vui lòng đăng nhập lại."),
            _ => ("Could not complete the move. Please try again.", "Không thể thực hiện thao tác. Vui lòng thử lại."),
        };
    }
}
