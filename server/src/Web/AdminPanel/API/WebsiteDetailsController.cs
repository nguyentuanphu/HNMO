// <copyright file="WebsiteDetailsController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

/// <summary>
/// The website's slower-changing data, read from the server: the character ranking (level, master level,
/// resets), the event rankings, the upcoming event start times and the configured drop groups. Only
/// public game facts: permitted character names and scores, never accounts. Ranking candidates are cached briefly.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/website/details")]
public sealed class WebsiteDetailsController(
    IDictionary<int, IGameServer> servers,
    IPersistenceContextProvider persistence,
    MiniGameReadOperations miniGames,
    IMemoryCache cache,
    ILogger<WebsiteDetailsController> logger) : ControllerBase
{
    private const int RankingSize = 20;
    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(15);
    private static readonly SemaphoreSlim Refresh = new(1, 1);
    private static (DateTime At, bool IncludeBots, DetailsData Value)? _cache;

    /// <summary>Gets the rankings, upcoming events and drop groups.</summary>
    /// <returns>The details, or 503 while no game server runs.</returns>
    [HttpGet]
    public async Task<IActionResult> GetAsync()
    {
        var running = servers.Values.OfType<GameServer>().OrderBy(server => server.Context.Id).ToArray();
        if (running.Length == 0)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var includeBots = ShouldIncludeBotsInRankings(running[0]);
        this.Response.Headers.CacheControl = "no-store";
        if (_cache is { } cached && cached.IncludeBots == includeBots && DateTime.UtcNow - cached.At < CacheTime)
        {
            return this.Ok(await this.PublishAsync(cached.Value, running[0].Context.Configuration, running[0].Context.ServerTimeZone).ConfigureAwait(false));
        }

        DetailsData value;
        await Refresh.WaitAsync(this.HttpContext.RequestAborted).ConfigureAwait(false);
        try
        {
            if (_cache is { } fresh && fresh.IncludeBots == includeBots && DateTime.UtcNow - fresh.At < CacheTime)
            {
                value = fresh.Value;
            }
            else
            {
                value = await this.ReadAsync(running, includeBots).ConfigureAwait(false);
                _cache = (DateTime.UtcNow, includeBots, value);
            }
        }
        finally
        {
            Refresh.Release();
        }

        return this.Ok(await this.PublishAsync(value, running[0].Context.Configuration, running[0].Context.ServerTimeZone).ConfigureAwait(false));
    }

    private static bool ShouldIncludeBotsInRankings(GameServer server)
        => BotFairnessRules.ShouldShowBotsOnRankings(server.Context);

    private async Task<DetailsData> ReadAsync(GameServer[] running, bool includeBots)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var characters = await this.TryAsync("character ranking", () => this.CharactersAsync(running[0].Context.Configuration, includeBots, cancellationToken)).ConfigureAwait(false);
        var realCharacters = includeBots
            ? await this.TryAsync("real character ranking", () => this.CharactersAsync(running[0].Context.Configuration, false, cancellationToken)).ConfigureAwait(false)
            : null;
        return new(
            characters,
            await this.TryAsync("event rankings", () => this.EventRankingsAsync(cancellationToken)).ConfigureAwait(false),
            await this.TryAsync("event schedule", () => Task.FromResult(Upcoming(running))).ConfigureAwait(false),
            await this.TryAsync("drop groups", () => Task.FromResult(Drops(running[0]))).ConfigureAwait(false),
            includeBots,
            realCharacters);
    }

    /// <summary>What the website gets of the data; without the rankings while the host doesn't have the community pages.</summary>
    /// <param name="data">The data.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="serverTimeZone">The time zone of the server.</param>
    /// <returns>The answer.</returns>
    internal async Task<object> PublishAsync(DetailsData data, GameConfiguration configuration, TimeZoneInfo serverTimeZone)
    {
        var rankings = await this.TryAsync("ranking visibility", () => this.ProjectRankingsAsync(data, configuration, serverTimeZone)).ConfigureAwait(false);

        // Also read while they are not shown: the month's first in the hall of fame is written down here.
        var isShown = CommunityPages.AreShown;
        var published = isShown ? rankings : null;
        return new
        {
            updatedAt = DateTimeOffset.UtcNow,
            shown = isShown,
            characters = published?.Characters,
            eventRankings = published?.EventRankings,
            hallOfFame = published?.HallOfFame,
            bannedCharacters = published?.BannedCharacters,
            data.Upcoming,
            data.Drops,
        };
    }

    private async Task<PublishedRankings> ProjectRankingsAsync(DetailsData data, GameConfiguration configuration, TimeZoneInfo serverTimeZone)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var settings = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(
            persistence, typeof(WebsitePlugIn), cancellationToken).ConfigureAwait(false);
        var showNames = settings is { TrackerShowCharacterNames: true };
        var showBans = settings is { TrackerShowCharacterNames: true, PublishBannedCharacters: true };
        var now = DateTime.UtcNow;
        var bans = showBans
            ? cache.GetOrCreate("website-character-bans", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheTime;
                return BanManagerService.Default.Search(null, BanTargetKind.CharacterBan, true, now, limit: RankingSize).Items;
            }) ?? []
            : [];
        var hofEntries = WebsiteHallOfFameStore.ReadEntriesSafely();
        var hofIds = hofEntries.Where(e => e.CharacterId is { } id && id != Guid.Empty)
            .Select(e => e.CharacterId!.Value)
            .Distinct()
            .ToArray();
        using var context = persistence.CreateNewPlayerContext(configuration);
        var hofOwnersById = hofIds.Length > 0
            ? await context.ReadCharactersByIdsAsync(hofIds, cancellationToken).ConfigureAwait(false)
            : [];
        var names = (data.Characters ?? []).Select(entry => entry.Name)
            .Concat((data.EventRankings ?? []).SelectMany(board => board.Entries).Select(entry => entry.CharacterName))
            .Concat(bans.Select(ban => ban.TargetDisplay))
            .Concat(hofEntries.Select(entry => entry.Name))
            .Concat(hofOwnersById.Select(owner => owner.Character));
        var owners = await context.ReadRankingOwnersAsync(names, cancellationToken).ConfigureAwait(false);
        var rankingOwners = data.IncludeBots && data.Characters is { Count: > 0 }
            ? await context.ReadCharacterRankingOwnersAsync(data.Characters.Select(entry => entry.Name), includeBots: true, cancellationToken).ConfigureAwait(false)
            : owners;
        var privacy = WebsiteTrackerPrivacyStore.Open();
        var blocked = privacy.ReadOptOuts(
            owners.Select(owner => owner.Account)
                .Concat(rankingOwners.Select(owner => owner.Account))
                .Concat(hofOwnersById.Select(owner => owner.Account)));
        var visible = owners.GroupBy(owner => owner.Character, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var visibleForBoard = data.IncludeBots
            ? rankingOwners.GroupBy(owner => owner.Character, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase)
            : visible;

        bool CanPublish(string character, bool ranking) => visible.TryGetValue(character, out var owner)
            && IsPublicCandidate(character, owner.Account, owner.State, blocked, ranking);

        bool CanPublishOnCharacterBoard(string character) => visibleForBoard.TryGetValue(character, out var owner)
            && IsPublicCandidate(character, owner.Account, owner.State, blocked, true);

        // Hall of Fame champion MUST always be a real player (checked against non-bot owners and non-bot rows).
        var realChampion = (data.RealCharacters ?? data.Characters)?.FirstOrDefault(entry => CanPublish(entry.Name, true));
        if (realChampion is not null)
        {
            var championId = visible.TryGetValue(realChampion.Name, out var championOwner) && championOwner.CharacterId != Guid.Empty
                ? championOwner.CharacterId
                : (Guid?)null;
            WebsiteHallOfFameStore.TryRecordCurrentMonthSafely(
                now,
                new WebsiteHallOfFameStore.HallOfFameCandidate(
                    realChampion.Name,
                    realChampion.CharacterClassName,
                    realChampion.Level,
                    realChampion.MasterLevel,
                    realChampion.Resets,
                    championId),
                serverTimeZone);
        }

        var eligibleCharacters = data.Characters?.Select((entry, index) => (Entry: entry, Rank: index + 1))
                .Where(row => CanPublishOnCharacterBoard(row.Entry.Name))
                .ToArray();

        var currentNamesById = hofOwnersById.ToDictionary(owner => owner.CharacterId, owner => owner.Character);
        var hallOfFame = WebsiteHallOfFameStore.ReadAllSafely(
            showNames,
            currentNamesById,
            name => !visible.TryGetValue(name, out var owner) || !blocked.Contains(WebsiteTrackerPrivacyStore.Key(owner.Account)),
            now,
            serverTimeZone);
        var characters = eligibleCharacters?
                .Select(row => new { row.Rank, name = showNames ? row.Entry.Name : null, className = row.Entry.CharacterClassName, row.Entry.Level, row.Entry.MasterLevel, row.Entry.Resets }).ToArray();
        var eventRankings = data.EventRankings?.Select(board => new
            {
                board.Type,
                entries = board.Entries.Where(entry => CanPublish(entry.CharacterName, true))
                    .Select(entry => new { entry.Rank, name = showNames ? entry.CharacterName : null, entry.ClassName, score = entry.TotalScore, games = entry.GameCount }).ToArray(),
            }).ToArray();
        var bannedCharacters = showBans
            ? bans.Where(ban => ban.IsEnforcedAt(now) && CanPublish(ban.TargetDisplay, false))
                .DistinctBy(ban => ban.TargetDisplay, StringComparer.OrdinalIgnoreCase)
                .Select(ban => new PublicCharacterBan(ban.TargetDisplay, ban.ReasonEn, ban.ReasonVi, ban.ExpiresAtUtc))
                .ToArray()
            : null;
        return new PublishedRankings(characters, eventRankings, hallOfFame, bannedCharacters);
    }

    internal static bool IsPublicCandidate(string character, string login, AccountState state, IReadOnlySet<string> optOuts, bool ranking)
        => !string.IsNullOrWhiteSpace(login) && character is { Length: > 0 and <= 10 }
            && character.All(c => char.IsLetterOrDigit(c) || c is '_' or '-')
            && !string.Equals(character, login, StringComparison.OrdinalIgnoreCase)
            && !HNMO.Interfaces.TestAccountRegistry.IsTestAccount(login)
            && !optOuts.Contains(WebsiteTrackerPrivacyStore.Key(login))
            && (!ranking || state is not (AccountState.Banned or AccountState.TemporarilyBanned));

    private async Task<T?> TryAsync<T>(string part, Func<Task<T>> read)
        where T : class
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "The website's {Part} couldn't be read.", part);
            return null;
        }
    }

    private async Task<IReadOnlyList<CharacterSummary>> CharactersAsync(GameConfiguration configuration, bool includeBots, CancellationToken cancellationToken)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        return await context.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, RankingSize, includeBots, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<EventRanking>> EventRankingsAsync(CancellationToken cancellationToken)
    {
        var first = await miniGames.LeaderboardAsync(null, null, cancellationToken).ConfigureAwait(false);
        var rankings = new List<EventRanking>();
        foreach (var type in first.AvailableTypes.Take(6))
        {
            var board = type == first.MiniGameType ? first : await miniGames.LeaderboardAsync(type, null, cancellationToken).ConfigureAwait(false);
            rankings.Add(new(type.ToString(), board.Entries.Take(10).ToArray()));
        }

        return rankings;
    }

    /// <summary>The ranking of one event.</summary>
    internal sealed record EventRanking(string Type, MiniGameLeaderboardEntry[] Entries);

    private sealed record PublishedRankings(
        object? Characters,
        object? EventRankings,
        IReadOnlyList<WebsiteHallOfFameStore.HallOfFameRow>? HallOfFame,
        PublicCharacterBan[]? BannedCharacters);

    /// <summary>Publicly visible character ban row (character name, reason, end time).</summary>
    internal sealed record PublicCharacterBan(string Name, string ReasonEn, string ReasonVi, DateTime? ExpiresAtUtc);

    /// <summary>The data as it was read, before the visibility rules.</summary>
    internal sealed record DetailsData(IReadOnlyList<CharacterSummary>? Characters, IReadOnlyList<EventRanking>? EventRankings, object? Upcoming, object? Drops, bool IncludeBots = false, IReadOnlyList<CharacterSummary>? RealCharacters = null);

    private static object Upcoming(GameServer[] running)
    {
        var now = DateTime.UtcNow;
        var english = CultureInfo.GetCultureInfo("en");
        var vietnamese = CultureInfo.GetCultureInfo("vi");
        return running.Select(server =>
        {
            var context = server.Context;
            var inEnglish = UpcomingEvents.Get(context.PlugInManager, now, context.ServerTimeZone, TimeSpan.FromHours(24), english);
            var inVietnamese = UpcomingEvents.Get(context.PlugInManager, now, context.ServerTimeZone, TimeSpan.FromHours(24), vietnamese);
            return new
            {
                serverId = context.Id,
                events = inEnglish.Select((entry, index) => new
                {
                    name = entry.Name,
                    nameVi = index < inVietnamese.Count ? inVietnamese[index].Name : entry.Name,
                    startsAt = DateTime.SpecifyKind(entry.StartsAtUtc, DateTimeKind.Utc),
                }).ToList(),
            };
        }).ToList();
    }

    private static object Drops(GameServer server)
    {
        return server.Context.Configuration.DropItemGroups
            .Where(group => group.Chance > 0)
            .OrderByDescending(group => group.Chance)
            .Take(60)
            .Select(group => new
            {
                name = group.Description.ToString(),
                chancePercent = Math.Round(group.Chance * 100, 4),
                minimumMonsterLevel = group.MinimumMonsterLevel,
                maximumMonsterLevel = group.MaximumMonsterLevel,
                monster = group.Monster?.Designation.ToString(),
                itemType = group.ItemType.ToString(),
                itemCount = group.PossibleItems.Count,
            }).ToList();
    }
}
