// <copyright file="HnmoJewelBankCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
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
    internal const byte ActionState = 0;

    /// <summary>Action value depositing jewels from a specific slot/key into the bank.</summary>
    internal const byte ActionDeposit = 2;

    /// <summary>Action value depositing all eligible jewels from inventory into the bank.</summary>
    internal const byte ActionDepositAll = 3;

    /// <summary>Action value withdrawing jewels from the bank into inventory.</summary>
    internal const byte ActionWithdraw = 4;

    /// <summary>Action value clearing master skills via the configured fee rules.</summary>
    internal const byte ActionClearMaster = 5;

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

        if (request.Action == ActionState)
        {
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        if (request.Action == ActionClearMaster)
        {
            await new ClearMasterChatCommandPlugIn().HandleCommandAsync(sender, "/clearmaster").ConfigureAwait(false);
            await plugIn.SendStateAsync(sender, true).ConfigureAwait(false);
            return;
        }

        if (request.Action == ActionDepositAll)
        {
            await sender.RunPersistenceExclusiveAsync(async () =>
            {
                var deposited = await DepositAllEligibleAsync(sender, plugIn).ConfigureAwait(false);
                var depositAllOk = deposited > 0;
                await plugIn.SendStateAsync(
                    sender,
                    true,
                    new
                    {
                        ok = depositAllOk,
                        deposited,
                        error = depositAllOk ? string.Empty : "notEnoughJewels",
                        textEn = depositAllOk ? $"Deposited {deposited} jewel(s)." : "No eligible jewels to deposit.",
                        textVi = depositAllOk ? $"Đã gửi {deposited} ngọc." : "Không có ngọc hợp lệ để gửi.",
                    }).ConfigureAwait(false);
            }).ConfigureAwait(false);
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

        if (request.Action is not (ActionDeposit or ActionWithdraw))
        {
            await plugIn.SendStateAsync(sender, true, new { ok = false, error = "unsupportedAction", textEn = "Unsupported Jewel Bank action.", textVi = "Thao tác Ngân hàng Ngọc không được hỗ trợ." }).ConfigureAwait(false);
            return;
        }

        if (request.Amount == 0 || request.Amount > int.MaxValue)
        {
            await plugIn.SendStateAsync(sender, true, new { ok = false, error = "invalidAmount", textEn = "Invalid quantity.", textVi = "Số lượng không hợp lệ." }).ConfigureAwait(false);
            return;
        }

        var action = request.Action;
        var amount = (int)request.Amount;

        await sender.RunPersistenceExclusiveAsync(async () =>
        {
            bool ok;
            string error;
            if (action == ActionDeposit)
            {
                (ok, error) = await plugIn.DepositAsync(sender, key, amount, bound).ConfigureAwait(false);
            }
            else
            {
                (ok, error) = await plugIn.WithdrawAsync(sender, key, amount, bound).ConfigureAwait(false);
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
        }).ConfigureAwait(false);
    }

    private static async ValueTask<int> DepositAllEligibleAsync(Player player, JewelBankPlugIn plugIn)
    {
        if (player.Inventory is not { } inventory)
        {
            return 0;
        }

        var cfg = plugIn.Configuration ?? new JewelBankConfiguration();
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var total = 0;
        foreach (var jewelDef in cfg.Jewels.Where(j => j.Enabled))
        {
            foreach (var bound in new[] { false, true })
            {
                var available = inventory.Items
                    .Where(i => i.Definition?.Group == jewelDef.Group
                        && i.Definition?.Number == jewelDef.Number
                        && i.ExpiresAtUtc is null
                        && player.GameContext.Restrictions.IsBound(i) == bound
                        && (safety is null || !safety.IsItemLocked(player, i)))
                    .Sum(i => i.IsStackable() ? Math.Max(1, (int)i.Durability()) : 1);
                if (available > 0 && (await plugIn.DepositAsync(player, jewelDef.Key, available, bound).ConfigureAwait(false)).Success)
                {
                    total += available;
                }
            }
        }

        return total;
    }
}
