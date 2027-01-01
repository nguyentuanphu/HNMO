// <copyright file="EscrowChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/escrow [status|cancel &lt;id&gt;|claim]</c> (EN/VI chat command, zero new wire opcodes).</summary>
[Guid("7B2E4C91-5D1A-4F83-9C64-2A8E0B7D3F51")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EscrowChatCommandPlugIn_Name), Description = nameof(PlugInResources.EscrowChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EscrowChatCommandArgs))]
public class EscrowChatCommandPlugIn : ChatCommandPlugInBase<EscrowChatCommandArgs>
{
    private const string Command = "/escrow";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EscrowChatCommandArgs arguments)
    {
        if (EscrowContractsPlugIn.Find(player.GameContext) is not { } plugIn || plugIn.Configuration?.Enabled is not true)
        {
            player.ShowMessage(() => player.GetText("Escrow contracts are disabled.", "Hợp đồng ký gửi đang tắt."));
            return;
        }

        var login = player.Account?.LoginName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(login))
        {
            player.ShowMessage(() => player.GetText("You must be signed in.", "Bạn cần đăng nhập."));
            return;
        }

        var action = arguments.Action?.Trim().ToLowerInvariant() ?? "status";
        switch (action)
        {
            case "cancel":
                if (string.IsNullOrWhiteSpace(arguments.ContractId))
                {
                    player.ShowMessage(() => player.GetText("Usage: /escrow cancel <contractId>", "Cú pháp: /escrow cancel <maHopDong>"));
                    return;
                }

                var (ok, err, delivery) = plugIn.CancelContractOffline(arguments.ContractId, login, player.GameContext.Clock.UtcNow);
                if (!ok)
                {
                    player.ShowMessage(() => player.GetText($"Cannot cancel contract ({err}).", $"Không thể hủy hợp đồng ({err})."));
                    return;
                }

                player.ShowMessage(() => player.GetText(
                    delivery?.PromptEn ?? EscrowContractsPlugIn.OfflineCancelPromptEn,
                    delivery?.PromptVi ?? EscrowContractsPlugIn.OfflineCancelPromptVi));
                return;

            case "claim":
                var claimed = await plugIn.ClaimOwedDeliveriesAsync(player).ConfigureAwait(false);
                player.ShowMessage(() => claimed > 0
                    ? player.GetText($"Claimed {claimed} owed escrow delivery(s).", $"Đã nhận {claimed} lượt trả đồ/Zen ký gửi.")
                    : player.GetText("No claimable Zen deliveries found (items/jewels stay queued safely).", "Không có Zen ký gửi nào có thể nhận lúc này (vật phẩm/ngọc vẫn được giữ an toàn)."));
                return;

            default:
                var accountView = plugIn.BuildAccountView(login);
                player.ShowMessage(() => player.GetText(
                    $"Escrow: {accountView.Contracts.Count} contract(s), {accountView.OwedDeliveries.Count} owed delivery(s).",
                    $"Ký gửi: {accountView.Contracts.Count} hợp đồng, {accountView.OwedDeliveries.Count} lượt chờ nhận."));
                return;
        }
    }
}
