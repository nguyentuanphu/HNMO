// <copyright file="HnmoEscrowCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles escrow contract commands (F5:4C) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoEscrowCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C9F34FB9-1D57-C84F-AF3C-41123D8C465C")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoEscrowCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action value requesting a state refresh.</summary>
    internal const byte ActionRequest = 1;

    /// <summary>Action value marking a contract as paid.</summary>
    internal const byte ActionMarkPaid = 2;

    /// <summary>Action value marking a contract as held.</summary>
    internal const byte ActionMarkHeld = 3;

    /// <summary>Action value releasing a contract idempotently.</summary>
    internal const byte ActionRelease = 4;

    /// <summary>Action value opening a dispute on a contract.</summary>
    internal const byte ActionOpenDispute = 5;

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

        if (HnmoF5HandlerGuards.GetFeature<EscrowContractsPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        if (request.Action is 0 or ActionRequest)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        var cfg = plugIn.Configuration ?? new EscrowConfiguration();
        var contractId = request.Payload.Trim();
        var login = sender.Account?.LoginName ?? string.Empty;
        var state = plugIn.StateStore.Read<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey);
        var contract = state?.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId, StringComparison.Ordinal));
        if (contract is null
            || (!string.Equals(contract.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(contract.BuyerLogin, login, StringComparison.OrdinalIgnoreCase)))
        {
            await plugIn.SendStateAsync(
                sender,
                noticeEn: "Escrow contract not found or not accessible.",
                noticeVi: "Không tìm thấy hợp đồng ký quỹ hoặc bạn không có quyền.",
                isError: true).ConfigureAwait(false);
            return;
        }

        bool ok;
        string noticeEn;
        string noticeVi;
        switch (request.Action)
        {
            case ActionMarkPaid:
                var paid = await plugIn.TransitionWithPlayerLockAsync(sender, contractId, (c, now) =>
                {
                    c.PaidUtc ??= now.ToUniversalTime();
                    if (c.Status == EscrowContractsPlugIn.EscrowContractStatus.Pending)
                    {
                        c.Status = EscrowContractsPlugIn.EscrowContractStatus.Paid;
                    }

                    return true;
                }).ConfigureAwait(false);
                ok = paid is not null;
                noticeEn = ok ? "Contract marked as paid." : "Could not update contract.";
                noticeVi = ok ? "Đã đánh dấu hợp đồng đã thanh toán." : "Không thể cập nhật hợp đồng.";
                break;
            case ActionMarkHeld:
                var held = await plugIn.TransitionWithPlayerLockAsync(sender, contractId, (c, now) =>
                {
                    c.HeldUtc ??= now.ToUniversalTime();
                    if (c.Status is EscrowContractsPlugIn.EscrowContractStatus.Pending or EscrowContractsPlugIn.EscrowContractStatus.Paid)
                    {
                        c.Status = EscrowContractsPlugIn.EscrowContractStatus.Held;
                    }

                    return true;
                }).ConfigureAwait(false);
                ok = held is not null;
                noticeEn = ok ? "Contract marked as held." : "Could not update contract.";
                noticeVi = ok ? "Đã đánh dấu hợp đồng đang tạm giữ." : "Không thể cập nhật hợp đồng.";
                break;
            case ActionRelease:
                var (released, newlyReleased) = plugIn.ReleaseIdempotent(contractId, sender.GameContext.Clock.UtcNow);
                ok = released is not null;
                noticeEn = ok ? (newlyReleased ? "Contract released." : "Contract was already released.") : "Could not release contract.";
                noticeVi = ok ? (newlyReleased ? "Đã giải phóng hợp đồng." : "Hợp đồng đã được giải phóng trước đó.") : "Không thể giải phóng hợp đồng.";
                break;
            case ActionOpenDispute:
                ok = plugIn.TryOpenDispute(contractId, sender.GameContext.Clock.UtcNow);
                noticeEn = ok ? "Dispute opened." : "Dispute window is closed or contract already settled.";
                noticeVi = ok ? "Đã mở tranh chấp." : "Đã hết hạn tranh chấp hoặc hợp đồng đã hoàn tất.";
                break;
            default:
                ok = false;
                noticeEn = "Unsupported escrow action.";
                noticeVi = "Thao tác ký quỹ không được hỗ trợ.";
                break;
        }

        await plugIn.SendStateAsync(sender, noticeEn: noticeEn, noticeVi: noticeVi, isError: !ok).ConfigureAwait(false);
    }
}
