// <copyright file="PlayerRankingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Builds cached character/guild rankings and handles bulk stat point allocation.</summary>
[Guid("8b5c1f42-9e04-4a7d-b621-3c8f9d0e2a45")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerRankingPlugIn_Name), Description = nameof(PlugInResources.PlayerRankingPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PlayerRankingPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<PlayerRankingConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<IGameContext, CachedSnapshot> _cache = [];

    /// <inheritdoc />
    public PlayerRankingConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PlayerRankingConfiguration();

    /// <summary>Gets the ranked character entries for <paramref name="context"/> (cached up to <see cref="PlayerRankingConfiguration.CacheSeconds"/>).</summary>
    /// <param name="context">The game context.</param>
    /// <returns>Sorted character ranking rows.</returns>
    public async ValueTask<IReadOnlyList<RankingEntry>> GetTopCharactersAsync(IGameContext context)
    {
        var settings = this.Configuration ??= new();
        if (!settings.EnableRankings)
        {
            return [];
        }

        var now = context.Clock.UtcNow;
        var cached = this._cache.GetOrCreateValue(context);
        var cacheSpan = TimeSpan.FromSeconds(Math.Clamp(settings.CacheSeconds, 0, 3600));
        if (cached.Entries.Count > 0 && now - cached.TimestampUtc < cacheSpan)
        {
            return cached.Entries;
        }

        var topCount = Math.Clamp(settings.TopCount, 1, 200);
        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        var entries = players
            .Where(p => p.SelectedCharacter is not null && p.Attributes is not null)
            .Select(p =>
            {
                var attrs = p.Attributes!;
                var resets = (int)attrs[Stats.Resets];
                var masterLevel = (int)attrs[Stats.MasterLevel];
                var level = (int)attrs[Stats.Level];
                var className = p.SelectedCharacter!.CharacterClass?.Name ?? string.Empty;
                return new RankingEntry(
                    p.SelectedCharacter.Name,
                    className,
                    resets,
                    level,
                    masterLevel,
                    settings.ShowOnlineStatus && p is not Offline.OfflinePlayer,
                    p.GuildStatus?.GuildId);
            })
            .OrderByDescending(e => e.Resets)
            .ThenByDescending(e => e.MasterLevel)
            .ThenByDescending(e => e.Level)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Take(topCount)
            .ToList();

        cached.Entries = entries;
        cached.TimestampUtc = now;
        return entries;
    }

    /// <summary>Allocates bulk stat points on <paramref name="player"/> when <see cref="PlayerRankingConfiguration.EnableBulkAddStats"/> is enabled.</summary>
    /// <param name="player">The player.</param>
    /// <param name="statShortName">Stat alias (<c>str</c>, <c>agi</c>, <c>vit</c>, <c>ene</c>, <c>cmd</c>).</param>
    /// <param name="amount">Number of points to add.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> HandleBulkAddStatsAsync(Player player, string statShortName, int amount)
    {
        var settings = this.Configuration ??= new();
        if (!settings.EnableBulkAddStats)
        {
            var disabled = player.GetText("Bulk add stats is disabled.", "Cộng điểm nhanh đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        if (amount <= 0 || amount > ushort.MaxValue)
        {
            var invalid = player.GetText("Amount must be between 1 and 65535.", "Số điểm phải từ 1 đến 65535.");
            await this.SendStateAsync(player, requested: true, success: false, invalid).ConfigureAwait(false);
            return (false, invalid);
        }

        var beforePoints = player.SelectedCharacter?.LevelUpPoints ?? 0;
        await AddStatChatCommandPlugIn.AddAsync(player, statShortName, (ushort)amount).ConfigureAwait(false);
        var afterPoints = player.SelectedCharacter?.LevelUpPoints ?? 0;
        var added = afterPoints < beforePoints;
        var message = added
            ? player.GetText($"Added {beforePoints - afterPoints} points to {statShortName}.", $"Đã cộng {beforePoints - afterPoints} điểm vào {statShortName}.")
            : player.GetText("Could not add stat points.", "Không thể cộng điểm chỉ số.");
        await this.SendStateAsync(player, requested: true, added, message).ConfigureAwait(false);
        return (added, message);
    }

    /// <summary>Allocates multiple character stat points atomically when <see cref="PlayerRankingConfiguration.EnableBulkAddStats"/> is enabled.</summary>
    /// <param name="player">The player.</param>
    /// <param name="allocations">Map of stat alias (<c>str</c>, <c>agi</c>, <c>vit</c>, <c>ene</c>, <c>cmd</c>) to non-negative point amounts.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> HandleBulkAddStatsAsync(Player player, IReadOnlyDictionary<string, int> allocations)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        var settings = this.Configuration ??= new();
        if (!settings.EnableBulkAddStats)
        {
            var disabled = player.GetText("Bulk add stats is disabled.", "Cộng điểm nhanh đang tắt.");
            await this.SendStateAsync(player, requested: true, success: false, disabled).ConfigureAwait(false);
            return (false, disabled);
        }

        if (player.SelectedCharacter is not { } character || player.Attributes is not { } attributes)
        {
            var missing = PlayerMessage.NotEnteredTheGame;
            await this.SendStateAsync(player, requested: true, success: false, missing).ConfigureAwait(false);
            return (false, missing);
        }

        var validated = new List<(string Key, HNMO.DataModel.Configuration.StatAttributeDefinition Def, HNMO.AttributeSystem.AttributeDefinition Stat, int Amount)>();
        long total = 0;
        foreach (var (rawKey, amount) in allocations)
        {
            if (amount < 0 || amount > ushort.MaxValue)
            {
                var invalid = player.GetText("Amount must be between 0 and 65535.", "Số điểm phải từ 0 đến 65535.");
                await this.SendStateAsync(player, requested: true, success: false, invalid).ConfigureAwait(false);
                return (false, invalid);
            }

            if (amount == 0)
            {
                continue;
            }

            if (StatNames.Find(player, rawKey, out _) is not { Attribute: { } stat, IncreasableByPlayer: true } definition)
            {
                var unknown = player.GetText($"Stat '{rawKey}' cannot be increased.", $"Không thể cộng chỉ số '{rawKey}'.");
                await this.SendStateAsync(player, requested: true, success: false, unknown).ConfigureAwait(false);
                return (false, unknown);
            }

            var max = StatNames.GetMaximum(definition);
            if (attributes[stat] + amount > max)
            {
                var capped = player.GetText($"Stat '{rawKey}' would exceed its maximum ({max}).", $"Chỉ số '{rawKey}' vượt quá tối đa ({max}).");
                await this.SendStateAsync(player, requested: true, success: false, capped).ConfigureAwait(false);
                return (false, capped);
            }

            total += amount;
            validated.Add((rawKey, definition, stat, amount));
        }

        if (validated.Count == 0)
        {
            var empty = player.GetText("Enter at least one stat amount greater than 0.", "Nhập ít nhất một chỉ số lớn hơn 0.");
            await this.SendStateAsync(player, requested: true, success: false, empty).ConfigureAwait(false);
            return (false, empty);
        }

        if (player.CurrentMiniGame is not null && total > 1)
        {
            var denied = PlayerMessage.AddingMultiplePointsWhileMiniGameNotAllowed;
            await this.SendStateAsync(player, requested: true, success: false, denied).ConfigureAwait(false);
            return (false, denied);
        }

        if (total > character.LevelUpPoints)
        {
            var notEnough = PlayerMessage.NotEnoughLevelUpPointsAvailable;
            await this.SendStateAsync(player, requested: true, success: false, notEnough).ConfigureAwait(false);
            return (false, notEnough);
        }

        var action = new IncreaseStatsAction();
        foreach (var (_, _, stat, amount) in validated)
        {
            await action.IncreaseStatsAsync(player, stat, (ushort)amount).ConfigureAwait(false);
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
        var summary = string.Join(", ", validated.Select(v => $"{v.Key}+{v.Amount}"));
        var ok = player.GetText($"Added stat points: {summary}.", $"Đã cộng điểm: {summary}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);
    }

    /// <summary>Sends the ranking state JSON payload via <see cref="IHnmoRankingViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
    {
        var entries = await this.GetTopCharactersAsync(player.GameContext).ConfigureAwait(false);
        var settings = this.Configuration ??= new();
        var myName = player.SelectedCharacter?.Name;
        var myEntry = myName is null ? null : entries.Select((e, i) => (Entry: e, Rank: i + 1)).FirstOrDefault(x => string.Equals(x.Entry.Name, myName, StringComparison.OrdinalIgnoreCase)).Entry;
        var myRankIndex = myEntry is null ? 0 : entries.Select((e, i) => (e, i + 1)).First(x => string.Equals(x.e.Name, myName, StringComparison.OrdinalIgnoreCase)).Item2;

        var charRows = entries.Select((e, i) => new
        {
            rank = i + 1,
            name = e.Name,
            className = e.CharacterClass,
            level = e.Level,
            masterLevel = e.MasterLevel,
            resets = e.Resets,
            online = e.Online,
        }).ToList();

        var onlineRows = settings.ShowOnlineLeaderboard
            ? entries.Where(e => e.Online).Select((e, i) => new
            {
                rank = i + 1,
                name = e.Name,
                className = e.CharacterClass,
                level = e.Level,
                masterLevel = e.MasterLevel,
                resets = e.Resets,
                mapName = string.Empty,
            }).ToList()
            : [];

        var payload = JsonSerializer.Serialize(new
        {
            enableRankings = settings.EnableRankings,
            enableBulkAddStats = settings.EnableBulkAddStats,
            showOnline = settings.ShowOnlineLeaderboard,
            showGuilds = settings.ShowGuildRankings,
            showEvents = settings.ShowEventRankings,
            topCount = settings.TopCount,
            updatedAtUtc = player.GameContext.Clock.UtcNow.ToString("O"),
            myRank = player.SelectedCharacter is null ? null : new
            {
                name = player.SelectedCharacter.Name,
                rank = myRankIndex,
                level = (int)(player.Attributes?[Stats.Level] ?? 1),
                masterLevel = (int)(player.Attributes?[Stats.MasterLevel] ?? 0),
                resets = (int)(player.Attributes?[Stats.Resets] ?? 0),
                levelUpPoints = player.SelectedCharacter.LevelUpPoints,
            },
            characters = charRows,
            online = onlineRows,
            guilds = Array.Empty<object>(),
            events = Array.Empty<object>(),
        });

        await player.InvokeViewPlugInAsync<IHnmoRankingViewPlugIn>(x => x.ShowRankingStateAsync(payload, requested)).ConfigureAwait(false);
    }

    internal static PlayerRankingPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<PlayerRankingPlugIn>();

    /// <summary>Represents a character entry in the leaderboard.</summary>
    /// <param name="Name">Character name.</param>
    /// <param name="CharacterClass">Class name.</param>
    /// <param name="Resets">Reset count.</param>
    /// <param name="Level">Normal level.</param>
    /// <param name="MasterLevel">Master level.</param>
    /// <param name="Online">Whether currently online.</param>
    /// <param name="GuildId">Guild identifier if any.</param>
    public sealed record RankingEntry(string Name, string CharacterClass, int Resets, int Level, int MasterLevel, bool Online, uint? GuildId);

    private sealed class CachedSnapshot
    {
        public DateTime TimestampUtc { get; set; } = DateTime.MinValue;

        public IReadOnlyList<RankingEntry> Entries { get; set; } = [];
    }
}
