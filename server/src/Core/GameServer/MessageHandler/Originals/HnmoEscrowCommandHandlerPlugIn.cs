// <copyright file="HnmoEscrowCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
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

        if (request.Action == ActionState)
        {
            await plugIn.SendStateAsync(sender).ConfigureAwait(false);
            return;
        }

        var cfg = plugIn.Configuration ?? new EscrowConfiguration();
        var payloadText = request.Payload.Trim();
        var login = sender.Account?.LoginName ?? string.Empty;

        if (request.Action == ActionCreate)
        {
            await CreateContractAsync(sender, plugIn, cfg, login, payloadText).ConfigureAwait(false);
            return;
        }

        var contractId = ExtractContractId(payloadText);
        var state = plugIn.StateStore.Read<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey);
        var contract = state?.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId, StringComparison.Ordinal));
        var isSeller = contract is not null && string.Equals(contract.SellerLogin, login, StringComparison.OrdinalIgnoreCase);
        var isBuyer = contract is not null && string.Equals(contract.BuyerLogin, login, StringComparison.OrdinalIgnoreCase);
        if (contract is null || (!isSeller && !isBuyer))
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
            case ActionBuy:
                if (!isBuyer || isSeller || contract.Status != EscrowContractsPlugIn.EscrowContractStatus.Pending)
                {
                    ok = false;
                    noticeEn = "Only the designated buyer can pay a pending contract.";
                    noticeVi = "Chỉ người mua được chỉ định mới có thể thanh toán hợp đồng đang chờ.";
                    break;
                }

                var paid = await plugIn.TransitionWithPlayerLockAsync(sender, contractId, (c, now) =>
                {
                    if (c.Status != EscrowContractsPlugIn.EscrowContractStatus.Pending
                        || !string.Equals(c.BuyerLogin, login, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    c.PaidUtc ??= now.ToUniversalTime();
                    c.Status = EscrowContractsPlugIn.EscrowContractStatus.Paid;
                    return true;
                }).ConfigureAwait(false);
                ok = paid is not null && paid.Status == EscrowContractsPlugIn.EscrowContractStatus.Paid;
                noticeEn = ok ? "Contract marked as paid." : "Could not update contract.";
                noticeVi = ok ? "Đã đánh dấu hợp đồng đã thanh toán." : "Không thể cập nhật hợp đồng.";
                break;

            case ActionCancel:
                if (contract.Status != EscrowContractsPlugIn.EscrowContractStatus.Pending)
                {
                    ok = false;
                    noticeEn = "Only pending contracts can be cancelled.";
                    noticeVi = "Chỉ có thể hủy hợp đồng đang chờ.";
                    break;
                }

                var cancelled = false;
                plugIn.StateStore.Update<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey, existing =>
                {
                    var cur = existing ?? new EscrowContractsPlugIn.EscrowState();
                    if (cur.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId, StringComparison.Ordinal)) is { Status: EscrowContractsPlugIn.EscrowContractStatus.Pending } target)
                    {
                        cur.OpenContracts.Remove(target);
                        target.Status = EscrowContractsPlugIn.EscrowContractStatus.Resolved;
                        target.ResolvedUtc = sender.GameContext.Clock.UtcNow;
                        target.ResolutionNote = "cancelled";
                        cur.HistoryContracts.Insert(0, target);
                        cancelled = true;
                    }

                    return cur;
                });
                ok = cancelled;
                noticeEn = ok ? "Contract cancelled." : "Could not cancel contract.";
                noticeVi = ok ? "Đã hủy hợp đồng." : "Không thể hủy hợp đồng.";
                break;

            case ActionClaim:
                // Never allow a buyer (or anyone) to release an unpaid contract.
                if (contract.Status is not (EscrowContractsPlugIn.EscrowContractStatus.Paid or EscrowContractsPlugIn.EscrowContractStatus.Held or EscrowContractsPlugIn.EscrowContractStatus.Released))
                {
                    ok = false;
                    noticeEn = "Unpaid contracts cannot be released.";
                    noticeVi = "Không thể giải phóng hợp đồng chưa thanh toán.";
                    break;
                }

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

    private static string ExtractContractId(string payload)
    {
        if (payload.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                {
                    return idProp.GetString()?.Trim() ?? string.Empty;
                }

                if (doc.RootElement.TryGetProperty("contractId", out var cidProp) && cidProp.ValueKind == JsonValueKind.String)
                {
                    return cidProp.GetString()?.Trim() ?? string.Empty;
                }
            }
            catch (JsonException)
            {
                return string.Empty;
            }
        }

        return payload;
    }

    private static async ValueTask CreateContractAsync(Player sender, EscrowContractsPlugIn plugIn, EscrowConfiguration cfg, string sellerLogin, string payloadText)
    {
        if (!cfg.Enabled || string.IsNullOrWhiteSpace(sellerLogin))
        {
            await plugIn.SendStateAsync(sender, noticeEn: "Escrow is disabled.", noticeVi: "Hệ thống ký quỹ đang tắt.", isError: true).ConfigureAwait(false);
            return;
        }

        string? buyerLogin = null;
        string currency = "Zen";
        long price = 0;
        if (payloadText.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(payloadText);
                var root = doc.RootElement;
                if (root.TryGetProperty("buyerLogin", out var buyerProp) && buyerProp.ValueKind == JsonValueKind.String)
                {
                    buyerLogin = buyerProp.GetString()?.Trim();
                }

                if (root.TryGetProperty("currency", out var currProp) && currProp.ValueKind == JsonValueKind.String)
                {
                    currency = currProp.GetString()?.Trim() ?? "Zen";
                }

                if (root.TryGetProperty("price", out var priceProp) && priceProp.TryGetInt64(out var parsedPrice))
                {
                    price = parsedPrice;
                }
            }
            catch (JsonException)
            {
                await plugIn.SendStateAsync(sender, noticeEn: "Invalid escrow payload.", noticeVi: "Dữ liệu ký quỹ không hợp lệ.", isError: true).ConfigureAwait(false);
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(buyerLogin) || string.Equals(buyerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase) || price <= 0)
        {
            await plugIn.SendStateAsync(sender, noticeEn: "Invalid buyer or price.", noticeVi: "Người mua hoặc giá không hợp lệ.", isError: true).ConfigureAwait(false);
            return;
        }

        var now = sender.GameContext.Clock.UtcNow;
        plugIn.StateStore.Update<EscrowContractsPlugIn.EscrowState>(cfg.FileName, EscrowContractsPlugIn.SectionKey, existing =>
        {
            var cur = existing ?? new EscrowContractsPlugIn.EscrowState();
            cur.OpenContracts.Add(new EscrowContractsPlugIn.EscrowContract
            {
                SellerLogin = sellerLogin,
                BuyerLogin = buyerLogin,
                Currency = currency,
                Price = price,
                CreatedUtc = now,
                DeadlineUtc = now.AddHours(24),
                Status = EscrowContractsPlugIn.EscrowContractStatus.Pending,
            });
            return cur;
        });

        await plugIn.SendStateAsync(sender, noticeEn: "Escrow contract created.", noticeVi: "Đã tạo hợp đồng ký quỹ.").ConfigureAwait(false);
    }
}
