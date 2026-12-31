// <copyright file="PlayerInspectService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Inspect;

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Security.Core;

/// <summary>
/// Backing service for <c>GET /portal/inspect</c> and <c>GET/PUT /portal/account/inspect-privacy</c>.
/// Enforces Hub feature switch (<c>inspect_equipment</c>, DEFAULT OFF), per-character/account privacy,
/// same-realm/same-map <c>&lt;= 16</c> tile visibility, <c>1 / 2s</c> (<c>30 / min</c>) rate limiting,
/// Classic <c>0.97d</c> purity, and zero PII/serial leakage.
/// </summary>
public sealed class PlayerInspectService
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "inspect_equipment";

    /// <summary>Maximum Chebyshev tile distance for viewport inspect.</summary>
    public const int MaxInspectTileRange = 16;

    /// <summary>Minimum interval between inspect requests per requester (2 seconds).</summary>
    public static readonly TimeSpan MinRequestInterval = TimeSpan.FromSeconds(2);

    /// <summary>Sliding window duration for burst rate limiting (1 minute).</summary>
    public static readonly TimeSpan SlidingWindowDuration = TimeSpan.FromMinutes(1);

    /// <summary>Maximum inspect requests per requester per minute.</summary>
    public const int MaxRequestsPerMinute = 30;

    /// <summary>Exact 12 equipped item slot keys indexed <c>0..11</c>.</summary>
    public static readonly IReadOnlyList<string> SlotKeys =
    [
        "weapon_left",
        "weapon_right",
        "helm",
        "armor",
        "pants",
        "gloves",
        "boots",
        "wings",
        "pet_helper",
        "pendant",
        "ring_left",
        "ring_right",
    ];

    private readonly IInspectWorldProvider _worldProvider;
    private readonly IPlayerInspectPrivacyStore _privacyStore;
    private readonly Func<bool> _isFeatureEnabled;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly ConcurrentDictionary<string, RequesterRateState> _rateStates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerInspectService"/> class.
    /// </summary>
    /// <param name="worldProvider">World/player lookup provider.</param>
    /// <param name="privacyStore">Server-side equipment privacy store.</param>
    /// <param name="isFeatureEnabled">Optional Hub switch evaluator (defaults to strict fail-closed <c>inspect_equipment</c>).</param>
    /// <param name="utcNow">Optional UTC clock for deterministic tests.</param>
    public PlayerInspectService(
        IInspectWorldProvider worldProvider,
        IPlayerInspectPrivacyStore? privacyStore = null,
        Func<bool>? isFeatureEnabled = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._worldProvider = worldProvider ?? throw new ArgumentNullException(nameof(worldProvider));
        this._privacyStore = privacyStore ?? new InMemoryPlayerInspectPrivacyStore();
        this._isFeatureEnabled = isFeatureEnabled ?? (() => IsHubSwitchEnabled(FeatureSwitchKey, DeveloperHub.EvaluateFeaturePolicy()));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Evaluates a Hub switch strictly fail-closed: absent, unverified, expired, or invalid policy returns <see langword="false"/>.
    /// </summary>
    /// <param name="switchKey">The Hub switch key.</param>
    /// <param name="policy">The evaluated feature policy state.</param>
    /// <returns><see langword="true"/> only when the policy is verified, valid, not disabled, and explicitly enables <paramref name="switchKey"/>.</returns>
    public static bool IsHubSwitchEnabled(string switchKey, EffectiveFeaturePolicyState policy)
    {
        if (string.IsNullOrWhiteSpace(switchKey) || !policy.IsVerified || policy.Status != FeaturePolicyStatus.Valid)
        {
            return false;
        }

        if (ContainsSwitchKey(policy.GlobalDisable, switchKey)
            || ContainsSwitchKey(policy.DisabledFeatures, switchKey))
        {
            return false;
        }

        return ContainsSwitchKey(policy.EnabledFeatures, switchKey);
    }

    /// <summary>
    /// Inspects a nearby visible player's equipped gear on the same realm and map within 16 tiles.
    /// </summary>
    /// <param name="realmKey">The realm/season key.</param>
    /// <param name="requesterAccountKey">Authenticated requester account key (for rate limiting).</param>
    /// <param name="requesterCharacterName">Authenticated requester active character name.</param>
    /// <param name="targetCharacterName">Target character name (<c>1..16</c> chars).</param>
    /// <param name="language">Preferred response language (<c>"en"</c> or <c>"vi"</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The HTTP status code and response payload.</returns>
    public async ValueTask<InspectServiceOutcome> InspectAsync(
        string? realmKey,
        string? requesterAccountKey,
        string? requesterCharacterName,
        string? targetCharacterName,
        string? language = "en",
        CancellationToken cancellationToken = default)
    {
        if (!this._isFeatureEnabled())
        {
            return InspectServiceOutcome.Forbidden(FeatureSwitchKey);
        }

        var hintRealm = NormalizeRealm(realmKey);
        var sanitizedTarget = SanitizeCharacterName(targetCharacterName);
        if (string.IsNullOrEmpty(sanitizedTarget) || string.IsNullOrWhiteSpace(requesterAccountKey))
        {
            return InspectServiceOutcome.NotFoundOrOutOfRange();
        }

        var requester = !string.IsNullOrWhiteSpace(requesterCharacterName)
            ? await this._worldProvider.FindOnlinePlayerAsync(hintRealm, requesterCharacterName.Trim(), cancellationToken).ConfigureAwait(false)
            : await this._worldProvider.FindOnlinePlayerByAccountAsync(hintRealm, requesterAccountKey.Trim(), cancellationToken).ConfigureAwait(false);

        if (requester is null)
        {
            return InspectServiceOutcome.NotFoundOrOutOfRange();
        }

        // P2 fix: derive realm server-side from the authenticated requester's live session/world
        // instead of trusting caller-supplied ?realm= (prevents privacy, rate-limit, and Classic filter bypass).
        var serverRealm = NormalizeRealm(requester.RealmKey);
        var now = this._utcNow();
        var rateKey = $"{serverRealm}:{requesterAccountKey.Trim().ToUpperInvariant()}";
        if (!this.TryAcquireRateSlot(rateKey, now, out var retryAfterMs))
        {
            return InspectServiceOutcome.RateLimited(retryAfterMs);
        }

        var target = await this._worldProvider.FindOnlinePlayerAsync(serverRealm, sanitizedTarget, cancellationToken).ConfigureAwait(false);
        if (target is null
            || target.IsGameMaster
            || !string.Equals(requester.RealmKey, target.RealmKey, StringComparison.OrdinalIgnoreCase)
            || requester.MapId != target.MapId)
        {
            return InspectServiceOutcome.NotFoundOrOutOfRange();
        }

        var dx = Math.Abs(requester.PositionX - target.PositionX);
        var dy = Math.Abs(requester.PositionY - target.PositionY);
        if (Math.Max(dx, dy) > MaxInspectTileRange)
        {
            return InspectServiceOutcome.NotFoundOrOutOfRange();
        }

        var isHidden = this._privacyStore.GetHideEquipment(serverRealm, target.AccountKey, target.CharacterName);
        if (isHidden)
        {
            var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
            return InspectServiceOutcome.Ok(new PlayerInspectResponseDto
            {
                SchemaVersion = 1,
                Status = "hidden_by_player",
                Message = isVi
                    ? "Người chơi này đã ẩn trang bị."
                    : "This player has hidden their equipment.",
                Character = null,
                Slots = [],
            });
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(serverRealm);
        var slots = BuildEquippedSlots(target.EquippedSlots, isClassic);

        return InspectServiceOutcome.Ok(new PlayerInspectResponseDto
        {
            SchemaVersion = 1,
            Status = "ok",
            Message = null,
            Character = new InspectCharacterDto
            {
                CharacterName = SanitizeDisplayText(target.CharacterName),
                ClassCode = ResolveClassCode(target.ClassNumber),
                ClassName = ResolveClassName(target.ClassNumber),
                Level = target.Level,
                ResetCount = target.ResetCount,
                MasterResetCount = isClassic ? 0 : target.MasterResetCount,
                GuildName = string.IsNullOrWhiteSpace(target.GuildName) ? null : SanitizeDisplayText(target.GuildName),
            },
            Slots = slots,
        });
    }

    /// <summary>
    /// Reads the authenticated player's equipment inspect privacy setting.
    /// </summary>
    /// <param name="realmKey">The realm key.</param>
    /// <param name="accountKey">The authenticated account key.</param>
    /// <param name="characterName">The character name.</param>
    /// <returns>The privacy state outcome.</returns>
    public InspectPrivacyOutcome GetPrivacy(string? realmKey, string? accountKey, string? characterName)
    {
        if (!this._isFeatureEnabled())
        {
            return InspectPrivacyOutcome.Forbidden(FeatureSwitchKey);
        }

        var normalizedRealm = NormalizeRealm(realmKey);
        var sanitizedChar = SanitizeCharacterName(characterName);
        if (string.IsNullOrWhiteSpace(accountKey) || string.IsNullOrEmpty(sanitizedChar))
        {
            return InspectPrivacyOutcome.BadRequest("invalid_character");
        }

        var hidden = this._privacyStore.GetHideEquipment(normalizedRealm, accountKey.Trim(), sanitizedChar);
        var applyToAccount = this._privacyStore.GetApplyToAccount(normalizedRealm, accountKey.Trim());
        return InspectPrivacyOutcome.Ok(new InspectPrivacyDto
        {
            RealmKey = normalizedRealm,
            CharacterName = sanitizedChar,
            HideEquipment = hidden,
            ApplyToAccount = applyToAccount,
        });
    }

    /// <summary>
    /// Updates the authenticated player's equipment inspect privacy setting.
    /// </summary>
    /// <param name="request">The privacy update payload.</param>
    /// <param name="accountKey">The authenticated account key.</param>
    /// <returns>The updated privacy state outcome.</returns>
    public InspectPrivacyOutcome SetPrivacy(InspectPrivacyDto? request, string? accountKey)
    {
        if (!this._isFeatureEnabled())
        {
            return InspectPrivacyOutcome.Forbidden(FeatureSwitchKey);
        }

        if (request is null || string.IsNullOrWhiteSpace(accountKey))
        {
            return InspectPrivacyOutcome.BadRequest("invalid_request");
        }

        var normalizedRealm = NormalizeRealm(request.RealmKey);
        var sanitizedChar = SanitizeCharacterName(request.CharacterName);
        if (string.IsNullOrEmpty(sanitizedChar) && !request.ApplyToAccount)
        {
            return InspectPrivacyOutcome.BadRequest("invalid_character");
        }

        this._privacyStore.SetHideEquipment(
            normalizedRealm,
            accountKey.Trim(),
            sanitizedChar,
            request.HideEquipment,
            request.ApplyToAccount,
            this._utcNow().UtcDateTime);

        return InspectPrivacyOutcome.Ok(new InspectPrivacyDto
        {
            RealmKey = normalizedRealm,
            CharacterName = sanitizedChar,
            HideEquipment = request.HideEquipment,
            ApplyToAccount = request.ApplyToAccount,
        });
    }

    private static List<InspectItemSlotDto> BuildEquippedSlots(IReadOnlyDictionary<int, InspectEquippedItem> equipped, bool isClassic)
    {
        var result = new List<InspectItemSlotDto>(SlotKeys.Count);
        for (var i = 0; i < SlotKeys.Count; i++)
        {
            var slotKey = SlotKeys[i];
            if (!equipped.TryGetValue(i, out var item))
            {
                result.Add(new InspectItemSlotDto
                {
                    SlotIndex = i,
                    SlotKey = slotKey,
                    ItemGroup = null,
                    ItemNumber = null,
                    ItemName = null,
                    UpgradeLevel = 0,
                    HasSkill = false,
                    HasLuck = false,
                    AdditionalOptionLevel = 0,
                    ExcellentOptions = [],
                    AncientSetName = null,
                    HarmonyOption = null,
                    Has380Option = false,
                    SocketOptions = [],
                });
                continue;
            }

            result.Add(new InspectItemSlotDto
            {
                SlotIndex = i,
                SlotKey = slotKey,
                ItemGroup = item.ItemGroup,
                ItemNumber = item.ItemNumber,
                ItemName = new InspectLocalizedTextDto
                {
                    En = SanitizeDisplayText(item.NameEn),
                    Vi = SanitizeDisplayText(item.NameVi),
                },
                UpgradeLevel = Math.Clamp(item.UpgradeLevel, 0, 15),
                HasSkill = item.HasSkill,
                HasLuck = item.HasLuck,
                AdditionalOptionLevel = Math.Max(0, item.AdditionalOptionLevel),
                ExcellentOptions = item.ExcellentOptions?.Select(SanitizeDisplayText).ToList() ?? [],
                AncientSetName = string.IsNullOrWhiteSpace(item.AncientSetName) ? null : SanitizeDisplayText(item.AncientSetName),
                HarmonyOption = isClassic || string.IsNullOrWhiteSpace(item.HarmonyOption) ? null : SanitizeDisplayText(item.HarmonyOption),
                Has380Option = !isClassic && item.Has380Option,
                SocketOptions = isClassic ? [] : (item.SocketOptions?.Select(SanitizeDisplayText).ToList() ?? []),
            });
        }

        return result;
    }

    private bool TryAcquireRateSlot(string rateKey, DateTimeOffset now, out int retryAfterMs)
    {
        var state = this._rateStates.GetOrAdd(rateKey, static _ => new RequesterRateState());
        lock (state.SyncRoot)
        {
            if (state.LastRequestUtc is { } last)
            {
                var sinceLast = now - last;
                if (sinceLast < MinRequestInterval)
                {
                    retryAfterMs = Math.Max(1, (int)Math.Ceiling((MinRequestInterval - sinceLast).TotalMilliseconds));
                    return false;
                }
            }

            var cutoff = now - SlidingWindowDuration;
            while (state.WindowTimestamps.Count > 0 && state.WindowTimestamps.Peek() <= cutoff)
            {
                state.WindowTimestamps.Dequeue();
            }

            if (state.WindowTimestamps.Count >= MaxRequestsPerMinute)
            {
                var oldest = state.WindowTimestamps.Peek();
                retryAfterMs = Math.Max(1, (int)Math.Ceiling((oldest + SlidingWindowDuration - now).TotalMilliseconds));
                return false;
            }

            state.LastRequestUtc = now;
            state.WindowTimestamps.Enqueue(now);
            retryAfterMs = 0;
            return true;
        }
    }

    private static bool ContainsSwitchKey(IReadOnlyList<string> list, string switchKey)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var entry = list[i]?.Trim();
            if (!string.IsNullOrEmpty(entry) && string.Equals(entry, switchKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // The realm is part of the key of the privacy setting: every spelling, and none at all, must give the one which is read later.
    private static string NormalizeRealm(string? realmKey)
        => string.IsNullOrWhiteSpace(realmKey) || string.Equals(realmKey.Trim(), "default", StringComparison.OrdinalIgnoreCase)
            ? HnmoSeasonInstance.Current
            : HnmoSeasonInstance.TryParse(realmKey, out var season) ? season : realmKey.Trim().ToLowerInvariant();

    private static string SanitizeCharacterName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 16)
        {
            return string.Empty;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || ch is '<' or '>' or '"' or '\'' or '\\' or '/')
            {
                return string.Empty;
            }
        }

        return trimmed;
    }

    private static string SanitizeDisplayText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (!char.IsControl(ch) && ch is not '<' and not '>')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    private static string ResolveClassCode(byte classNumber) => classNumber switch
    {
        0 or 2 or 3 => "DW",
        4 or 6 or 7 => "BK",
        8 or 10 or 11 => "ELF",
        12 or 13 => "MG",
        16 or 17 => "DL",
        20 or 22 or 23 => "SUM",
        24 or 25 => "RF",
        _ => "DW",
    };

    private static InspectLocalizedTextDto ResolveClassName(byte classNumber) => classNumber switch
    {
        0 => new() { En = "Dark Wizard", Vi = "Phù Thủy" },
        2 => new() { En = "Soul Master", Vi = "Pháp Sư" },
        3 => new() { En = "Grand Master", Vi = "Đại Pháp Sư" },
        4 => new() { En = "Dark Knight", Vi = "Chiến Binh" },
        6 => new() { En = "Blade Knight", Vi = "Kỵ Sĩ" },
        7 => new() { En = "Blade Master", Vi = "Kiếm Thánh" },
        8 => new() { En = "Fairy Elf", Vi = "Tiên Nữ" },
        10 => new() { En = "Muse Elf", Vi = "Thánh Nữ" },
        11 => new() { En = "High Elf", Vi = "Nữ Thần" },
        12 => new() { En = "Magic Gladiator", Vi = "Đấu Sĩ" },
        13 => new() { En = "Duel Master", Vi = "Ma Kiếm Sĩ" },
        16 => new() { En = "Dark Lord", Vi = "Chúa Tể" },
        17 => new() { En = "Lord Emperor", Vi = "Hoàng Đế" },
        20 => new() { En = "Summoner", Vi = "Thuật Sĩ" },
        22 => new() { En = "Bloody Summoner", Vi = "Huyết Thuật Sĩ" },
        23 => new() { En = "Dimension Master", Vi = "Bậc Thầy Không Gian" },
        24 => new() { En = "Rage Fighter", Vi = "Quyền Binh" },
        25 => new() { En = "Fist Master", Vi = "Quyền Vương" },
        _ => new() { En = "Adventurer", Vi = "Mạo Hiểm Giả" },
    };

    private sealed class RequesterRateState
    {
        public object SyncRoot { get; } = new();

        public DateTimeOffset? LastRequestUtc { get; set; }

        public Queue<DateTimeOffset> WindowTimestamps { get; } = new();
    }
}

/// <summary>World lookup abstraction for <see cref="PlayerInspectService"/>.</summary>
public interface IInspectWorldProvider
{
    /// <summary>Finds an online player by realm key and character name.</summary>
    ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default);

    /// <summary>Finds an online player by realm key and account key.</summary>
    ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default);
}

/// <summary>Server-side equipment privacy store for <see cref="PlayerInspectService"/>.</summary>
public interface IPlayerInspectPrivacyStore
{
    /// <summary>Returns whether <paramref name="characterName"/> hides equipment.</summary>
    bool GetHideEquipment(string realmKey, string accountKey, string characterName);

    /// <summary>Returns whether the account-wide apply toggle was set.</summary>
    bool GetApplyToAccount(string realmKey, string accountKey);

    /// <summary>Updates equipment visibility for a character or entire account.</summary>
    void SetHideEquipment(string realmKey, string accountKey, string? characterName, bool hideEquipment, bool applyToAccount, DateTime utcNow);
}

/// <summary>In-memory implementation of <see cref="IPlayerInspectPrivacyStore"/>.</summary>
public sealed class InMemoryPlayerInspectPrivacyStore : IPlayerInspectPrivacyStore
{
    private readonly ConcurrentDictionary<string, bool> _characterFlags = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _accountDefaults = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool GetHideEquipment(string realmKey, string accountKey, string characterName)
    {
        var charKey = $"{realmKey}:{accountKey}:{characterName}";
        if (this._characterFlags.TryGetValue(charKey, out var charFlag))
        {
            return charFlag;
        }

        return this._accountDefaults.TryGetValue($"{realmKey}:{accountKey}", out var acctFlag) && acctFlag;
    }

    /// <inheritdoc />
    public bool GetApplyToAccount(string realmKey, string accountKey)
        => this._accountDefaults.ContainsKey($"{realmKey}:{accountKey}");

    /// <inheritdoc />
    public void SetHideEquipment(string realmKey, string accountKey, string? characterName, bool hideEquipment, bool applyToAccount, DateTime utcNow)
    {
        var acctKey = $"{realmKey}:{accountKey}";
        if (applyToAccount)
        {
            this._accountDefaults[acctKey] = hideEquipment;
            var prefix = acctKey + ":";
            foreach (var key in this._characterFlags.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    this._characterFlags.TryRemove(key, out _);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(characterName))
        {
            this._characterFlags[$"{acctKey}:{characterName.Trim()}"] = hideEquipment;
        }
    }
}

/// <summary>Persistent state-row backed <see cref="IPlayerInspectPrivacyStore"/>.</summary>
public sealed class StateRowPlayerInspectPrivacyStore(IHnmoPlayerStateRowBackend backend) : IPlayerInspectPrivacyStore
{
    private const string CharFeature = "playerInspect.hideEquipment.char";
    private const string AccountFeature = "playerInspect.hideEquipment.account";

    /// <inheritdoc />
    public bool GetHideEquipment(string realmKey, string accountKey, string characterName)
    {
        if (backend is IHnmoPlayerStateRowQueryBackend exact)
        {
            var charRow = exact.FindRow(CharFeature, HashKey($"{realmKey}:{accountKey}:{characterName}"));
            if (charRow is not null)
            {
                return string.Equals(charRow.PayloadJson, "true", StringComparison.OrdinalIgnoreCase);
            }

            var acctRow = exact.FindRow(AccountFeature, HashKey($"{realmKey}:{accountKey}"));
            return acctRow is not null && string.Equals(acctRow.PayloadJson, "true", StringComparison.OrdinalIgnoreCase);
        }

        var charScope = HashKey($"{realmKey}:{accountKey}:{characterName}");
        var matchChar = backend.LoadAll(CharFeature).FirstOrDefault(r => string.Equals(r.ScopeId, charScope, StringComparison.Ordinal));
        if (matchChar is not null)
        {
            return string.Equals(matchChar.PayloadJson, "true", StringComparison.OrdinalIgnoreCase);
        }

        var acctScope = HashKey($"{realmKey}:{accountKey}");
        var matchAcct = backend.LoadAll(AccountFeature).FirstOrDefault(r => string.Equals(r.ScopeId, acctScope, StringComparison.Ordinal));
        return matchAcct is not null && string.Equals(matchAcct.PayloadJson, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public bool GetApplyToAccount(string realmKey, string accountKey)
    {
        var acctScope = HashKey($"{realmKey}:{accountKey}");
        if (backend is IHnmoPlayerStateRowQueryBackend exact)
        {
            return exact.FindRow(AccountFeature, acctScope) is not null;
        }

        return backend.LoadAll(AccountFeature).Any(r => string.Equals(r.ScopeId, acctScope, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public void SetHideEquipment(string realmKey, string accountKey, string? characterName, bool hideEquipment, bool applyToAccount, DateTime utcNow)
    {
        if (applyToAccount)
        {
            backend.UpsertBatch([new(AccountFeature, HashKey($"{realmKey}:{accountKey}"), hideEquipment ? "true" : "false", utcNow)], []);
            if (!string.IsNullOrWhiteSpace(characterName))
            {
                backend.UpsertBatch([], [(CharFeature, HashKey($"{realmKey}:{accountKey}:{characterName.Trim()}"))]);
            }
        }
        else if (!string.IsNullOrWhiteSpace(characterName))
        {
            backend.UpsertBatch([new(CharFeature, HashKey($"{realmKey}:{accountKey}:{characterName.Trim()}"), hideEquipment ? "true" : "false", utcNow)], []);
        }
    }

    private static string HashKey(string raw)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.Trim().ToUpperInvariant())));
}

/// <summary>Extracts an <see cref="InspectEquippedItem"/> from a DataModel <see cref="Item"/>.</summary>
public static class InspectItemExtractor
{
    /// <summary>Extracts display-safe equipped item metadata (never reads serial or owner).</summary>
    public static InspectEquippedItem Extract(Item item)
    {
        var def = item.Definition!;
        var excellent = new List<string>();
        string? harmony = null;
        var hasLuck = false;
        var additionalLevel = 0;
        var has380 = false;
        var sockets = new List<string>();
        string? ancientSetName = item.ItemSetGroups.FirstOrDefault()?.ItemSetGroup?.Name;

        foreach (var link in item.ItemOptions)
        {
            var opt = link.ItemOption;
            if (opt?.OptionType is null)
            {
                continue;
            }

            if (opt.OptionType == ItemOptionTypes.Luck)
            {
                hasLuck = true;
            }
            else if (opt.OptionType == ItemOptionTypes.Option || opt.OptionType == ItemOptionTypes.Wing)
            {
                additionalLevel = Math.Max(additionalLevel, link.Level);
            }
            else if (opt.OptionType == ItemOptionTypes.Excellent)
            {
                excellent.Add(opt.PowerUpDefinition?.TargetAttribute?.Designation ?? $"exc_{opt.Number}");
            }
            else if (opt.OptionType == ItemOptionTypes.HarmonyOption)
            {
                harmony ??= $"harm_{opt.Number}";
            }
            else if (opt.OptionType == ItemOptionTypes.GuardianOption)
            {
                has380 = true;
            }
            else if (opt.OptionType == ItemOptionTypes.SocketOption || opt.OptionType == ItemOptionTypes.SocketBonusOption)
            {
                sockets.Add($"sock_{opt.Number}");
            }
        }

        var enName = def.Name.GetTranslation(CultureInfo.InvariantCulture);
        var viName = def.Name.GetTranslation(CultureInfo.GetCultureInfo("vi"));
        var safeEn = string.IsNullOrWhiteSpace(enName) ? $"Item {def.Group}:{def.Number}" : enName;

        return new InspectEquippedItem
        {
            ItemGroup = def.Group,
            ItemNumber = def.Number,
            NameEn = safeEn,
            NameVi = string.IsNullOrWhiteSpace(viName) ? safeEn : viName!,
            UpgradeLevel = item.Level,
            HasSkill = item.HasSkill,
            HasLuck = hasLuck,
            AdditionalOptionLevel = additionalLevel,
            ExcellentOptions = excellent,
            AncientSetName = ancientSetName,
            HarmonyOption = harmony,
            Has380Option = has380,
            SocketOptions = sockets,
        };
    }
}

/// <summary>Snapshot of an online player for inspection.</summary>
public sealed class InspectPlayerSnapshot
{
    /// <summary>Gets or sets the realm key.</summary>
    public string RealmKey { get; set; } = "default";

    /// <summary>Gets or sets the internal account key (never serialized to inspect response).</summary>
    public string AccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character class number.</summary>
    public byte ClassNumber { get; set; }

    /// <summary>Gets or sets the character level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the reset count.</summary>
    public int ResetCount { get; set; }

    /// <summary>Gets or sets the master reset count.</summary>
    public int MasterResetCount { get; set; }

    /// <summary>Gets or sets the guild name, if any.</summary>
    public string? GuildName { get; set; }

    /// <summary>Gets or sets the current map ID.</summary>
    public int MapId { get; set; }

    /// <summary>Gets or sets the X tile coordinate (internal range check only, never serialized).</summary>
    public int PositionX { get; set; }

    /// <summary>Gets or sets the Y tile coordinate (internal range check only, never serialized).</summary>
    public int PositionY { get; set; }

    /// <summary>Gets or sets a value indicating whether the character is a Game Master (excluded from inspect).</summary>
    public bool IsGameMaster { get; set; }

    /// <summary>Gets or sets the equipped items keyed by slot index <c>0..11</c>.</summary>
    public IReadOnlyDictionary<int, InspectEquippedItem> EquippedSlots { get; set; } = new Dictionary<int, InspectEquippedItem>();
}

/// <summary>Internal equipped item snapshot.</summary>
public sealed class InspectEquippedItem
{
    /// <summary>Gets or sets the item group.</summary>
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the English name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the upgrade level (<c>0..15</c>).</summary>
    public int UpgradeLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the additional option level.</summary>
    public int AdditionalOptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options.</summary>
    public IReadOnlyList<string> ExcellentOptions { get; set; } = [];

    /// <summary>Gets or sets the ancient set name, if any.</summary>
    public string? AncientSetName { get; set; }

    /// <summary>Gets or sets the harmony option, if any.</summary>
    public string? HarmonyOption { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has 380 Guardian option.</summary>
    public bool Has380Option { get; set; }

    /// <summary>Gets or sets the socket options.</summary>
    public IReadOnlyList<string> SocketOptions { get; set; } = [];
}

/// <summary>Service outcome for <c>GET /portal/inspect</c>.</summary>
public sealed class InspectServiceOutcome
{
    /// <summary>Gets or sets the HTTP status code.</summary>
    public int StatusCode { get; set; }

    /// <summary>Gets or sets the success payload when <see cref="StatusCode"/> is 200.</summary>
    public PlayerInspectResponseDto? Payload { get; set; }

    /// <summary>Gets or sets the error payload when <see cref="StatusCode"/> is non-200.</summary>
    public InspectErrorDto? ErrorPayload { get; set; }

    /// <summary>Creates a 200 OK outcome.</summary>
    public static InspectServiceOutcome Ok(PlayerInspectResponseDto payload) => new() { StatusCode = 200, Payload = payload };

    /// <summary>Creates a 403 feature_disabled outcome.</summary>
    public static InspectServiceOutcome Forbidden(string feature) => new()
    {
        StatusCode = 403,
        ErrorPayload = new InspectErrorDto { Error = "feature_disabled", Feature = feature },
    };

    /// <summary>Creates a uniform 404 not_found_or_out_of_range outcome.</summary>
    public static InspectServiceOutcome NotFoundOrOutOfRange() => new()
    {
        StatusCode = 404,
        ErrorPayload = new InspectErrorDto { Error = "not_found_or_out_of_range" },
    };

    /// <summary>Creates a 429 rate_limited outcome.</summary>
    public static InspectServiceOutcome RateLimited(int retryAfterMs) => new()
    {
        StatusCode = 429,
        ErrorPayload = new InspectErrorDto { Error = "rate_limited", RetryAfterMs = retryAfterMs },
    };
}

/// <summary>Service outcome for <c>GET/PUT /portal/account/inspect-privacy</c>.</summary>
public sealed class InspectPrivacyOutcome
{
    /// <summary>Gets or sets the HTTP status code.</summary>
    public int StatusCode { get; set; }

    /// <summary>Gets or sets the privacy payload when <see cref="StatusCode"/> is 200.</summary>
    public InspectPrivacyDto? Payload { get; set; }

    /// <summary>Gets or sets the error payload when <see cref="StatusCode"/> is non-200.</summary>
    public InspectErrorDto? ErrorPayload { get; set; }

    /// <summary>Creates a 200 OK outcome.</summary>
    public static InspectPrivacyOutcome Ok(InspectPrivacyDto payload) => new() { StatusCode = 200, Payload = payload };

    /// <summary>Creates a 403 feature_disabled outcome.</summary>
    public static InspectPrivacyOutcome Forbidden(string feature) => new()
    {
        StatusCode = 403,
        ErrorPayload = new InspectErrorDto { Error = "feature_disabled", Feature = feature },
    };

    /// <summary>Creates a 400 bad request outcome.</summary>
    public static InspectPrivacyOutcome BadRequest(string error) => new()
    {
        StatusCode = 400,
        ErrorPayload = new InspectErrorDto { Error = error },
    };
}

/// <summary>JSON response DTO for <c>GET /portal/inspect</c> (Obfuscar-safe).</summary>
public sealed class PlayerInspectResponseDto
{
    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the status (<c>"ok"</c> or <c>"hidden_by_player"</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "ok";

    /// <summary>Gets or sets the optional localized status message.</summary>
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>Gets or sets the inspected character summary, or <see langword="null"/> when hidden.</summary>
    [JsonPropertyName("character")]
    public InspectCharacterDto? Character { get; set; }

    /// <summary>Gets or sets the 12 equipped item slots, or empty when hidden.</summary>
    [JsonPropertyName("slots")]
    public List<InspectItemSlotDto> Slots { get; set; } = [];
}

/// <summary>Character summary DTO for equipment inspect (Obfuscar-safe).</summary>
public sealed class InspectCharacterDto
{
    /// <summary>Gets or sets the character name.</summary>
    [JsonPropertyName("characterName")]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the class short code.</summary>
    [JsonPropertyName("classCode")]
    public string ClassCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the localized class name.</summary>
    [JsonPropertyName("className")]
    public InspectLocalizedTextDto ClassName { get; set; } = new();

    /// <summary>Gets or sets the character level.</summary>
    [JsonPropertyName("level")]
    public int Level { get; set; }

    /// <summary>Gets or sets the reset count.</summary>
    [JsonPropertyName("resetCount")]
    public int ResetCount { get; set; }

    /// <summary>Gets or sets the master reset count (0 on Classic 0.97d).</summary>
    [JsonPropertyName("masterResetCount")]
    public int MasterResetCount { get; set; }

    /// <summary>Gets or sets the guild name, or <see langword="null"/>.</summary>
    [JsonPropertyName("guildName")]
    public string? GuildName { get; set; }
}

/// <summary>Equipped item slot DTO for equipment inspect (Obfuscar-safe).</summary>
public sealed class InspectItemSlotDto
{
    /// <summary>Gets or sets the slot index (<c>0..11</c>).</summary>
    [JsonPropertyName("slotIndex")]
    public int SlotIndex { get; set; }

    /// <summary>Gets or sets the canonical slot key.</summary>
    [JsonPropertyName("slotKey")]
    public string SlotKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the item group, or <see langword="null"/> when empty.</summary>
    [JsonPropertyName("itemGroup")]
    public int? ItemGroup { get; set; }

    /// <summary>Gets or sets the item number, or <see langword="null"/> when empty.</summary>
    [JsonPropertyName("itemNumber")]
    public int? ItemNumber { get; set; }

    /// <summary>Gets or sets the localized item name, or <see langword="null"/> when empty.</summary>
    [JsonPropertyName("itemName")]
    public InspectLocalizedTextDto? ItemName { get; set; }

    /// <summary>Gets or sets the upgrade level (<c>0..15</c>).</summary>
    [JsonPropertyName("upgradeLevel")]
    public int UpgradeLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    [JsonPropertyName("hasSkill")]
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    [JsonPropertyName("hasLuck")]
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the additional option level.</summary>
    [JsonPropertyName("additionalOptionLevel")]
    public int AdditionalOptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options.</summary>
    [JsonPropertyName("excellentOptions")]
    public List<string> ExcellentOptions { get; set; } = [];

    /// <summary>Gets or sets the ancient set name, or <see langword="null"/>.</summary>
    [JsonPropertyName("ancientSetName")]
    public string? AncientSetName { get; set; }

    /// <summary>Gets or sets the harmony option, or <see langword="null"/>.</summary>
    [JsonPropertyName("harmonyOption")]
    public string? HarmonyOption { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has 380 Guardian option.</summary>
    [JsonPropertyName("has380Option")]
    public bool Has380Option { get; set; }

    /// <summary>Gets or sets the socket options.</summary>
    [JsonPropertyName("socketOptions")]
    public List<string> SocketOptions { get; set; } = [];
}

/// <summary>Localized EN/VI text DTO (Obfuscar-safe).</summary>
public sealed class InspectLocalizedTextDto
{
    /// <summary>Gets or sets the English text.</summary>
    [JsonPropertyName("en")]
    public string En { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese text.</summary>
    [JsonPropertyName("vi")]
    public string Vi { get; set; } = string.Empty;
}

/// <summary>Privacy toggle DTO for <c>GET/PUT /portal/account/inspect-privacy</c> (Obfuscar-safe).</summary>
public sealed class InspectPrivacyDto
{
    /// <summary>Gets or sets the realm key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = "default";

    /// <summary>Gets or sets the character name.</summary>
    [JsonPropertyName("characterName")]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether equipment is hidden from other players.</summary>
    [JsonPropertyName("hideEquipment")]
    public bool HideEquipment { get; set; }

    /// <summary>Gets or sets a value indicating whether to apply to all characters on the account.</summary>
    [JsonPropertyName("applyToAccount")]
    public bool ApplyToAccount { get; set; }
}

/// <summary>Error response DTO for player inspect endpoints (Obfuscar-safe).</summary>
public sealed class InspectErrorDto
{
    /// <summary>Gets or sets the machine-readable error code.</summary>
    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;

    /// <summary>Gets or sets the feature key when <c>feature_disabled</c>.</summary>
    [JsonPropertyName("feature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Feature { get; set; }

    /// <summary>Gets or sets the retry delay in milliseconds when <c>rate_limited</c>.</summary>
    [JsonPropertyName("retryAfterMs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RetryAfterMs { get; set; }
}
