// <copyright file="HnmoRankingCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:46 ranking refresh and bulk stat allocation commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoRankingCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoRankingCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000010")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoRankingCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Refreshes ranking leaderboard state.</summary>
    public const byte ActionRefresh = 0;

    /// <summary>Allocates bulk character stat points.</summary>
    public const byte ActionBulkAddStats = 1;

    private const string UnavailableJson = "{\"enabled\":false,\"rows\":[]}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x46;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 5)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var request = (HnmoRankingCommandRef)packet.Span;
        var payload = request.Payload.Trim();
        if (!HnmoF5HandlerGuards.IsSafeText(payload, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<PlayerRankingPlugIn>(sender) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoRankingViewPlugIn>(v => v.ShowRankingStateAsync(UnavailableJson, true)).ConfigureAwait(false);
            return;
        }

        switch (request.Action)
        {
            case ActionRefresh:
                await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
                break;

            case ActionBulkAddStats:
                await this.HandleBulkAddStatsAsync(sender, plugIn, payload).ConfigureAwait(false);
                break;

            default:
            {
                var invalid = sender.GetText("Unknown ranking command.", "Lệnh bảng xếp hạng không hợp lệ.");
                await plugIn.SendStateAsync(sender, true, false, invalid).ConfigureAwait(false);
                break;
            }
        }
    }

    private static bool TryParseBulkAdd(string payload, out string stat, out int amount)
    {
        stat = string.Empty;
        amount = 0;
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        if (payload.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if ((string.Equals(prop.Name, "stat", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(prop.Name, "code", StringComparison.OrdinalIgnoreCase))
                        && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        stat = prop.Value.GetString()?.Trim().ToLowerInvariant() ?? string.Empty;
                    }
                    else if (string.Equals(prop.Name, "amount", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(prop.Name, "points", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var n))
                        {
                            amount = n;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.String
                            && int.TryParse(prop.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
                        {
                            amount = s;
                        }
                    }
                }

                return !string.IsNullOrEmpty(stat) && amount > 0 && amount <= ushort.MaxValue;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        var parts = payload.Split([' ', '\t', ':'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        stat = parts[0].ToLowerInvariant();
        return int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out amount)
            && amount > 0
            && amount <= ushort.MaxValue;
    }

    private async ValueTask HandleBulkAddStatsAsync(Player sender, PlayerRankingPlugIn plugIn, string payload)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true, false, busy).ConfigureAwait(false);
            return;
        }

        if (!TryParseBulkAdd(payload, out var stat, out var amount))
        {
            var invalid = sender.GetText("Invalid stat allocation request.", "Yêu cầu cộng điểm không hợp lệ.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(invalid, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true, false, invalid).ConfigureAwait(false);
            return;
        }

        var (_, msg) = await plugIn.HandleBulkAddStatsAsync(sender, stat, amount).ConfigureAwait(false);
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
    }
}
