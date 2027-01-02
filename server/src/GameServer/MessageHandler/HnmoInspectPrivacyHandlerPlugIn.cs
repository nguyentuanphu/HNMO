// <copyright file="HnmoInspectPrivacyHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.RemoteView;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Handles in-game Equipment Inspect privacy get/set requests (<c>F5 7E</c>) over the authenticated game socket
/// across all four realms, sharing <see cref="SharedPrivacyStore"/> with <see cref="HnmoInspectHandlerPlugIn"/>.
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.HnmoInspectPrivacyHandlerPlugIn_Name), Description = nameof(Properties.PlugInResources.HnmoInspectPrivacyHandlerPlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("E2B91C43-5A74-4D08-B621-9C4E1A73F57E")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoInspectPrivacyHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request and server-to-client response subcode (<c>F5 7E</c>).</summary>
    public const byte SubCode = 0x7E;

    /// <summary>Maximum accepted request JSON payload length in bytes.</summary>
    public const int MaxRequestBytes = 256;

    /// <summary>Resolves the shared persistent state-row privacy store (same backend as the web endpoint).</summary>
    public static IPlayerInspectPrivacyStore ResolvePrivacyStore()
    {
        var statePath = System.IO.Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(statePath);
        return new StateRowPlayerInspectPrivacyStore(backend);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 8, perSecond: 2.0);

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

        var realmKey = HnmoInspectHandlerPlugIn.ResolveRealmKey();
        var accountKey = player.Account?.LoginName ?? player.SelectedCharacter.Id.ToString("N");
        var characterName = player.SelectedCharacter.Name ?? string.Empty;
        var privacyStore = ResolvePrivacyStore();

        if (!RateLimiter.TryTake(player))
        {
            await SendPrivacyJsonAsync(player, new
            {
                ok = false,
                error = "rate_limited",
                hideEquipment = privacyStore.GetHideEquipment(realmKey, accountKey, characterName),
            }).ConfigureAwait(false);
            return;
        }

        var payloadBytes = ExtractPayloadBytes(packet.Span);
        if (payloadBytes.Length > MaxRequestBytes)
        {
            await SendPrivacyJsonAsync(player, new
            {
                ok = false,
                error = "request_too_large",
                hideEquipment = privacyStore.GetHideEquipment(realmKey, accountKey, characterName),
            }).ConfigureAwait(false);
            return;
        }

        var jsonText = payloadBytes.Length > 0 ? Encoding.UTF8.GetString(payloadBytes).TrimEnd('\0') : string.Empty;

        var action = "get";
        var hideEquipment = false;
        var applyToAccount = false;

        if (!string.IsNullOrWhiteSpace(jsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("action", out var actEl) && actEl.ValueKind == JsonValueKind.String)
                    {
                        action = (actEl.GetString() ?? "get").Trim().ToLowerInvariant();
                    }

                    if (doc.RootElement.TryGetProperty("hideEquipment", out var hideEl) && (hideEl.ValueKind == JsonValueKind.True || hideEl.ValueKind == JsonValueKind.False))
                    {
                        hideEquipment = hideEl.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("applyToAccount", out var accEl) && (accEl.ValueKind == JsonValueKind.True || accEl.ValueKind == JsonValueKind.False))
                    {
                        applyToAccount = accEl.GetBoolean();
                    }
                }
            }
            catch (JsonException)
            {
                action = "get";
            }
        }

        var world = new HnmoInspectHandlerPlugIn.GameContextInspectWorldProvider(player.GameContext, realmKey);
        var service = new PlayerInspectService(world, privacyStore);

        if (string.Equals(action, "set", StringComparison.Ordinal))
        {
            var outcome = service.SetPrivacy(
                new InspectPrivacyDto
                {
                    RealmKey = realmKey,
                    CharacterName = characterName,
                    HideEquipment = hideEquipment,
                    ApplyToAccount = applyToAccount,
                },
                accountKey);
            if (outcome.StatusCode == 200 && outcome.Payload is not null)
            {
                await SendPrivacyJsonAsync(player, new
                {
                    ok = true,
                    hideEquipment = outcome.Payload.HideEquipment,
                    applyToAccount = outcome.Payload.ApplyToAccount,
                }).ConfigureAwait(false);
                return;
            }

            var current = privacyStore.GetHideEquipment(realmKey, accountKey, characterName);
            await SendPrivacyJsonAsync(player, new
            {
                ok = false,
                error = outcome.ErrorPayload?.Error ?? "feature_disabled",
                hideEquipment = current,
            }).ConfigureAwait(false);
            return;
        }

        var saved = privacyStore.GetHideEquipment(realmKey, accountKey, characterName);
        await SendPrivacyJsonAsync(player, new
        {
            ok = true,
            hideEquipment = saved,
            applyToAccount = privacyStore.GetApplyToAccount(realmKey, accountKey),
        }).ConfigureAwait(false);
    }

    internal static async ValueTask SendPrivacyJsonAsync(Player player, object payload)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        var totalLength = 5 + jsonBytes.Length;
        if (totalLength > 1024)
        {
            return;
        }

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
}
