// <copyright file="HnmoEscrowCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles escrow contract commands (F5:4C) from the client, failing closed until real item and currency transfers are wired.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C9F34FB9-1D57-C84F-AF3C-41123D8C465C")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoEscrowCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action value requesting a state refresh.</summary>
    internal const byte ActionState = 0;

    /// <summary>Action value creating a new escrow contract.</summary>
    internal const byte ActionCreate = 1;

    /// <summary>Action value accepting/paying a pending contract as the buyer.</summary>
    internal const byte ActionBuy = 2;

    /// <summary>Action value cancelling a pending contract.</summary>
    internal const byte ActionCancel = 3;

    /// <summary>Action value claiming/releasing a paid or held contract.</summary>
    internal const byte ActionClaim = 4;

    /// <summary>Action value opening a dispute on a contract.</summary>
    internal const byte ActionOpenDispute = 5;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public byte Key => 0x4C;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 5, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoEscrowCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Payload, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        // Fail closed for all mutating escrow actions until atomic item and currency transfer is wired.
        var isRead = request.Action == ActionState;
        var noticeEn = isRead
            ? "Escrow contracts are currently unavailable."
            : "Escrow actions are temporarily unavailable until full asset transfer is enabled.";
        var noticeVi = isRead
            ? "Hệ thống ký quỹ hiện tạm ngưng."
            : "Thao tác ký quỹ tạm khóa cho đến khi hoàn tất chuyển vật phẩm và tiền tệ.";

        var payload = new
        {
            ok = isRead,
            enabled = false,
            error = isRead ? string.Empty : "unavailable",
            contracts = Array.Empty<object>(),
            openContracts = Array.Empty<object>(),
            historyContracts = Array.Empty<object>(),
            bagItems = Array.Empty<object>(),
            openWindow = true,
            isError = !isRead,
            noticeEn,
            noticeVi,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await sender.InvokeViewPlugInAsync<IHnmoEscrowViewPlugIn>(v => v.ShowEscrowAsync(json, true)).ConfigureAwait(false);
    }
}
