// <copyright file="HnmoAutoPlayPrefsHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.RemoteView;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles per-character Auto Play opt-in preferences (<c>C2 F5 84</c> request / <c>C2 F5 85</c> response).
/// Validates the stat split on arrival (non-negative, sum 100, no Command for classes without it) and persists
/// per character and season via <see cref="HumanLoopAutoPlayService"/>.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoAutoPlayPrefsHandlerPlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoAutoPlayPrefsHandlerPlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("E4B1A920-6C3D-4F81-9A02-7D3E5C8B14F2")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoAutoPlayPrefsHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request subcode (<c>F5 84</c>).</summary>
    public const byte RequestSubCode = 0x84;

    /// <summary>Server-to-client response subcode (<c>F5 85</c>).</summary>
    public const byte ResponseSubCode = 0x85;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 3.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => RequestSubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is not { } character || character.Id == Guid.Empty || !RateLimiter.TryTake(player))
        {
            return;
        }

        var json = ExtractJsonPayload(packet.Span);
        if (string.IsNullOrWhiteSpace(json))
        {
            await SendStateAsync(player, character.Id, ok: true, error: null).ConfigureAwait(false);
            return;
        }

        AutoPlayPrefsPayload? req;
        try
        {
            req = JsonSerializer.Deserialize<AutoPlayPrefsPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            await SendStateAsync(player, character.Id, ok: false, error: "invalid_json").ConfigureAwait(false);
            return;
        }

        if (req is null)
        {
            await SendStateAsync(player, character.Id, ok: false, error: "invalid_json").ConfigureAwait(false);
            return;
        }

        if (req.QueryOnly)
        {
            await SendStateAsync(player, character.Id, ok: true, error: null).ConfigureAwait(false);
            return;
        }

        StatAllocationSplit? savedSplit = null;
        var hasAnySplit = req.StrPercent != 0 || req.AgiPercent != 0 || req.VitPercent != 0 || req.EnePercent != 0 || req.CmdPercent != 0;
        if (req.AutoStatEnabled || hasAnySplit)
        {
            var candidate = new StatAllocationSplit(req.StrPercent, req.AgiPercent, req.VitPercent, req.EnePercent, req.CmdPercent);
            if (!HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, candidate, out var errorCode))
            {
                await SendStateAsync(player, character.Id, ok: false, error: errorCode).ConfigureAwait(false);
                return;
            }

            savedSplit = candidate;
        }

        var prefs = new CharacterHumanLoopPreferences(
            AutoStatEnabled: req.AutoStatEnabled && savedSplit is not null,
            SavedStatSplit: savedSplit,
            AntiPkRetreatEnabled: req.AntiPkRetreat,
            AutoMapProgressionEnabled: req.AutoMapProgression,
            AutoJoinEventsEnabled: req.AutoJoinEvents);
        if (!HumanLoopAutoPlayService.SetCharacterPreferences(character.Id, prefs))
        {
            await SendStateAsync(player, character.Id, ok: false, error: "save_failed").ConfigureAwait(false);
            return;
        }

        await SendStateAsync(player, character.Id, ok: true, error: null).ConfigureAwait(false);
    }

    private static string ExtractJsonPayload(ReadOnlySpan<byte> span)
    {
        if (span.Length <= 5)
        {
            return string.Empty;
        }

        var payload = span[5..];
        var zero = payload.IndexOf((byte)0);
        if (zero >= 0)
        {
            payload = payload[..zero];
        }

        return Encoding.UTF8.GetString(payload).Trim();
    }

    private static async ValueTask SendStateAsync(Player player, Guid characterId, bool ok, string? error)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var prefs = HumanLoopAutoPlayService.GetCharacterPreferences(characterId);
        var split = prefs.SavedStatSplit;
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                ok,
                error,
                autoStatEnabled = prefs.AutoStatEnabled,
                strPercent = split?.StrPercent ?? 0,
                agiPercent = split?.AgiPercent ?? 0,
                vitPercent = split?.VitPercent ?? 0,
                enePercent = split?.EnePercent ?? 0,
                cmdPercent = split?.CmdPercent ?? 0,
                antiPkRetreat = prefs.AntiPkRetreatEnabled,
                autoMapProgression = prefs.AutoMapProgressionEnabled,
                autoJoinEvents = prefs.AutoJoinEventsEnabled,
            },
            JsonOptions);

        var totalLength = 5 + payload.Length;
        if (totalLength > ushort.MaxValue)
        {
            return;
        }

        var frame = new byte[totalLength];
        frame[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1, 2), (ushort)totalLength);
        frame[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        frame[4] = ResponseSubCode;
        payload.CopyTo(frame.AsSpan(5));

        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(frame).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets.
        }
    }

    private sealed record AutoPlayPrefsPayload(
        bool AutoStatEnabled = false,
        int StrPercent = 0,
        int AgiPercent = 0,
        int VitPercent = 0,
        int EnePercent = 0,
        int CmdPercent = 0,
        bool AntiPkRetreat = false,
        bool AutoMapProgression = false,
        bool AutoJoinEvents = false,
        bool QueryOnly = false);
}
