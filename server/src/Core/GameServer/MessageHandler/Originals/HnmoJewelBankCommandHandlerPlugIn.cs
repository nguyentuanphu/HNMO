// <copyright file="HnmoJewelBankCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles jewel bank commands (F5:3A) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoJewelBankCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoJewelBankCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DB462DCD-C2CA-9846-8805-DBABB34D88B6")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoJewelBankCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action value requesting a state refresh.</summary>
    internal const byte ActionRequest = 1;

    /// <summary>Action value depositing jewels from inventory into the bank.</summary>
    internal const byte ActionDeposit = 2;

    /// <summary>Action value withdrawing jewels from the bank into inventory.</summary>
    internal const byte ActionWithdraw = 3;

    /// <inheritdoc />
    public byte Key => 0x3A;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 10, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoJewelBankCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Key, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<JewelBankPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        if (request.Action is 0 or ActionRequest)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        var rawKey = request.Key.Trim();
        var bound = rawKey.StartsWith("bound:", StringComparison.OrdinalIgnoreCase);
        var key = bound ? rawKey["bound:".Length..].Trim() : rawKey;
        if (request.Action == ActionDeposit && string.IsNullOrEmpty(key) && sender.Inventory?.GetItem(request.Slot)?.Definition is { } itemDef)
        {
            var matched = (plugIn.Configuration ?? new JewelBankConfiguration()).Jewels
                .FirstOrDefault(j => j.Enabled && j.Group == itemDef.Group && j.Number == itemDef.Number);
            if (matched is not null)
            {
                key = matched.Key;
            }
        }

        if (request.Amount == 0 || request.Amount > int.MaxValue)
        {
            await plugIn.SendStateAsync(sender, true, new { ok = false, error = "invalidAmount", textEn = "Invalid quantity.", textVi = "Số lượng không hợp lệ." }).ConfigureAwait(false);
            return;
        }

        bool ok;
        string error;
        switch (request.Action)
        {
            case ActionDeposit:
                ok = plugIn.TryDeposit(sender, key, (int)request.Amount, bound, out error);
                break;
            case ActionWithdraw:
                ok = plugIn.TryWithdraw(sender, key, (int)request.Amount, bound, out error);
                break;
            default:
                await plugIn.SendStateAsync(sender, true, new { ok = false, error = "unsupportedAction", textEn = "Unsupported Jewel Bank action.", textVi = "Thao tác Ngân hàng Ngọc không được hỗ trợ." }).ConfigureAwait(false);
                return;
        }

        await plugIn.SendStateAsync(
            sender,
            true,
            new
            {
                ok,
                error,
                textEn = ok ? "Jewel Bank operation completed." : $"Jewel Bank refused: {error}.",
                textVi = ok ? "Đã hoàn tất thao tác Ngân hàng Ngọc." : $"Từ chối thao tác Ngân hàng Ngọc: {error}.",
            }).ConfigureAwait(false);
    }
}
