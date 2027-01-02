// <copyright file="HnmoLiveEventTicketRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles <c>F5 8B</c>: issues a short-lived scoped ticket bound to the logged-in account, server id, and season
/// so the desktop game client can redeem a website session cookie for live events viewing (<c>C2 F5 8C</c>).
/// Tickets are never logged or written to disk.
/// </summary>
[PlugIn]
[Display(Name = "HNMO live event ticket request handler", Description = "Issues a short-lived scoped desktop ticket for live events viewing.")]
[Guid("F58B8C01-3A4D-4E91-9B2E-7C1D8E4A5F8B")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoLiveEventTicketRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client -&gt; Server request subcode (<c>F5 8B</c>).</summary>
    public const byte RequestSubCode = 0x8B;

    /// <summary>Server -&gt; Client response subcode (<c>C2 F5 8C</c>).</summary>
    public const byte ResponseSubCode = 0x8C;

    /// <summary>Ticket lifetime in seconds.</summary>
    public const int TicketLifetimeSeconds = 60;

    /// <summary>Hub feature gate key for live events viewing.</summary>
    public const string FeatureKey = "ultimate-autoplay:live-view";

    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 6, perSecond: 1.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => RequestSubCode;

    /// <summary>Optional override for checking whether live view is enabled (used by tests).</summary>
    internal Func<bool>? IsEnabledOverride { get; set; }

    /// <summary>Optional override for resolving the current season identifier (used by tests).</summary>
    internal Func<string>? SeasonProviderOverride { get; set; }

    /// <summary>Optional override for resolving the game server identifier (used by tests).</summary>
    internal Func<Player, string>? ServerIdProviderOverride { get; set; }

    /// <summary>Optional override for the ticket store (used by tests).</summary>
    internal WebLoginTicketStore? TicketStoreOverride { get; set; }

    /// <summary>Optional override for the shared ticket store provider (used by tests).</summary>
    internal Func<Persistence.ISharedLoginTicketStore?>? SharedTicketStoreProviderOverride { get; set; }

    /// <summary>Optional override for sending the framed <c>C2 F5 8C</c> JSON reply (used by tests).</summary>
    internal Func<Player, string, ValueTask>? SendJsonOverride { get; set; }

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 4 || player.SelectedCharacter is null || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        var json = await this.BuildResponseJsonAsync(player, login).ConfigureAwait(false);
        if (this.SendJsonOverride is { } sendOverride)
        {
            await sendOverride(player, json).ConfigureAwait(false);
            return;
        }

        await SendJsonAsync(player, json).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the UTF-8 JSON reply for <c>C2 F5 8C</c>. Never issues a ticket when live view is disabled.
    /// </summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="login">The authenticated account login name.</param>
    /// <returns>The serialized JSON payload.</returns>
    internal async ValueTask<string> BuildResponseJsonAsync(Player player, string login)
    {
        var enabled = this.IsEnabledOverride is { } check
            ? check()
            : HubFeatureGate.Default.IsFeatureAllowed(FeatureKey)
                && LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().Enabled;

        if (!enabled)
        {
            return JsonSerializer.Serialize(new { ok = false, error = "disabled" });
        }

        var season = this.SeasonProviderOverride?.Invoke() ?? HnmoSeasonInstance.Current;
        var serverId = this.ServerIdProviderOverride?.Invoke(player) ?? ResolveServerId(player);
        var store = this.TicketStoreOverride ?? WebLoginTicketStore.Shared;
        var shared = this.SharedTicketStoreProviderOverride is { } sp
            ? sp()
            : Persistence.SharedLoginTicketStore.Current;

        var (ticket, _) = await store
            .IssueScopedAsync(login, serverId, season, shared, TimeSpan.FromSeconds(TicketLifetimeSeconds))
            .ConfigureAwait(false);

        return JsonSerializer.Serialize(new
        {
            ok = true,
            loginName = login,
            ticket,
            serverId,
            season,
            expiresInSeconds = TicketLifetimeSeconds,
        });
    }

    /// <summary>Builds a <c>C2 &lt;lenHi&gt; &lt;lenLo&gt; F5 8C &lt;utf8 json&gt;</c> frame.</summary>
    /// <param name="json">The UTF-8 JSON payload.</param>
    /// <returns>The framed packet bytes, or empty if the payload exceeds <see cref="ushort.MaxValue"/>.</returns>
    internal static byte[] BuildResponseFrame(string json)
    {
        var jsonByteCount = Encoding.UTF8.GetByteCount(json);
        var totalLength = 5 + jsonByteCount;
        if (totalLength > ushort.MaxValue)
        {
            return [];
        }

        var frame = new byte[totalLength];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)totalLength);
        frame[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        frame[4] = ResponseSubCode;
        Encoding.UTF8.GetBytes(json, frame.AsSpan(5));
        return frame;
    }

    /// <summary>Resolves the server identifier from the player's game context.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The server id string.</returns>
    internal static string ResolveServerId(Player player)
    {
        if (player.GameContext is IGameServerContext gsCtx)
        {
            return gsCtx.Id.ToString(CultureInfo.InvariantCulture);
        }

        return "0";
    }

    private static async ValueTask SendJsonAsync(Player player, string json)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var frame = BuildResponseFrame(json);
        if (frame.Length == 0)
        {
            return;
        }

        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(frame).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets; never log ticket payloads.
        }
    }
}
