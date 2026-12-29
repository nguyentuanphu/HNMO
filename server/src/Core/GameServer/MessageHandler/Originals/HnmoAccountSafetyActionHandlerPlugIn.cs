// <copyright file="HnmoAccountSafetyActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles account safety actions (F5:22) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAccountSafetyActionHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoAccountSafetyActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("77FCA130-51FA-444D-A918-C9D960204033")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoAccountSafetyActionHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x22;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 10, 10, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoAccountSafetyActionRef)packet.Span;
        if (HnmoF5HandlerGuards.GetFeature<AccountSafetyPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        var storage = request.Vault ? "vault" : "inventory";
        bool ok;
        string message;
        switch (request.Action)
        {
            case HnmoAccountSafetyAction.HnmoAccountSafetyActionType.EnterPin:
                if (!HnmoF5HandlerGuards.TryFormatPin(request.Pin, out var enterPin))
                {
                    return;
                }

                ok = plugIn.TryUnlockSession(sender, enterPin, out message);
                break;
            case HnmoAccountSafetyAction.HnmoAccountSafetyActionType.LockItem:
                ok = plugIn.TryLockItem(sender, storage, request.Slot, string.Empty, out message);
                break;
            case HnmoAccountSafetyAction.HnmoAccountSafetyActionType.UnlockItem:
                if (!HnmoF5HandlerGuards.TryFormatPin(request.Pin, out var unlockPin))
                {
                    return;
                }

                ok = plugIn.TryUnlockItem(sender, storage, request.Slot, unlockPin, out message);
                break;
            default:
                ok = false;
                message = sender.GetText("Unsupported account safety action.", "Thao tác bảo vệ tài khoản không được hỗ trợ.");
                break;
        }

        await plugIn.SendStateAsync(sender, true, new { ok, message }).ConfigureAwait(false);
    }
}
