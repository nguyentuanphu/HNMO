// <copyright file="HnmoItemStackCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles item stack commands (F5:50) from the client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoItemStackCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoItemStackCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BD36AA6C-CFEA-CC49-B192-7322103B8928")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoItemStackCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Action value requesting a state refresh.</summary>
    internal const byte ActionRequest = 1;

    /// <summary>Action value splitting a stack.</summary>
    internal const byte ActionSplit = 2;

    /// <summary>Action value unlocking a paid stack kind.</summary>
    internal const byte ActionUnlock = 3;

    /// <inheritdoc />
    public byte Key => 0x50;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 8, 255, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoItemStackCommandRef)packet.Span;
        if (!HnmoF5HandlerGuards.IsSafeText(request.Kind, HnmoF5HandlerGuards.MaxC1Length))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<ItemStacksPlugIn>(sender) is not { } plugIn)
        {
            return;
        }

        bool ok;
        string? message;
        switch (request.Action)
        {
            case 0 or ActionRequest:
                ok = true;
                message = null;
                break;
            case ActionSplit:
                (ok, message) = await plugIn.SplitAsync(sender, request.Storage, request.Slot, request.Count).ConfigureAwait(false);
                break;
            case ActionUnlock:
                (ok, message) = await plugIn.UnlockAsync(sender, request.Kind.Trim()).ConfigureAwait(false);
                break;
            default:
                ok = false;
                message = sender.GetText("Unsupported item stack action.", "Thao tác gộp vật phẩm không được hỗ trợ.");
                break;
        }

        var json = plugIn.BuildStateJson(sender, ok, message);
        await sender.InvokeViewPlugInAsync<IHnmoItemStackViewPlugIn>(x => x.ShowItemStacksAsync(json)).ConfigureAwait(false);
    }
}
