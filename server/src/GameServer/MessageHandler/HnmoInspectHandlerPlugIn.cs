// <copyright file="HnmoInspectHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Handles in-game Equipment Inspect requests (<c>F5 7D</c>) over the authenticated game socket
/// across all four realms (Season 6.3, Season 9, Arena, Classic 0.97d), backed by <see cref="PlayerInspectService"/>.
/// Always sends a bounded JSON response (never silent on disabled, hidden, or out-of-range).
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.HnmoInspectHandlerPlugIn_Name), Description = nameof(Properties.PlugInResources.HnmoInspectHandlerPlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("D7A4E219-3B85-4C12-9A67-8F02E4C9B17D")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoInspectHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request and server-to-client response subcode (<c>F5 7D</c>).</summary>
    public const byte SubCode = 0x7D;

    /// <summary>Maximum accepted request JSON payload length in bytes.</summary>
    public const int MaxRequestBytes = 256;

    /// <summary>Maximum target character name length.</summary>
    public const int MaxTargetNameLength = 16;

    /// <summary>Maximum serialized response JSON payload length in bytes.</summary>
    public const int MaxResponseBytes = 16384;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 4, perSecond: 0.5);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null)
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            await SendJsonAsync(player, new
            {
                schemaVersion = 1,
                status = "rate_limited",
                message = isVi ? "Bạn thao tác quá nhanh. Vui lòng đợi một lát." : "Too many requests. Please wait a moment.",
                character = (object?)null,
                slots = Array.Empty<object>(),
            }).ConfigureAwait(false);
            return;
        }

        var payloadBytes = ExtractPayloadBytes(packet.Span);
        if (payloadBytes.Length > MaxRequestBytes)
        {
            await SendJsonAsync(player, new
            {
                schemaVersion = 1,
                status = "request_too_large",
                message = (string?)null,
                character = (object?)null,
                slots = Array.Empty<object>(),
            }).ConfigureAwait(false);
            return;
        }

        var jsonText = payloadBytes.Length > 0 ? Encoding.UTF8.GetString(payloadBytes).TrimEnd('\0') : string.Empty;

        string targetName = string.Empty;
        string lang = "en";
        if (!string.IsNullOrWhiteSpace(jsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("targetName", out var targetEl) && targetEl.ValueKind == JsonValueKind.String)
                    {
                        targetName = (targetEl.GetString() ?? string.Empty).Trim();
                    }

                    if (doc.RootElement.TryGetProperty("lang", out var langEl) && langEl.ValueKind == JsonValueKind.String)
                    {
                        var rawLang = (langEl.GetString() ?? "en").Trim().ToLowerInvariant();
                        lang = rawLang == "vi" ? "vi" : "en";
                    }
                }
            }
            catch (JsonException)
            {
                targetName = string.Empty;
            }
        }

        if (targetName.Length > MaxTargetNameLength)
        {
            targetName = targetName[..MaxTargetNameLength];
        }

        var realmKey = ResolveRealmKey();
        var world = new GameContextInspectWorldProvider(player.GameContext, realmKey);
        var service = new PlayerInspectService(world, HnmoInspectPrivacyHandlerPlugIn.ResolvePrivacyStore());
        var accountKey = player.Account?.LoginName ?? player.SelectedCharacter.Id.ToString("N");

        var outcome = await service.InspectAsync(
            realmKey,
            accountKey,
            player.SelectedCharacter.Name,
            targetName,
            lang).ConfigureAwait(false);

        if (outcome.StatusCode == 200 && outcome.Payload is not null)
        {
            await SendJsonAsync(player, outcome.Payload).ConfigureAwait(false);
            return;
        }

        var statusCode = outcome.ErrorPayload?.Error ?? "not_found_or_out_of_range";
        await SendJsonAsync(player, new
        {
            schemaVersion = 1,
            status = statusCode,
            message = (string?)null,
            character = (object?)null,
            slots = Array.Empty<object>(),
        }).ConfigureAwait(false);
    }

    internal static string ResolveRealmKey()
    {
        return string.IsNullOrWhiteSpace(HnmoSeasonInstance.Current)
            ? (ClassicRules.Active ? "classic" : "s6")
            : HnmoSeasonInstance.Current.Trim().ToLowerInvariant();
    }

    internal static async ValueTask SendJsonAsync(Player player, object payload)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        if (jsonBytes.Length > MaxResponseBytes)
        {
            jsonBytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"status\":\"not_found_or_out_of_range\",\"character\":null,\"slots\":[]}");
        }

        var totalLength = 5 + jsonBytes.Length;
        var buffer = new byte[totalLength];
        buffer[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1, 2), (ushort)totalLength);
        buffer[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        buffer[4] = SubCode;
        jsonBytes.CopyTo(buffer, 5);

        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(buffer).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets.
        }
    }

    private static ReadOnlySpan<byte> ExtractPayloadBytes(ReadOnlySpan<byte> span)
    {
        var payloadStart = span.Length >= 4 && (span[0] == 0xC1 || span[0] == 0xC3)
            ? 4
            : span.Length >= 5 && (span[0] == 0xC2 || span[0] == 0xC4)
                ? 5
                : span.Length;
        return payloadStart < span.Length ? span[payloadStart..] : ReadOnlySpan<byte>.Empty;
    }

    internal sealed class GameContextInspectWorldProvider : IInspectWorldProvider
    {
        private readonly IGameContext _context;
        private readonly string _realmKey;

        public GameContextInspectWorldProvider(IGameContext context, string realmKey)
        {
            this._context = context;
            this._realmKey = realmKey;
        }

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default)
        {
            if (this._context.GetPlayerByCharacterName(characterName) is { SelectedCharacter: not null } candidate)
            {
                return ValueTask.FromResult<InspectPlayerSnapshot?>(BuildSnapshot(candidate, this._realmKey));
            }

            return ValueTask.FromResult<InspectPlayerSnapshot?>(null);
        }

        public async ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default)
        {
            var players = await this._context.GetPlayersAsync().ConfigureAwait(false);
            foreach (var candidate in players)
            {
                var key = candidate.Account?.LoginName ?? candidate.SelectedCharacter?.Id.ToString("N");
                if (candidate.SelectedCharacter is not null
                    && string.Equals(key, accountKey, StringComparison.OrdinalIgnoreCase))
                {
                    return BuildSnapshot(candidate, this._realmKey);
                }
            }

            return null;
        }

        private static InspectPlayerSnapshot BuildSnapshot(Player p, string realmKey)
        {
            var ch = p.SelectedCharacter!;
            var equipped = new Dictionary<int, InspectEquippedItem>();
            if (p.Inventory is not null)
            {
                for (byte slot = 0; slot < PlayerInspectService.SlotKeys.Count; slot++)
                {
                    var item = p.Inventory.GetItem(slot);
                    if (item?.Definition is not null)
                    {
                        equipped[slot] = InspectItemExtractor.Extract(item);
                    }
                }
            }

            return new InspectPlayerSnapshot
            {
                RealmKey = realmKey,
                AccountKey = p.Account?.LoginName ?? ch.Id.ToString("N"),
                CharacterName = ch.Name ?? string.Empty,
                ClassNumber = (byte)(ch.CharacterClass?.Number ?? 0),
                Level = p.Attributes is not null ? (int)p.Attributes[HNMO.GameLogic.Attributes.Stats.Level] : 1,
                ResetCount = p.Attributes is not null ? (int)p.Attributes[HNMO.GameLogic.Attributes.Stats.Resets] : 0,
                MasterResetCount = 0,
                GuildName = p.GuildStatus?.GuildId != null ? p.GuildStatus.GuildId.ToString() : null,
                MapId = p.CurrentMap?.Definition?.Number ?? -1,
                PositionX = p.Position.X,
                PositionY = p.Position.Y,
                IsGameMaster = ch.CharacterStatus == HNMO.DataModel.Entities.CharacterStatus.GameMaster,
                EquippedSlots = equipped,
            };
        }
    }
}
