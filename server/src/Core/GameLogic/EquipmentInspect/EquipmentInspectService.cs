// <copyright file="EquipmentInspectService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

using System.Collections.Concurrent;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Seasons;

/// <summary>
/// Read-only service for inspecting a nearby player's 12 equipped item slots (<c>0..11</c>)
/// with server-enforced per-player privacy, proximity checks, rate limiting, and Classic 0.97d field stripping.
/// </summary>
public sealed class EquipmentInspectService
{
    /// <summary>Maximum allowed Chebyshev tile distance between viewer and target.</summary>
    public const int MaxInspectDistance = 16;

    /// <summary>Minimum elapsed time between inspect requests from the same viewer.</summary>
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromSeconds(2);

    private const string SectionKey = "equipmentInspectPrivacy";
    private const string DefaultStateFileName = "equipment-inspect-privacy.json";

    private readonly IHnmoStateStore? _stateStore;
    private readonly string _stateFileName;
    private readonly ConcurrentDictionary<string, bool> _memoryPrivacy = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _lastInspectUtc = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="EquipmentInspectService"/> class.</summary>
    /// <param name="stateStore">Optional persistent state store for privacy flags; when <c>null</c>, uses in-memory storage.</param>
    /// <param name="stateFileName">Optional state file name used when <paramref name="stateStore"/> is provided.</param>
    public EquipmentInspectService(IHnmoStateStore? stateStore = null, string? stateFileName = null)
    {
        this._stateStore = stateStore;
        this._stateFileName = string.IsNullOrWhiteSpace(stateFileName) ? DefaultStateFileName : stateFileName;
    }

    /// <summary>Sets the <c>hideEquipment</c> privacy preference for <paramref name="player"/>.</summary>
    /// <param name="player">The player whose preference is updated.</param>
    /// <param name="hide"><c>true</c> to hide equipment from other players; <c>false</c> to allow inspection.</param>
    public void SetHideEquipment(Player player, bool hide)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        this.SetHideEquipmentByKey(GetCharacterKey(character), hide);
    }

    /// <summary>Sets the <c>hideEquipment</c> privacy preference for a character identifier.</summary>
    /// <param name="characterId">The character identifier.</param>
    /// <param name="hide"><c>true</c> to hide equipment from other players; <c>false</c> to allow inspection.</param>
    public void SetHideEquipment(Guid characterId, bool hide)
    {
        if (characterId == Guid.Empty)
        {
            return;
        }

        this.SetHideEquipmentByKey(GetGuidKey(characterId), hide);
    }

    /// <summary>Gets a value indicating whether <paramref name="player"/> has hidden their equipment.</summary>
    /// <param name="player">The target player.</param>
    /// <returns><c>true</c> when hidden; otherwise <c>false</c>.</returns>
    public bool IsEquipmentHidden(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.SelectedCharacter is { } character && this.IsHiddenByKey(GetCharacterKey(character));
    }

    /// <summary>Gets a value indicating whether the specified character has hidden their equipment.</summary>
    /// <param name="characterId">The character identifier.</param>
    /// <returns><c>true</c> when hidden; otherwise <c>false</c>.</returns>
    public bool IsEquipmentHidden(Guid characterId)
        => characterId != Guid.Empty && this.IsHiddenByKey(GetGuidKey(characterId));

    /// <summary>Inspects the equipped items of an online player in the viewer's realm by character name.</summary>
    /// <param name="viewer">The requesting player.</param>
    /// <param name="targetCharacterName">The target character name.</param>
    /// <returns>The inspect result.</returns>
    public async ValueTask<EquipmentInspectResult> InspectAsync(Player viewer, string? targetCharacterName)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (!TryValidateViewer(viewer, out var viewerContext, out var viewerChar, out var viewerMap))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.InvalidViewer);
        }

        if (!this.TryAcquireRateLimit(viewerChar, viewerContext.Clock.UtcNow, out var retryAfterMs))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.RateLimited, retryAfterMs);
        }

        var normalizedName = targetCharacterName?.Trim();
        if (string.IsNullOrEmpty(normalizedName))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.TargetNotFound);
        }

        var players = await viewerContext.GetPlayersAsync().ConfigureAwait(false);
        var target = players.FirstOrDefault(p => p.SelectedCharacter is { } c && string.Equals(c.Name, normalizedName, StringComparison.OrdinalIgnoreCase));
        return await BuildInspectResultAsync(this, viewer, viewerContext, viewerChar, viewerMap, target).ConfigureAwait(false);
    }

    /// <summary>Inspects the equipped items of <paramref name="target"/> on behalf of <paramref name="viewer"/>.</summary>
    /// <param name="viewer">The requesting player.</param>
    /// <param name="target">The target player, or <c>null</c> if offline/missing.</param>
    /// <returns>The inspect result.</returns>
    public async ValueTask<EquipmentInspectResult> InspectAsync(Player viewer, Player? target)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (!TryValidateViewer(viewer, out var viewerContext, out var viewerChar, out var viewerMap))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.InvalidViewer);
        }

        if (!this.TryAcquireRateLimit(viewerChar, viewerContext.Clock.UtcNow, out var retryAfterMs))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.RateLimited, retryAfterMs);
        }

        return await BuildInspectResultAsync(this, viewer, viewerContext, viewerChar, viewerMap, target).ConfigureAwait(false);
    }

    private static async ValueTask<EquipmentInspectResult> BuildInspectResultAsync(
        EquipmentInspectService service,
        Player viewer,
        IGameContext viewerContext,
        Character viewerChar,
        GameMap viewerMap,
        Player? target)
    {
        if (target?.SelectedCharacter is not { } targetChar
            || target.CurrentMap is not { } targetMap
            || !ReferenceEquals(target.GameContext, viewerContext)
            || target.GameContext.Realm != viewerContext.Realm)
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.TargetNotFound);
        }

        if (!ReferenceEquals(targetMap, viewerMap) && targetMap.Definition != viewerMap.Definition)
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.DifferentMap);
        }

        if (MovementHandler.GetDistance(viewer.Position, target.Position) > MaxInspectDistance)
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.OutOfRange);
        }

        var isSelf = ReferenceEquals(viewer, target) || (viewerChar.Id != Guid.Empty && viewerChar.Id == targetChar.Id);
        if (!isSelf && service.IsHiddenByKey(GetCharacterKey(targetChar)))
        {
            return EquipmentInspectResult.Refused(EquipmentInspectStatus.HiddenByPlayer);
        }

        var capabilities = SeasonRegistry.Get(viewerContext.Realm);
        var stripHarmony = !capabilities.SupportsHarmony;
        var stripGuardian = !capabilities.SupportsLevel380;
        var stripSockets = !capabilities.SupportsSocketItems;
        var stripAncient = !capabilities.SupportsAncient;
        var classicStripped = capabilities.IsClassic || stripHarmony || stripGuardian || stripSockets || stripAncient;

        var summary = await BuildSummaryAsync(viewerContext, target, targetChar).ConfigureAwait(false);
        var slots = BuildEquippedSlots(target, stripHarmony, stripGuardian, stripSockets, stripAncient);

        return new EquipmentInspectResult
        {
            Status = EquipmentInspectStatus.Ok,
            Target = summary,
            Slots = slots,
            ClassicStripped = classicStripped,
        };
    }

    private static bool TryValidateViewer(
        Player viewer,
        out IGameContext context,
        out Character character,
        out GameMap map)
    {
        context = viewer.GameContext;
        if (viewer.SelectedCharacter is { } selected && viewer.CurrentMap is { } currentMap)
        {
            character = selected;
            map = currentMap;
            return true;
        }

        character = null!;
        map = null!;
        return false;
    }

    private static async ValueTask<InspectedCharacterSummary> BuildSummaryAsync(IGameContext context, Player target, Character targetChar)
    {
        var level = (int)(target.Attributes?[Stats.Level] ?? 1);
        var masterLevel = (int)(target.Attributes?[Stats.MasterLevel] ?? 0);
        var resets = (int)(target.Attributes?[Stats.Resets] ?? 0);
        var guildStatus = target.GuildStatus;
        string? guildName = null;
        if (guildStatus is { GuildId: > 0 } && context is IGameServerContext serverContext)
        {
            var guild = await serverContext.GuildServer.GetGuildAsync(guildStatus.GuildId).ConfigureAwait(false);
            guildName = guild?.Name;
        }

        return new InspectedCharacterSummary
        {
            Name = targetChar.Name,
            ClassNumber = targetChar.CharacterClass?.Number ?? 0,
            ClassName = targetChar.CharacterClass?.Name.ToString() ?? string.Empty,
            Level = level,
            MasterLevel = masterLevel,
            Resets = resets,
            GuildId = guildStatus is { GuildId: > 0 } ? guildStatus.GuildId : null,
            GuildName = guildName,
            GuildPosition = guildStatus is { GuildId: > 0 } ? guildStatus.Position : null,
        };
    }

    private static IReadOnlyList<InspectedEquipmentSlot> BuildEquippedSlots(
        Player target,
        bool stripHarmony,
        bool stripGuardian,
        bool stripSockets,
        bool stripAncient)
    {
        var equipped = target.Inventory?.EquippedItems;
        if (equipped is null)
        {
            return [];
        }

        var result = new List<InspectedEquipmentSlot>();
        foreach (var item in equipped
            .Where(x => x.ItemSlot >= InventoryConstants.FirstEquippableItemSlotIndex
                && x.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex
                && x.Definition is not null)
            .OrderBy(x => x.ItemSlot))
        {
            var definition = item.Definition!;
            var excellent = new List<InspectedItemOption>();
            var ancient = new List<InspectedItemOption>();
            var harmony = new List<InspectedItemOption>();
            var guardian = new List<InspectedItemOption>();
            var sockets = new List<InspectedItemOption>();
            var other = new List<InspectedItemOption>();

            var hasLuck = false;
            var optionLevel = 0;

            if (item.ItemOptions is not null)
            {
                foreach (var link in item.ItemOptions.OrderBy(x => x.Index))
                {
                    var typeId = link.ItemOption?.OptionType?.Id;
                    if (typeId == ItemOptionTypes.Luck.Id)
                    {
                        hasLuck = true;
                        continue;
                    }

                    if (typeId == ItemOptionTypes.Option.Id)
                    {
                        optionLevel = link.Level;
                        continue;
                    }

                    if (typeId == ItemOptionTypes.Excellent.Id)
                    {
                        excellent.Add(ToOption(item, link, "excellent"));
                        continue;
                    }

                    if (typeId == ItemOptionTypes.AncientOption.Id || typeId == ItemOptionTypes.AncientBonus.Id)
                    {
                        if (!stripAncient)
                        {
                            var kind = typeId == ItemOptionTypes.AncientBonus.Id ? "ancient_bonus" : "ancient";
                            ancient.Add(ToOption(item, link, kind));
                        }

                        continue;
                    }

                    if (typeId == ItemOptionTypes.HarmonyOption.Id)
                    {
                        if (!stripHarmony)
                        {
                            harmony.Add(ToOption(item, link, "harmony"));
                        }

                        continue;
                    }

                    if (typeId == ItemOptionTypes.GuardianOption.Id)
                    {
                        if (!stripGuardian)
                        {
                            guardian.Add(ToOption(item, link, "guardian"));
                        }

                        continue;
                    }

                    if (typeId == ItemOptionTypes.SocketOption.Id || typeId == ItemOptionTypes.SocketBonusOption.Id)
                    {
                        if (!stripSockets)
                        {
                            var kind = typeId == ItemOptionTypes.SocketBonusOption.Id ? "socket_bonus" : "socket";
                            sockets.Add(ToOption(item, link, kind));
                        }

                        continue;
                    }

                    other.Add(ToOption(item, link, typeId == ItemOptionTypes.Wing.Id ? "wing" : "other"));
                }
            }

            string? ancientSetName = null;
            var ancientDiscriminator = 0;
            if (!stripAncient && item.ItemSetGroups is not null)
            {
                var setEntry = item.ItemSetGroups.FirstOrDefault(x => x.AncientSetDiscriminator != 0);
                if (setEntry is not null)
                {
                    ancientDiscriminator = setEntry.AncientSetDiscriminator;
                    ancientSetName = setEntry.ItemSetGroup?.Name.ToString();
                }
            }

            var socketCount = stripSockets ? 0 : item.SocketCount;

            result.Add(new InspectedEquipmentSlot
            {
                Slot = item.ItemSlot,
                ItemGroup = definition.Group,
                ItemNumber = definition.Number,
                Name = definition.GetNameForLevel(item.Level),
                Level = item.Level,
                Durability = item.Durability,
                HasSkill = item.HasSkill,
                HasLuck = hasLuck,
                OptionLevel = optionLevel,
                AncientSetName = ancientSetName,
                AncientSetDiscriminator = ancientDiscriminator,
                SocketCount = socketCount,
                IsExcellent = excellent.Count > 0,
                IsAncient = ancient.Count > 0 || ancientDiscriminator != 0,
                HasHarmonyOption = harmony.Count > 0,
                HasGuardianOption = guardian.Count > 0,
                ExcellentOptions = excellent,
                AncientOptions = ancient,
                HarmonyOptions = harmony,
                GuardianOptions = guardian,
                SocketOptions = sockets,
                OtherOptions = other,
            });
        }

        return result;
    }

    private static InspectedItemOption ToOption(Item item, ItemOptionLink link, string optionKind)
    {
        var option = link.ItemOption;
        var level = option?.LevelType == LevelType.ItemLevel ? item.Level : link.Level;
        var powerUp = option?.LevelDependentOptions?.FirstOrDefault(x => x.Level == level)?.PowerUpDefinition
            ?? option?.PowerUpDefinition;
        var description = powerUp?.ToString() ?? option?.OptionType?.Name ?? string.Empty;

        return new InspectedItemOption(
            OptionKind: optionKind,
            OptionNumber: option?.Number ?? 0,
            SubOptionType: option?.SubOptionType ?? 0,
            Level: link.Level,
            Index: link.Index,
            Description: description);
    }

    private static string GetGuidKey(Guid characterId) => characterId.ToString("N");

    private static string GetCharacterKey(Character character)
        => character.Id != Guid.Empty
            ? GetGuidKey(character.Id)
            : $"name:{character.Name.Trim().ToUpperInvariant()}";

    private bool TryAcquireRateLimit(Character viewerChar, DateTime nowUtc, out int retryAfterMilliseconds)
    {
        var key = GetCharacterKey(viewerChar);
        var acquired = false;
        var retry = 0;

        this._lastInspectUtc.AddOrUpdate(
            key,
            _ =>
            {
                acquired = true;
                return nowUtc;
            },
            (_, lastUtc) =>
            {
                var elapsed = nowUtc - lastUtc;
                if (elapsed >= TimeSpan.Zero && elapsed < RateLimitWindow)
                {
                    retry = Math.Max(1, (int)Math.Ceiling((RateLimitWindow - elapsed).TotalMilliseconds));
                    return lastUtc;
                }

                acquired = true;
                return nowUtc;
            });

        retryAfterMilliseconds = retry;
        return acquired;
    }

    private void SetHideEquipmentByKey(string key, bool hide)
    {
        if (this._stateStore is null)
        {
            if (hide)
            {
                this._memoryPrivacy[key] = true;
            }
            else
            {
                this._memoryPrivacy.TryRemove(key, out _);
            }

            return;
        }

        this._stateStore.Update<EquipmentPrivacyState>(this._stateFileName, SectionKey, current =>
        {
            var next = current ?? new EquipmentPrivacyState();
            if (hide)
            {
                next.HiddenCharacters.Add(key);
            }
            else
            {
                next.HiddenCharacters.Remove(key);
            }

            return next;
        });
    }

    private bool IsHiddenByKey(string key)
    {
        if (this._stateStore is null)
        {
            return this._memoryPrivacy.TryGetValue(key, out var hidden) && hidden;
        }

        var state = this._stateStore.Read<EquipmentPrivacyState>(this._stateFileName, SectionKey);
        return state is not null && state.HiddenCharacters.Contains(key);
    }

    private sealed class EquipmentPrivacyState
    {
        public HashSet<string> HiddenCharacters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
