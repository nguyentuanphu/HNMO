// <copyright file="ChatCommandGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Packet handler for the messages about chat commands (0xF5 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatCommandGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatCommandGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2F1B5B26-2E22-4E7D-9C8B-1C6E5B7A9D40")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
internal class ChatCommandGroupHandlerPlugIn : GroupPacketHandlerPlugIn
{
    /// <summary>
    /// The group key. It's the <see cref="ChatCommandListRequest.Code"/>, which can't be
    /// used here directly because it's not a compile time constant.
    /// </summary>
    internal const byte GroupKey = 0xF5;

    /// <summary>Shared by every game server of the process: a player is on one at a time.</summary>
    private static readonly HnmoPacketRateLimiter RateLimiter = new();

    private const string ArenaGiftBoxUnavailableJson = """{"letters":[],"offset":0,"hasMore":false,"status":"ArenaUnavailable"}""";

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatCommandGroupHandlerPlugIn" /> class.
    /// </summary>
    /// <param name="clientVersionProvider">The client version provider.</param>
    /// <param name="manager">The manager.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public ChatCommandGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
        : base(clientVersionProvider, manager, loggerFactory)
    {
    }

    /// <inheritdoc/>
    public override bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public override byte Key => GroupKey;

    /// <inheritdoc/>
    /// <remarks>
    /// While a trade or a crafting dialog is open, the player's inventory and money have a backup which is put
    /// back when the trade is cancelled or the connection ends. An HNMO feature which takes items or money in
    /// that time (market, jewel bank, escrow, mounts, ...) would keep what it gave while the backup returns what
    /// it took. So none of HNMO's own messages (sub codes 2 and up) are handled until the dialog is closed.
    /// </remarks>
    public override async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        const byte firstHnmoSubCode = 2;
        var subTypeIndex = packet.Span[0] % 2 == 1 ? 3 : 4;
        var isHnmoPacket = packet.Length > subTypeIndex && packet.Span[subTypeIndex] >= firstHnmoSubCode;
        if (isHnmoPacket && player.BackupInventory is not null)
        {
            return;
        }

        // The Arena keeps one HNMO window, its own travel window (GameLogic.PlugIns.Arena.ArenaRules).
        if (isHnmoPacket && IsDroppedByArena(player, packet.Span[subTypeIndex], GameLogic.PlugIns.Arena.ArenaRules.Active))
        {
            if (packet.Span[subTypeIndex] == HnmoGiftBoxRequest.SubCode)
            {
                await TryReplyGiftBoxUnavailableAsync(player, packet).ConfigureAwait(false);
            }

            return;
        }

        if (isHnmoPacket && !RateLimiter.TryTake(player))
        {
            return;
        }

        await base.HandlePacketAsync(player, packet).ConfigureAwait(false);
    }

    /// <summary>
    /// Tells whether the Arena drops an HNMO message, and logs each dropped one (Debug) so a wrongly refused message isn't silent.
    /// </summary>
    /// <param name="player">The player (possibly not logged in yet).</param>
    /// <param name="subCode">The F5 sub code.</param>
    /// <param name="arena">Whether the program is the Arena.</param>
    /// <returns><c>true</c>, if the message is dropped.</returns>
    internal static bool IsDroppedByArena(Player player, byte subCode, bool arena)
    {
        if (GameLogic.PlugIns.Arena.ArenaRules.AllowsHnmoMessage(subCode, arena))
        {
            return false;
        }

        if (player.Logger.IsEnabled(LogLevel.Debug))
        {
            player.Logger.LogDebug("The Arena dropped the HNMO message F5 {SubCode:X2}.", subCode);
        }

        return true;
    }

    /// <summary>
    /// Answers a dropped Arena gift box request (<c>F5 27</c>) with a correlated unavailable state instead of hanging the client.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="packet">The raw <c>F5 27</c> packet.</param>
    /// <returns><c>true</c>, if a reply was sent.</returns>
    internal static async ValueTask<bool> TryReplyGiftBoxUnavailableAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length is < 10 or > 255 || player.Account is null || player.SelectedCharacter is null)
        {
            return false;
        }

        var requestId = new HnmoGiftBoxRequest(packet).RequestId;
        if (requestId == 0)
        {
            return false;
        }

        await player.InvokeViewPlugInAsync<IHnmoGiftBoxViewPlugIn>(view => view.ShowGiftBoxAsync(requestId, ArenaGiftBoxUnavailableJson)).ConfigureAwait(false);
        return true;
    }
}
