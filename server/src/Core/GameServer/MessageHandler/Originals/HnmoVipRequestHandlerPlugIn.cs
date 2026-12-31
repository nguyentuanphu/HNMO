// <copyright file="HnmoVipRequestHandlerPlugIn.cs" company="HNMO">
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
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:25 VIP state, quote, purchase, reconciliation, and daily reward requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoVipRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoVipRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000A")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoVipRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"status\":\"unavailable\"}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x25;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 8)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var request = (HnmoVipRequestRef)packet.Span;
        var requestId = request.RequestId;
        var json = packet.Length > 8 ? request.Json : string.Empty;
        if (!HnmoF5HandlerGuards.IsSafeText(json, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<VipPlugIn>(sender) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoVipViewPlugIn>(v => v.ShowVipAsync(requestId, UnavailableJson)).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            await plugIn.SendStateAsync(sender, "ok", string.Empty, requestId).ConfigureAwait(false);
            return;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            await plugIn.SendStateAsync(sender, "invalid_request", "invalid_json", requestId).ConfigureAwait(false);
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                await plugIn.SendStateAsync(sender, "invalid_request", "invalid_json", requestId).ConfigureAwait(false);
                return;
            }

            var action = TryGetString(root, "action")?.Trim().ToLowerInvariant() ?? string.Empty;
            switch (action)
            {
                case "":
                case "get":
                case "state":
                case "refresh":
                    await plugIn.SendStateAsync(sender, "ok", string.Empty, requestId).ConfigureAwait(false);
                    break;

                case "quote":
                    await this.HandleQuoteAsync(sender, plugIn, root, requestId).ConfigureAwait(false);
                    break;

                case "reconcile":
                    await this.HandleReconcileAsync(sender, plugIn, requestId).ConfigureAwait(false);
                    break;

                case "buy":
                case "purchase":
                    await this.HandlePurchaseAsync(sender, plugIn, root, requestId).ConfigureAwait(false);
                    break;

                case "daily":
                case "claim":
                case "claimdaily":
                case "claim_daily":
                    await this.HandleDailyAsync(sender, plugIn, requestId).ConfigureAwait(false);
                    break;

                default:
                    await plugIn.SendStateAsync(sender, "invalid_action", action, requestId).ConfigureAwait(false);
                    break;
            }
        }
    }

    private static string? TryGetString(JsonElement root, string name)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }

        return null;
    }

    private static bool TryGetInt(JsonElement root, string name, out int value)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out value))
            {
                return true;
            }

            if (prop.Value.ValueKind == JsonValueKind.String
                && int.TryParse(prop.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool TryResolveOffer(JsonElement root, out int levelId, out int days)
    {
        if (TryGetInt(root, "levelId", out levelId) && TryGetInt(root, "days", out days) && levelId > 0 && days > 0)
        {
            return true;
        }

        var token = TryGetString(root, "offerToken");
        if (!string.IsNullOrWhiteSpace(token))
        {
            var parts = token.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length == 2
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out levelId)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out days)
                && levelId > 0
                && days > 0)
            {
                return true;
            }
        }

        levelId = 0;
        days = 0;
        return false;
    }

    private async ValueTask HandleQuoteAsync(Player sender, VipPlugIn plugIn, JsonElement root, uint requestId)
    {
        if (!TryResolveOffer(root, out var levelId, out var days))
        {
            var invalid = sender.GetText("Invalid VIP offer selection.", "Gói VIP không hợp lệ.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(invalid, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "invalid_request", "invalid_offer", requestId).ConfigureAwait(false);
            return;
        }

        var paymentId = TryGetString(root, "paymentId") ?? TryGetString(root, "operationId");
        var quote = plugIn.QuoteOffer(sender, levelId, days, paymentId);
        if (!quote.Succeeded)
        {
            var msg = sender.GetText(quote.MessageEn, quote.MessageVi);
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        }

        await plugIn.SendStateAsync(sender, quote.Succeeded ? "quoted" : "failed", quote.Status.ToString(), requestId).ConfigureAwait(false);
    }

    private async ValueTask HandleReconcileAsync(Player sender, VipPlugIn plugIn, uint requestId)
    {
        var result = await plugIn.ReconcilePendingPurchaseAsync(sender).ConfigureAwait(false);
        var msg = sender.GetText(result.MessageEn, result.MessageVi);
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        await plugIn.SendStateAsync(sender, result.Succeeded ? "ok" : "pending", result.Status.ToString(), requestId).ConfigureAwait(false);
    }

    private async ValueTask HandlePurchaseAsync(Player sender, VipPlugIn plugIn, JsonElement root, uint requestId)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "busy", "offered_items", requestId).ConfigureAwait(false);
            return;
        }

        if (!TryResolveOffer(root, out var levelId, out var days))
        {
            var invalid = sender.GetText("Invalid VIP offer selection.", "Gói VIP không hợp lệ.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(invalid, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "invalid_request", "invalid_offer", requestId).ConfigureAwait(false);
            return;
        }

        var paymentId = TryGetString(root, "paymentId") ?? TryGetString(root, "operationId");
        var result = await plugIn.TryPurchaseOfferWithResultAsync(sender, levelId, days, paymentId).ConfigureAwait(false);
        var msg = sender.GetText(result.MessageEn, result.MessageVi);
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        var status = result.Succeeded
            ? "purchased"
            : result.Status == VipOperationStatus.Pending
                ? "pending"
                : "failed";
        var rule = result.Succeeded ? string.Empty : result.Status.ToString();
        await plugIn.SendStateAsync(sender, status, rule, requestId).ConfigureAwait(false);
    }

    private async ValueTask HandleDailyAsync(Player sender, VipPlugIn plugIn, uint requestId)
    {
        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, "busy", "offered_items", requestId).ConfigureAwait(false);
            return;
        }

        var result = await plugIn.TryClaimDailyWithResultAsync(sender).ConfigureAwait(false);
        var msg = sender.GetText(result.MessageEn, result.MessageVi);
        await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
        var status = result.Succeeded
            ? "daily_claimed"
            : result.Status == VipOperationStatus.DailyPending
                ? "pending"
                : "failed";
        var rule = result.Succeeded ? string.Empty : result.Status.ToString();
        await plugIn.SendStateAsync(sender, status, rule, requestId).ConfigureAwait(false);
    }
}
