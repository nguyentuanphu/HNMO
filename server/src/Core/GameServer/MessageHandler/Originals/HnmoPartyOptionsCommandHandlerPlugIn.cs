// <copyright file="HnmoPartyOptionsCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:44 party option commands (refresh, advertise, password, join, stop).</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPartyOptionsCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoPartyOptionsCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000F")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoPartyOptionsCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Refreshes party options state.</summary>
    public const byte ActionRefresh = 0;

    /// <summary>Advertises a hunting spot party listing.</summary>
    public const byte ActionAdvertise = 1;

    /// <summary>Sets or clears the party password.</summary>
    public const byte ActionSetPassword = 2;

    /// <summary>Joins a password-protected party.</summary>
    public const byte ActionJoin = 3;

    /// <summary>Stops/clears the current hunting spot party listing.</summary>
    public const byte ActionStop = 4;

    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false}";

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x44;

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

        var request = (HnmoPartyOptionsCommandRef)packet.Span;
        var payload = request.Payload.Trim();
        if (!HnmoF5HandlerGuards.IsSafeText(payload, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<PartyOptionsPlugIn>(sender) is not { } plugIn)
        {
            await sender.InvokeViewPlugInAsync<IHnmoPartyOptionsViewPlugIn>(v => v.ShowPartyOptionsAsync(UnavailableJson, true)).ConfigureAwait(false);
            return;
        }

        switch (request.Action)
        {
            case ActionRefresh:
                await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
                break;

            case ActionAdvertise:
            {
                var (spot, minLevel, maxLevel) = ExtractAdvertiseArguments(payload);
                if (string.IsNullOrWhiteSpace(spot))
                {
                    var invalid = sender.GetText("Please enter a hunting spot name.", "Vui lòng nhập tên bãi luyện.");
                    await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(invalid, MessageType.BlueNormal)).ConfigureAwait(false);
                    await plugIn.SendStateAsync(sender, true, false, invalid).ConfigureAwait(false);
                    return;
                }

                var (_, msg) = await plugIn.SetSpotListingAsync(sender, spot, minLevel, maxLevel).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            case ActionSetPassword:
            {
                var password = ExtractPassword(payload);
                var (_, msg) = await plugIn.SetPasswordAsync(sender, password).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            case ActionJoin:
            {
                if (HnmoF5HandlerGuards.HasOfferedItems(sender))
                {
                    var busy = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
                    await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(busy, MessageType.BlueNormal)).ConfigureAwait(false);
                    await plugIn.SendStateAsync(sender, true, false, busy).ConfigureAwait(false);
                    return;
                }

                var (leader, password) = ExtractJoinArguments(payload);
                var (_, msg) = await plugIn.JoinWithPasswordAsync(sender, leader, password).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            case ActionStop:
            {
                var (_, msg) = await plugIn.SetSpotListingAsync(sender, string.Empty).ConfigureAwait(false);
                await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(msg, MessageType.BlueNormal)).ConfigureAwait(false);
                break;
            }

            default:
            {
                var invalid = sender.GetText("Unknown party option command.", "Lệnh tùy chọn tổ đội không hợp lệ.");
                await plugIn.SendStateAsync(sender, true, false, invalid).ConfigureAwait(false);
                break;
            }
        }
    }

    private static (string Spot, int? MinLevel, int? MaxLevel) ExtractAdvertiseArguments(string payload)
    {
        if (payload.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                var spot = TryGetString(doc.RootElement, "spot")
                    ?? TryGetString(doc.RootElement, "spotName")
                    ?? string.Empty;
                var minLevel = TryGetInt(doc.RootElement, "minLevel");
                var maxLevel = TryGetInt(doc.RootElement, "maxLevel");
                return (spot, minLevel, maxLevel);
            }
            catch (JsonException)
            {
                return (string.Empty, null, null);
            }
        }

        return (payload, null, null);
    }

    private static int? TryGetInt(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var val))
                {
                    return val;
                }

                if (prop.Value.ValueKind == JsonValueKind.String
                    && int.TryParse(prop.Value.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    private static string ExtractPassword(string payload)
    {
        if (payload.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                return TryGetString(doc.RootElement, "password")
                    ?? TryGetString(doc.RootElement, "pin")
                    ?? string.Empty;
            }
            catch (JsonException)
            {
                return string.Empty;
            }
        }

        return payload;
    }

    private static (string Leader, string Password) ExtractJoinArguments(string payload)
    {
        if (payload.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                var leader = TryGetString(doc.RootElement, "leader")
                    ?? TryGetString(doc.RootElement, "leaderName")
                    ?? string.Empty;
                var password = TryGetString(doc.RootElement, "password")
                    ?? TryGetString(doc.RootElement, "pin")
                    ?? string.Empty;
                return (leader, password);
            }
            catch (JsonException)
            {
                return (string.Empty, string.Empty);
            }
        }

        var parts = payload.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 ? (parts[0], parts[1]) : (payload, string.Empty);
    }

    private static string? TryGetString(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }

        return null;
    }
}
