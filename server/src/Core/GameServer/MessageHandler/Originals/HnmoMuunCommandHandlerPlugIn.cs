// <copyright file="HnmoMuunCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Muun;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:2B Muun commands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMuunCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMuunCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-00000000000B")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoMuunCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const int IntentGuidOffset = 6;
    private const int IntentPacketLength = IntentGuidOffset + 16;

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x2B;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 6)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        var plugIn = new FeaturePlugInContainer(sender.GameContext.PlugInManager).GetPlugIn<SeasonNineSystemsPlugIn>();
        if (plugIn is null || !plugIn.Muuns.IsEnabledFor(sender))
        {
            await sender.InvokeViewPlugInAsync<IHnmoMuunViewPlugIn>(
                x => x.ShowMuunAsync(SeasonNineSystemsPlugIn.CreateDisabledMuunPayload(), true)).ConfigureAwait(false);
            return;
        }

        var action = (MuunCommandAction)packet.Span[4];
        var slot = packet.Span[5];

        switch (action)
        {
            case MuunCommandAction.State:
                await plugIn.Muuns.SendStateAsync(sender, requested: true).ConfigureAwait(false);
                break;
            case MuunCommandAction.Equip:
                await plugIn.Muuns.EquipAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.Unequip:
                await plugIn.Muuns.UnequipAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.Evolve:
                await plugIn.Muuns.EvolveAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.Convert:
                await plugIn.Muuns.ConvertAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.LevelUp:
                await plugIn.Muuns.LevelUpAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.FeedDuplicate:
                await plugIn.Muuns.FeedDuplicateAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.Exchange:
                await plugIn.Muuns.ExchangeAsync(sender, slot).ConfigureAwait(false);
                break;
            case MuunCommandAction.ExchangeWithIntent:
                Guid? intentId = packet.Length >= IntentPacketLength
                    ? new Guid(packet.Span.Slice(IntentGuidOffset, 16))
                    : null;
                await plugIn.Muuns.ExchangeAsync(sender, slot, intentId).ConfigureAwait(false);
                break;
            default:
                await plugIn.Muuns.SendStateAsync(sender, requested: true, message: sender.GetText("Unknown Muun action.", "Thao tác Muun không hợp lệ."), ok: false).ConfigureAwait(false);
                break;
        }
    }
}
