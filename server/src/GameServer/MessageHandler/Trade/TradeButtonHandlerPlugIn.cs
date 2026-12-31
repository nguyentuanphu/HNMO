// <copyright file="TradeButtonHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;
using TradeButtonState = HNMO.GameLogic.Views.Trade.TradeButtonState;

/// <summary>
/// Handles the trade button packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeButtonHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeButtonHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4e70bdec-c890-4e7d-93a9-1801f821f322")]
internal class TradeButtonHandlerPlugIn : IPacketHandlerPlugIn
{
    /// <summary>
    /// How long confirmations are refused after a change was dropped. Presses which were already on their way when the
    /// player's button was reset must not confirm the trade while the player sees an unconfirmed button. It's shorter
    /// than the time for which the clients lock the button after a reset (about 6 seconds), so it's not noticed.
    /// </summary>
    private const long RefuseAfterDropMilliseconds = 2_000;

    private static readonly HnmoPacketRateLimiter SharedRateLimiter = new(burst: 8, perSecond: 3.0);

    private static readonly ConditionalWeakTable<Player, StrongBox<long>> SharedRefusedUntil = new();

    private readonly TradeButtonAction _buttonAction = new();
    private readonly Func<long> _now;
    private readonly HnmoPacketRateLimiter _rateLimiter;
    private readonly ConditionalWeakTable<Player, StrongBox<long>> _refusedUntil;

    /// <summary>
    /// Initializes a new instance of the <see cref="TradeButtonHandlerPlugIn"/> class.
    /// </summary>
    public TradeButtonHandlerPlugIn()
    {
        this._now = static () => Environment.TickCount64;
        this._rateLimiter = SharedRateLimiter;
        this._refusedUntil = SharedRefusedUntil;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TradeButtonHandlerPlugIn"/> class with its own clock, for tests.
    /// </summary>
    /// <param name="now">The clock, in milliseconds.</param>
    internal TradeButtonHandlerPlugIn(Func<long> now)
    {
        this._now = now;
        this._rateLimiter = new HnmoPacketRateLimiter(now, burst: 8, perSecond: 3.0);
        this._refusedUntil = new();
    }

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => TradeButtonStateChange.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        var isDropped = !this._rateLimiter.TryTake(player);
        if (packet.Length < 4)
        {
            return;
        }

        TradeButtonStateChange message = packet;
        var state = (TradeButtonState)message.NewState;
        var now = this._now();
        var wasRefusing = this._refusedUntil.TryGetValue(player, out var refusedUntil) && now < refusedUntil.Value;
        if (isDropped || (wasRefusing && state == TradeButtonState.Checked))
        {
            this._refusedUntil.GetValue(player, static _ => new StrongBox<long>()).Value = now + RefuseAfterDropMilliseconds;
            if (!wasRefusing)
            {
                await player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi"
                    ? "Thao tác xác nhận giao dịch quá nhanh, vui lòng chờ một chút."
                    : "Too many trade confirm changes. Please wait a moment.").ConfigureAwait(false);
            }

            // The client already changed its own button, so both traders have to see the state which the server has.
            await this._buttonAction.WithdrawConfirmationsAsync(player).ConfigureAwait(false);
            return;
        }

        await this._buttonAction.TradeButtonChangedAsync(player, state).ConfigureAwait(false);
    }
}