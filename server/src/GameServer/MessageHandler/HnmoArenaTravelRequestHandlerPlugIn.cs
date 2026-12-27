// <copyright file="HnmoArenaTravelRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles <see cref="HnmoArenaTravelRequest"/> (<c>F5 52</c>): tells whether this server is the HNMO Arena and, for
/// travel, gives a one-time login ticket (kept in the shared database, so the Arena or the player's home server takes
/// it). The web client then logs in on the other side with it; nothing of the character goes along.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D4B71E2A-5C96-4F83-9E0B-6A3F8C1D7E25")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoArenaTravelRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoArenaTravelRequest.SubCode;

    /// <summary>Writes the answer which the web and the desktop game read.</summary>
    /// <param name="inArena">Whether this server is the Arena.</param>
    /// <param name="account">The player's login name.</param>
    /// <param name="ticket">The one-time login ticket; empty unless the player travels.</param>
    /// <param name="message">What happened, in the player's language.</param>
    /// <param name="ranked">The state of the ranked duels.</param>
    /// <param name="team">The state of the team battles.</param>
    /// <param name="royale">The state of the battle royale.</param>
    /// <param name="guildWar">The state of the guild war.</param>
    /// <param name="shop">The state of the Arena points shop (home servers only).</param>
    /// <returns>The JSON.</returns>
    internal static string WriteState(bool inArena, string account, string ticket, string? message, object? ranked, object? team, object? royale, object? guildWar, object? shop) =>
        JsonSerializer.Serialize(new { inArena, account, ticket, message, ranked, team, royale, guildWar, shop });

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 5)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        if (player.SelectedCharacter is null || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var request = new HnmoArenaTravelRequest(packet);
        if (request.Action == 4 && packet.Length < HnmoArenaTravelRequest.Length)
        {
            return;
        }

        var vi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        var inArena = HnmoSeasonInstance.IsArena;
        string ticket = string.Empty;
        string? message = null;
        if (request.Action == 1)
        {
            if (Persistence.SharedLoginTicketStore.Current is not { } shared)
            {
                message = vi ? "Đấu trường chưa mở trên máy chủ này." : "The Arena isn't available on this server.";
            }
            else
            {
                (ticket, _) = await WebLoginTicketStore.Shared.IssueAsync(login, shared).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
                message = inArena
                    ? (vi ? "Đang về máy chủ của bạn..." : "Going back to your server...")
                    : (vi ? "Đang tới Đấu trường..." : "Going to the Arena...");
            }
        }

        var arena = inArena ? GameLogic.PlugIns.Arena.ArenaPlugIn.Get(player.GameContext) : null;
        if (arena is not null && request.Action is 2 or 3)
        {
            var (en, viText) = request.Action == 2
                ? arena.Duels.Join(player)
                : (arena.Duels.Leave(player) ? ("You left the 1v1 queue.", "Bạn đã rời hàng chờ 1v1.") : ("You weren't in the 1v1 queue.", "Bạn không ở trong hàng chờ 1v1."));
            message = vi ? viText : en;
        }

        if (arena is not null && request.Action is 5 or 6)
        {
            var (en, viText) = request.Action == 5
                ? arena.Teams.Join(player)
                : (arena.Teams.Leave(player) ? ("You left the team battle queue.", "Bạn đã rời hàng chờ đấu đội.") : ("You weren't in the team battle queue.", "Bạn không ở trong hàng chờ đấu đội."));
            message = vi ? viText : en;
        }

        if (arena is not null && request.Action is 7 or 8)
        {
            var (en, viText) = request.Action == 7
                ? arena.Royale.Join(player)
                : (arena.Royale.Leave(player) ? ("You're off the battle royale list.", "Bạn đã huỷ đăng ký đấu sinh tồn.") : ("You weren't signed up.", "Bạn chưa đăng ký."));
            message = vi ? viText : en;
        }

        if (arena is not null && request.Action is 9 or 10)
        {
            var (en, viText) = request.Action == 9
                ? arena.GuildWar.Join(player)
                : (arena.GuildWar.Leave(player) ? ("You're off the guild war list.", "Bạn đã huỷ đăng ký bang chiến.") : ("You weren't signed up.", "Bạn chưa đăng ký."));
            message = vi ? viText : en;
        }

        var shop = inArena ? null : GameLogic.PlugIns.Arena.ArenaShopPlugIn.Get(player.GameContext);
        if (shop is not null && request.Action == 4)
        {
            var (en, viText) = await shop.BuyAsync(player, request.Index).ConfigureAwait(false);
            message = vi ? viText : en;
        }

        var json = WriteState(inArena, login, ticket, message, arena?.Duels.StateOf(player), arena?.Teams.StateOf(player), arena?.Royale.StateOf(player), arena?.GuildWar.StateOf(player), shop?.StateOf(player));
        await player.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(p => p.ShowArenaTravelAsync(json)).ConfigureAwait(false);
    }
}
