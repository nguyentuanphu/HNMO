// <copyright file="HnmoAutoPlayPrefsHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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

        var existing = HumanLoopAutoPlayService.GetCharacterPreferences(character.Id);
        var savedSplit = existing.SavedStatSplit;

        // A player who never chose a split has only zeros: that is no split, and no reason to refuse another choice.
        var hasSplitFields = (req.StrPercent ?? 0) != 0 || (req.AgiPercent ?? 0) != 0 || (req.VitPercent ?? 0) != 0 || (req.EnePercent ?? 0) != 0 || (req.CmdPercent ?? 0) != 0;
        var requestedAutoStat = req.AutoStatEnabled ?? existing.AutoStatEnabled;
        if (hasSplitFields)
        {
            var candidate = new StatAllocationSplit(
                req.StrPercent ?? existing.SavedStatSplit?.StrPercent ?? 0,
                req.AgiPercent ?? existing.SavedStatSplit?.AgiPercent ?? 0,
                req.VitPercent ?? existing.SavedStatSplit?.VitPercent ?? 0,
                req.EnePercent ?? existing.SavedStatSplit?.EnePercent ?? 0,
                req.CmdPercent ?? existing.SavedStatSplit?.CmdPercent ?? 0);
            if (!HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, candidate, out var errorCode))
            {
                await SendStateAsync(player, character.Id, ok: false, error: errorCode).ConfigureAwait(false);
                return;
            }

            savedSplit = candidate;
        }
        else if (requestedAutoStat)
        {
            savedSplit ??= HumanLoopAutoPlayService.GetDefaultStatSplit(player);
        }

        var nextStopAt = req.AutoResetStopAt.HasValue ? Math.Max(0, req.AutoResetStopAt.Value) : existing.AutoResetStopAt;
        var nextRetreatHp = req.RetreatBelowHpPercent.HasValue ? Math.Clamp(req.RetreatBelowHpPercent.Value, 0, 95) : existing.RetreatBelowHpPercent;
        var nextAutoStopMinutes = req.AutoStopMinutes.HasValue ? Math.Clamp(req.AutoStopMinutes.Value, 0, 1440) : existing.AutoStopMinutes;
        var prefs = existing with
        {
            AutoStatEnabled = requestedAutoStat && savedSplit is not null,
            SavedStatSplit = savedSplit,
            AntiPkRetreatEnabled = req.AntiPkRetreat ?? existing.AntiPkRetreatEnabled,
            AutoMapProgressionEnabled = req.AutoMapProgression ?? existing.AutoMapProgressionEnabled,
            AutoJoinEventsEnabled = req.AutoJoinEvents ?? existing.AutoJoinEventsEnabled,
            AutoResetEnabled = req.AutoReset ?? existing.AutoResetEnabled,
            AutoResetStopAt = nextStopAt,
            AfkSummaryEnabled = req.AfkSummary ?? existing.AfkSummaryEnabled,
            RetreatBelowHpPercent = nextRetreatHp,
            ReturnAfterDeath = req.ReturnAfterDeath ?? existing.ReturnAfterDeath,
            TownTripForPotionsAndRepair = req.TownTripForPotionsAndRepair ?? existing.TownTripForPotionsAndRepair,
            AutoStopMinutes = nextAutoStopMinutes,
            JewelsToVault = req.JewelsToVault ?? existing.JewelsToVault,
            UseSdPotion = req.UseSdPotion ?? existing.UseSdPotion,
        };
        if (!HumanLoopAutoPlayService.SetCharacterPreferences(character.Id, prefs))
        {
            await SendStateAsync(player, character.Id, ok: false, error: "save_failed").ConfigureAwait(false);
            return;
        }

        if ((req.AutoResetStopAt.HasValue && nextStopAt != existing.AutoResetStopAt)
            || (req.AutoReset == true && !existing.AutoResetEnabled))
        {
            HumanLoopAutoPlayService.ClearAutoResetStopNotice(character.Id);
        }

        if (req.AutoReset is { } autoReset
            && HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn.Get(player.GameContext) is { } resetPlugIn
            && (!autoReset || HumanLoopAutoPlayService.IsAutoResetAllowed(player)))
        {
            resetPlugIn.SyncDelegated(player, autoReset);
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
        var allowAutoStat = HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.AutoStat);
        var allowAntiPkRetreat = HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.AntiPkRetreat);
        var allowAutoMapProgression = HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.AutoMapProgression);
        var allowAutoJoinEvents = HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.AutoJoinEvents);
        var allowAutoReset = HumanLoopAutoPlayService.IsAutoResetAllowed(player);
        var allowAfkSummary = HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.OfflineSummary);
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new AutoPlayPrefsResponse
            {
                Ok = ok,
                Error = error,
                AutoStatEnabled = prefs.AutoStatEnabled,
                StrPercent = split?.StrPercent ?? 0,
                AgiPercent = split?.AgiPercent ?? 0,
                VitPercent = split?.VitPercent ?? 0,
                EnePercent = split?.EnePercent ?? 0,
                CmdPercent = split?.CmdPercent ?? 0,
                AntiPkRetreat = prefs.AntiPkRetreatEnabled,
                AutoMapProgression = prefs.AutoMapProgressionEnabled,
                AutoJoinEvents = prefs.AutoJoinEventsEnabled,
                AutoReset = prefs.AutoResetEnabled,
                AutoResetStopAt = prefs.AutoResetStopAt,
                AfkSummary = prefs.AfkSummaryEnabled,
                RetreatBelowHpPercent = prefs.RetreatBelowHpPercent,
                ReturnAfterDeath = prefs.ReturnAfterDeath,
                TownTripForPotionsAndRepair = prefs.TownTripForPotionsAndRepair,
                AutoStopMinutes = prefs.AutoStopMinutes,
                JewelsToVault = prefs.JewelsToVault,
                UseSdPotion = prefs.UseSdPotion,
                AllowAutoStat = allowAutoStat,
                AllowAntiPkRetreat = allowAntiPkRetreat,
                AllowAutoMapProgression = allowAutoMapProgression,
                AllowAutoJoinEvents = allowAutoJoinEvents,
                AllowAutoReset = allowAutoReset,
                AllowAfkSummary = allowAfkSummary,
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

    private sealed class AutoPlayPrefsResponse
    {
        [JsonPropertyName("ok")]
        public bool Ok { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("autoStatEnabled")]
        public bool AutoStatEnabled { get; set; }

        [JsonPropertyName("strPercent")]
        public int StrPercent { get; set; }

        [JsonPropertyName("agiPercent")]
        public int AgiPercent { get; set; }

        [JsonPropertyName("vitPercent")]
        public int VitPercent { get; set; }

        [JsonPropertyName("enePercent")]
        public int EnePercent { get; set; }

        [JsonPropertyName("cmdPercent")]
        public int CmdPercent { get; set; }

        [JsonPropertyName("antiPkRetreat")]
        public bool AntiPkRetreat { get; set; }

        [JsonPropertyName("autoMapProgression")]
        public bool AutoMapProgression { get; set; }

        [JsonPropertyName("autoJoinEvents")]
        public bool AutoJoinEvents { get; set; }

        [JsonPropertyName("autoReset")]
        public bool AutoReset { get; set; }

        [JsonPropertyName("autoResetStopAt")]
        public int AutoResetStopAt { get; set; }

        [JsonPropertyName("afkSummary")]
        public bool AfkSummary { get; set; }

        [JsonPropertyName("retreatBelowHpPercent")]
        public int RetreatBelowHpPercent { get; set; }

        [JsonPropertyName("returnAfterDeath")]
        public bool ReturnAfterDeath { get; set; }

        [JsonPropertyName("townTripForPotionsAndRepair")]
        public bool? TownTripForPotionsAndRepair { get; set; }

        [JsonPropertyName("autoStopMinutes")]
        public int AutoStopMinutes { get; set; }

        [JsonPropertyName("jewelsToVault")]
        public bool JewelsToVault { get; set; }

        [JsonPropertyName("useSdPotion")]
        public bool UseSdPotion { get; set; }

        [JsonPropertyName("allowAutoStat")]
        public bool AllowAutoStat { get; set; }

        [JsonPropertyName("allowAntiPkRetreat")]
        public bool AllowAntiPkRetreat { get; set; }

        [JsonPropertyName("allowAutoMapProgression")]
        public bool AllowAutoMapProgression { get; set; }

        [JsonPropertyName("allowAutoJoinEvents")]
        public bool AllowAutoJoinEvents { get; set; }

        [JsonPropertyName("allowAutoReset")]
        public bool AllowAutoReset { get; set; }

        [JsonPropertyName("allowAfkSummary")]
        public bool AllowAfkSummary { get; set; }
    }

    private sealed class AutoPlayPrefsPayload
    {
        [JsonPropertyName("autoStatEnabled")]
        public bool? AutoStatEnabled { get; set; }

        [JsonPropertyName("strPercent")]
        public int? StrPercent { get; set; }

        [JsonPropertyName("agiPercent")]
        public int? AgiPercent { get; set; }

        [JsonPropertyName("vitPercent")]
        public int? VitPercent { get; set; }

        [JsonPropertyName("enePercent")]
        public int? EnePercent { get; set; }

        [JsonPropertyName("cmdPercent")]
        public int? CmdPercent { get; set; }

        [JsonPropertyName("antiPkRetreat")]
        public bool? AntiPkRetreat { get; set; }

        [JsonPropertyName("autoMapProgression")]
        public bool? AutoMapProgression { get; set; }

        [JsonPropertyName("autoJoinEvents")]
        public bool? AutoJoinEvents { get; set; }

        [JsonPropertyName("autoReset")]
        public bool? AutoReset { get; set; }

        [JsonPropertyName("autoResetStopAt")]
        public int? AutoResetStopAt { get; set; }

        [JsonPropertyName("afkSummary")]
        public bool? AfkSummary { get; set; }

        [JsonPropertyName("retreatBelowHpPercent")]
        public int? RetreatBelowHpPercent { get; set; }

        [JsonPropertyName("returnAfterDeath")]
        public bool? ReturnAfterDeath { get; set; }

        [JsonPropertyName("townTripForPotionsAndRepair")]
        public bool? TownTripForPotionsAndRepair { get; set; }

        [JsonPropertyName("autoStopMinutes")]
        public int? AutoStopMinutes { get; set; }

        [JsonPropertyName("jewelsToVault")]
        public bool? JewelsToVault { get; set; }

        [JsonPropertyName("useSdPotion")]
        public bool? UseSdPotion { get; set; }

        [JsonPropertyName("queryOnly")]
        public bool QueryOnly { get; set; }
    }
}
