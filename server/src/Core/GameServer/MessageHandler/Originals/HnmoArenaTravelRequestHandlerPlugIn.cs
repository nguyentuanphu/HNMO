// <copyright file="HnmoArenaTravelRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles Arena travel, queue, match forfeit, ranking, and shop queries (F5:52).</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("34D38DD4-C1D1-1448-88C5-059511BF56C7")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoArenaTravelRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Query current Arena status, queue, match, schedules, and shop state.</summary>
    public const byte ActionQuery = 0;

    /// <summary>Join the Arena matchmaking queue for mode <c>Index</c> (1=1v1, 2=5v5, 3=BattleRoyale, 4=GuildWar).</summary>
    public const byte ActionJoinQueue = 1;

    /// <summary>Leave any active Arena matchmaking queue.</summary>
    public const byte ActionLeaveQueue = 2;

    /// <summary>Forfeit the player's active Arena match.</summary>
    public const byte ActionForfeit = 3;

    /// <summary>Query Arena player and guild leaderboards.</summary>
    public const byte ActionLeaderboard = 4;

    /// <summary>Query Arena Honor Points shop availability and balance (home realms only).</summary>
    public const byte ActionShop = 5;

    private const string UnavailableJson = "{\"enabled\":false,\"ok\":false,\"inArena\":false,\"schedules\":[],\"shopItems\":[],\"message\":\"unavailable\"}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public byte Key => 0x52;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <summary>Gets or sets the per-handler rate limiter.</summary>
    internal HnmoPacketRateLimiter RateLimiter { get; set; } = new(20, 10.0);

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, 6, 6, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoArenaTravelRequestRef)packet.Span;
        var action = request.Action;
        var index = request.Index;
        var shopPlugIn = HnmoF5HandlerGuards.GetFeature<ArenaShopPlugIn>(sender);
        var hasNotices = sender.GameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<ArenaScheduleNoticesPlugIn>().Any();
        var rulesPlugIn = sender.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerAttackRestrictionPlugIn>().OfType<ArenaTeamRulesPlugIn>().FirstOrDefault();
        var battleService = rulesPlugIn?.BattleService;
        var inArena = sender.GameContext.Realm == RealmKind.Arena;

        if (shopPlugIn is null && !hasNotices && rulesPlugIn is null && !inArena)
        {
            await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(UnavailableJson)).ConfigureAwait(false);
            return;
        }

        var ok = true;
        var error = string.Empty;
        var message = string.Empty;
        var includeLeaderboard = action == ActionLeaderboard;

        switch (action)
        {
            case ActionQuery:
                break;

            case ActionJoinQueue:
                if (battleService is null)
                {
                    ok = false;
                    error = "arena_service_unavailable";
                    message = sender.GetText("Arena matchmaking is currently unavailable.", "Hệ thống ghép trận Arena hiện không khả dụng.");
                }
                else if (HnmoF5HandlerGuards.HasOfferedItems(sender))
                {
                    ok = false;
                    error = "busy";
                    message = sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
                }
                else if (!battleService.JoinQueue(sender, (ArenaMode)index, out var joinError, out var startedMatch))
                {
                    ok = false;
                    error = joinError;
                    message = LocalizeQueueError(sender, joinError);
                }
                else
                {
                    message = startedMatch is not null
                        ? sender.GetText($"Arena {startedMatch.Mode} match started!", $"Trận Arena {startedMatch.Mode} đã bắt đầu!")
                        : sender.GetText("Joined Arena queue.", "Đã vào hàng chờ Arena.");
                }

                break;

            case ActionLeaveQueue:
                if (battleService is null || !battleService.LeaveQueue(sender))
                {
                    ok = false;
                    error = "not_queued";
                    message = sender.GetText("You are not in an Arena queue.", "Bạn không ở trong hàng chờ Arena.");
                }
                else
                {
                    message = sender.GetText("Left Arena queue.", "Đã rời hàng chờ Arena.");
                }

                break;

            case ActionForfeit:
                if (battleService is null || !await battleService.ForfeitAsync(sender).ConfigureAwait(false))
                {
                    ok = false;
                    error = "not_in_match";
                    message = sender.GetText("You are not in an active Arena match.", "Bạn không ở trong trận Arena nào.");
                }
                else
                {
                    message = sender.GetText("You forfeited the Arena match.", "Bạn đã bỏ cuộc trận Arena.");
                }

                break;

            case ActionLeaderboard:
                break;

            case ActionShop:
                if (inArena)
                {
                    ok = false;
                    error = "disabled_in_arena";
                    message = sender.GetText("Arena shop is only available on home realms.", "Cửa hàng Arena chỉ mở ở máy chủ gốc.");
                }

                break;

            default:
                ok = false;
                error = "invalid_action";
                message = sender.GetText("Unknown Arena action.", "Thao tác Arena không hợp lệ.");
                break;
        }

        if (!string.IsNullOrEmpty(message))
        {
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(message, MessageType.BlueNormal)).ConfigureAwait(false);
        }

        var now = sender.GameContext.Clock.UtcNow;
        var schedules = ArenaScheduleNoticesPlugIn.Schedules(now)
            .Select(s => new
            {
                kind = s.Kind,
                startUtc = s.StartUtc,
                durationMinutes = s.DurationMinutes,
            })
            .ToList();

        var shopCfg = shopPlugIn?.StateOf(sender.GameContext);
        var shopItems = (shopCfg?.Items ?? [])
            .Select(i => new
            {
                key = i.Key,
                group = i.Group,
                number = i.Number,
                pricePoints = i.PricePoints,
            })
            .ToList();

        var login = sender.Account?.LoginName ?? string.Empty;
        var rankingEntry = battleService?.RankingStore.GetEntry(login);
        var activeMatch = battleService?.GetActiveMatch(sender);
        var leaderboardLimit = Math.Clamp(index == 0 ? 20 : index, 1, 50);

        var json = JsonSerializer.Serialize(
            new
            {
                enabled = true,
                ok,
                error,
                message,
                action,
                index,
                realm = sender.GameContext.Realm.ToString(),
                inArena,
                queuedMode = battleService?.GetQueuedMode(sender).ToString() ?? nameof(ArenaMode.None),
                queueCounts = battleService?.GetQueueCounts(),
                match = activeMatch is null ? null : new
                {
                    matchId = activeMatch.MatchId,
                    mode = activeMatch.Mode.ToString(),
                    state = activeMatch.State.ToString(),
                    teamAScore = activeMatch.TeamAScore,
                    teamBScore = activeMatch.TeamBScore,
                    killTarget = activeMatch.KillTarget,
                    participants = activeMatch.Participants.Select(p => new
                    {
                        name = p.CharacterName,
                        team = p.Team.ToString(),
                        kills = p.Kills,
                        deaths = p.Deaths,
                        active = p.IsActive,
                    }),
                },
                points = rankingEntry?.Points ?? 0,
                rating = rankingEntry?.Rating ?? ArenaRankingEntry.DefaultRating,
                leaderboard = includeLeaderboard && battleService is not null
                    ? battleService.RankingStore.GetTopPlayers(leaderboardLimit).Select(e => new
                    {
                        name = e.CharacterName,
                        rating = e.Rating,
                        points = e.Points,
                        wins = e.Wins,
                        losses = e.Losses,
                        kills = e.Kills,
                        deaths = e.Deaths,
                    })
                    : null,
                guildLeaderboard = includeLeaderboard && battleService is not null
                    ? battleService.RankingStore.GetTopGuilds(leaderboardLimit).Select(g => new
                    {
                        guildId = g.GuildId,
                        rating = g.Rating,
                        wins = g.Wins,
                        losses = g.Losses,
                    })
                    : null,
                schedules,
                shopEnabled = shopCfg is not null,
                shopItems,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(json)).ConfigureAwait(false);
    }

    private static string LocalizeQueueError(Player sender, string error) => error switch
    {
        "invalid_mode" => sender.GetText("Invalid Arena mode.", "Chế độ Arena không hợp lệ."),
        "wrong_realm" => sender.GetText("Arena queues are only available inside the Arena realm.", "Chỉ có thể ghép trận trong máy chủ Arena."),
        "dead" => sender.GetText("You cannot join Arena while dead.", "Không thể vào Arena khi đang chết."),
        "busy" => sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước."),
        "no_guild" => sender.GetText("You must belong to a guild for Guild War.", "Bạn phải ở trong bang hội để tham gia Đại Chiến Bang Hội."),
        "already_queued" => sender.GetText("You are already in an Arena queue.", "Bạn đang ở trong hàng chờ Arena."),
        "in_match" => sender.GetText("You are already in an active Arena match.", "Bạn đang ở trong trận Arena."),
        _ => sender.GetText("Could not join Arena queue.", "Không thể vào hàng chờ Arena."),
    };
}
