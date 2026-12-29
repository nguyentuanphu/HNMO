// <copyright file="CashShopPricesShownHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Handles <c>C1 D2:0E</c> client-reported cash-shop displayed price confirmations, strictly cross-checked against the server catalog.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopPricesShownHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopPricesShownHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00003-0000-4000-8000-000000000001")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopPricesShownHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <summary>The sub-code for client-reported displayed cash-shop prices.</summary>
    public const byte SubCode = 0x0E;

    private const int MaxEntries = 16;
    private const int EntryBytes = 12;

    private readonly HnmoPacketRateLimiter _limiter = new(10, 2.0);
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => false;

    /// <inheritdoc />
    protected override int MinimumLength => 5;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld
            || packet.Length < 5
            || packet.Length > HnmoF5HandlerGuards.MaxC1Length
            || !this._limiter.TryTake(player))
        {
            return default;
        }

        var span = packet.Span;
        var count = span[4];
        if (count == 0 || count > MaxEntries || packet.Length < 5 + (count * EntryBytes))
        {
            return default;
        }

        var entries = new (int PackageSequence, int PriceSequence, int Price)[count];
        for (var i = 0; i < count; i++)
        {
            var offset = 5 + (i * EntryBytes);
            entries[i] = (
                BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset + 4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset + 8, 4)));
        }

        var matched = this._actions.ConfirmShownPrices(player, entries);
        player.Logger.LogDebug("CashShop prices shown confirmed {Matched}/{Total} entries.", matched, entries.Length);
        return default;
    }
}
