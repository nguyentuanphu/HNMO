// <copyright file="HnmoNpcBuyBackHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles HNMO NPC Buy-Back requests (<c>F5 7B</c>) and sends updated buy-back state (<c>F5 7C</c>)
/// across all four realms (including Classic 0.97d when opted in).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoNpcBuyBackHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoNpcBuyBackHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B3E7A910-4D2C-4F81-9E15-7C2A8B6D0E31")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoNpcBuyBackHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request subcode (<c>F5 7B</c>).</summary>
    public const byte RequestSubCode = 0x7B;

    /// <summary>Server-to-client response subcode (<c>F5 7C</c>).</summary>
    public const byte ResponseSubCode = 0x7C;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 16, perSecond: 5.0);

    static HnmoNpcBuyBackHandlerPlugIn()
    {
        NpcBuyBackService.Shared.BuyBackListChanged += static player => SendStateAsync(player, status: null, messageEn: null, messageVi: null);
    }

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

        if (!string.IsNullOrWhiteSpace(jsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("action", out var actEl) && actEl.ValueKind == JsonValueKind.String)
                    {
                        action = actEl.GetString()?.Trim().ToLowerInvariant() ?? "list";
                    }

                    if (doc.RootElement.TryGetProperty("entryId", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        _ = Guid.TryParse(idEl.GetString(), out entryId);
                    }
                }
            }
            catch (JsonException)
            {
                // Treat malformed JSON as a safe list refresh.
            }
        }

        if (string.Equals(action, "buyback", StringComparison.Ordinal) && entryId != Guid.Empty)
        {
            NpcBuyBackResult result = new(NpcBuyBackStatus.NotFoundOrExpired, null);
            await player.RunPersistenceExclusiveAsync(async () =>
            {
                result = await NpcBuyBackService.Shared.BuyBackAsync(player, entryId).ConfigureAwait(false);
            }).ConfigureAwait(false);

            var (en, vi) = DescribeResult(result.Status);
            await SendStateAsync(player, result.Status.ToString(), en, vi).ConfigureAwait(false);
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

        var service = NpcBuyBackService.Shared;
        var enabled = service.GetEffectiveConfig(player.GameContext).IsActiveForRealm(ClassicRules.Active);
        var entries = enabled ? service.ListActive(player) : [];
        var payload = new
        {
            enabled,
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

    private static (string En, string Vi) DescribeResult(NpcBuyBackStatus status) => status switch
    {
        NpcBuyBackStatus.Restored => ("Item bought back.", "Đã mua lại vật phẩm."),
        NpcBuyBackStatus.Disabled => ("NPC Buy-Back is disabled.", "Mua lại từ NPC đang tắt."),
        NpcBuyBackStatus.NotFoundOrExpired => ("Sold item expired or was already bought back.", "Vật phẩm đã hết hạn hoặc đã được mua lại."),
        NpcBuyBackStatus.InsufficientZen => ("Not enough Zen to buy back this item.", "Không đủ Zen để mua lại vật phẩm này."),
        NpcBuyBackStatus.InventoryFull => ("Not enough inventory space to buy back this item.", "Túi đồ không đủ chỗ để mua lại vật phẩm này."),
        NpcBuyBackStatus.ItemDefinitionInactive => ("This item is no longer active.", "Vật phẩm này không còn hiệu lực."),
        NpcBuyBackStatus.NoOpenMerchant => ("Open an NPC merchant shop first.", "Hãy mở cửa hàng NPC trước."),
        _ => ("Buy-back failed.", "Không thể mua lại vật phẩm."),
    };
}
