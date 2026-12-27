// <copyright file="CustomRanksPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Evaluates unlockable custom rank titles and persists each player's active title preference.</summary>
[Guid("b74f2d19-6a8c-4e05-9f31-1e8b4a7c2d53")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CustomRanksPlugIn_Name), Description = nameof(PlugInResources.CustomRanksPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CustomRanksPlugIn : IFeaturePlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<CustomRanksConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string SectionKey = "customRanks";

    /// <inheritdoc />
    public CustomRanksConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store adapter.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CustomRanksConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? this.SendStateAsync(player, requested: false)
            : default;

    /// <summary>Gets the active rank tier for <paramref name="player"/> (explicit selection if still unlocked, else highest priority unlocked).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The active rank tier, or <c>null</c> if none is unlocked or the plug-in is disabled.</returns>
    public CustomRankTierConfiguration? GetActiveRank(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled)
        {
            return null;
        }

        var unlocked = this.GetUnlockedRanks(player);
        if (unlocked.Count == 0)
        {
            return null;
        }

        if (player.SelectedCharacter is { } character)
        {
            var state = this.StateStore.Read<RanksStoreState>(settings.FileName, SectionKey);
            if (state is not null
                && state.SelectedByCharacter.TryGetValue(character.Name, out var selectedId)
                && !string.IsNullOrEmpty(selectedId)
                && unlocked.FirstOrDefault(x => string.Equals(x.Id, selectedId, StringComparison.OrdinalIgnoreCase)) is { } chosen)
            {
                return chosen;
            }
        }

        return unlocked[0];
    }

    /// <summary>Gets the localized active title string for <paramref name="player"/>, or <c>null</c> when none applies.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The formatted title string or <c>null</c>.</returns>
    public string? GetActiveTitleText(Player player)
        => this.GetActiveRank(player) is { } tier ? player.GetText(tier.TitleEn, tier.TitleVi) : null;

    /// <summary>Gets all currently unlocked rank tiers for <paramref name="player"/>, ordered descending by priority.</summary>
    /// <param name="player">The player.</param>
    /// <returns>Unlocked tiers.</returns>
    public IReadOnlyList<CustomRankTierConfiguration> GetUnlockedRanks(Player player)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled || player.Attributes is not { } attributes)
        {
            return [];
        }

        var state = this.StateStore.Read<RanksStoreState>(settings.FileName, SectionKey);
        var charName = player.SelectedCharacter?.Name;
        var extra = charName is not null && state is not null && state.ProgressByCharacter.TryGetValue(charName, out var p) ? p : null;

        var level = (int)attributes[Stats.Level];
        var masterLevel = (int)attributes[Stats.MasterLevel];
        var resets = (int)attributes[Stats.Resets];
        var vipLevel = (int)attributes[Stats.IsVip];
        var missionsClaimed = extra?.MissionsClaimed ?? 0;
        var arenaRating = extra?.ArenaRating ?? 0;
        var achievements = extra?.Achievements ?? [];

        return [.. settings.Tiers
            .Where(t => t.Enabled
                && level >= t.MinLevel
                && masterLevel >= t.MinMasterLevel
                && resets >= t.MinResets
                && vipLevel >= t.MinVipLevel
                && missionsClaimed >= t.MinMissionsClaimed
                && arenaRating >= t.MinArenaRating
                && (string.IsNullOrWhiteSpace(t.RequiredAchievementKey) || achievements.Contains(t.RequiredAchievementKey, StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(t => t.Priority)
            .ThenBy(t => t.Id, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Records missions claimed, arena rating, or achievement progress for rank evaluation.</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="missionsClaimed">Total claimed missions if known.</param>
    /// <param name="arenaRating">Current Arena rating if known.</param>
    /// <param name="achievementKey">Optional achievement key unlocked.</param>
    public void UpdateProgress(string characterName, int? missionsClaimed = null, int? arenaRating = null, string? achievementKey = null)
    {
        var settings = this.Configuration ??= new();
        this.StateStore.Update<RanksStoreState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            if (!next.ProgressByCharacter.TryGetValue(characterName, out var entry))
            {
                entry = new();
                next.ProgressByCharacter[characterName] = entry;
            }

            if (missionsClaimed is { } mc)
            {
                entry.MissionsClaimed = mc;
            }

            if (arenaRating is { } ar)
            {
                entry.ArenaRating = ar;
            }

            if (!string.IsNullOrWhiteSpace(achievementKey) && !entry.Achievements.Contains(achievementKey, StringComparer.OrdinalIgnoreCase))
            {
                entry.Achievements.Add(achievementKey);
            }

            return next;
        });
    }

    /// <summary>Selects a specific unlocked rank id, or <c>auto</c>/empty for automatic selection.</summary>
    /// <param name="player">The player.</param>
    /// <param name="rankId">Rank id or <c>auto</c>.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> SelectRankAsync(Player player, string? rankId)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled)
        {
            var off = player.GetText("Custom titles are disabled.", "Danh hiệu tùy chỉnh đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, off).ConfigureAwait(false);
            return (false, off);
        }

        if (player.SelectedCharacter is not { } character)
        {
            return (false, PlayerMessage.NotEnteredTheGame);
        }

        var normalized = rankId?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalized) || string.Equals(normalized, "auto", StringComparison.OrdinalIgnoreCase))
        {
            this.StateStore.Update<RanksStoreState>(settings.FileName, SectionKey, current =>
            {
                var next = current ?? new();
                next.SelectedByCharacter.Remove(character.Name);
                return next;
            });

            var autoMsg = player.GetText("Active title set to automatic (highest unlocked).", "Đã chuyển danh hiệu sang tự động (cao nhất đã mở).");
            await this.SendStateAsync(player, requested: true, success: true, autoMsg).ConfigureAwait(false);
            return (true, autoMsg);
        }

        var tier = settings.Tiers.FirstOrDefault(x => x.Enabled && string.Equals(x.Id, normalized, StringComparison.OrdinalIgnoreCase));
        if (tier is null)
        {
            var unknown = player.GetText($"Unknown title '{normalized}'.", $"Không tìm thấy danh hiệu '{normalized}'.");
            await this.SendStateAsync(player, requested: true, success: false, unknown).ConfigureAwait(false);
            return (false, unknown);
        }

        var unlocked = this.GetUnlockedRanks(player);
        if (!unlocked.Any(x => string.Equals(x.Id, tier.Id, StringComparison.OrdinalIgnoreCase)))
        {
            var locked = player.GetText(
                $"Title '{tier.Id}' is still locked for your character.",
                $"Bạn chưa mở khóa danh hiệu '{tier.Id}'.");
            await this.SendStateAsync(player, requested: true, success: false, locked).ConfigureAwait(false);
            return (false, locked);
        }

        this.StateStore.Update<RanksStoreState>(settings.FileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.SelectedByCharacter[character.Name] = tier.Id;
            return next;
        });

        var title = player.GetText(tier.TitleEn, tier.TitleVi);
        var ok = player.GetText($"Active title changed to {title}.", $"Đã đổi danh hiệu thành {title}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Sends the current custom ranks state JSON to <see cref="IHnmoCustomRanksViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
        => player.InvokeViewPlugInAsync<IHnmoCustomRanksViewPlugIn>(x => x.ShowCustomRanksStateAsync(this.BuildStateJson(player, success, message), requested));

    /// <summary>Serializes the custom ranks UI payload.</summary>
    /// <param name="player">The player.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>Serialized JSON string.</returns>
    public string BuildStateJson(Player player, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var unlocked = this.GetUnlockedRanks(player);
        var unlockedIds = unlocked.Select(x => x.Id).ToList();
        var active = this.GetActiveRank(player);
        var state = this.StateStore.Read<RanksStoreState>(settings.FileName, SectionKey);
        var cname = player.SelectedCharacter?.Name ?? string.Empty;
        var selectedMode = !string.IsNullOrEmpty(cname) && state is not null && state.SelectedByCharacter.TryGetValue(cname, out var sel)
            ? sel
            : "auto";

        return JsonSerializer.Serialize(new
        {
            v = 1,
            enabled = settings.Enabled,
            showByNameplate = settings.ShowByNameplate,
            showInChat = settings.ShowInChat,
            me = string.IsNullOrEmpty(cname) ? null : new
            {
                character = cname,
                selectedRankId = selectedMode,
                resolvedRankId = active?.Id ?? string.Empty,
                titleEn = active?.TitleEn ?? string.Empty,
                titleVi = active?.TitleVi ?? string.Empty,
                colorHex = active?.ColorHex ?? string.Empty,
                unlockedIds,
            },
            tiers = settings.Tiers.Where(x => x.Enabled).Select(t => new
            {
                id = t.Id,
                priority = t.Priority,
                titleEn = t.TitleEn,
                titleVi = t.TitleVi,
                colorHex = t.ColorHex,
                minLevel = t.MinLevel,
                minMasterLevel = t.MinMasterLevel,
                minResets = t.MinResets,
                minVipLevel = t.MinVipLevel,
                minMissionsClaimed = t.MinMissionsClaimed,
                requiredAchievementKey = t.RequiredAchievementKey,
            }),
            players = Array.Empty<object>(),
        });
    }

    internal static CustomRanksPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<CustomRanksPlugIn>();

    private sealed class RanksStoreState
    {
        public Dictionary<string, string> SelectedByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, CharacterProgress> ProgressByCharacter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CharacterProgress
    {
        public int MissionsClaimed { get; set; }

        public int ArenaRating { get; set; }

        public List<string> Achievements { get; set; } = [];
    }
}
