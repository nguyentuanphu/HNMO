// <copyright file="HnmoArenaTravelRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles Arena travel, queue, and points shop requests (F5:52) and emits S2C F5:53 envelopes.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("34D38DD4-C1D1-1448-88C5-059511BF56C7")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class HnmoArenaTravelRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Query current Arena status, queues, rankings, and shop state.</summary>
    public const byte ActionQuery = 0;

    /// <summary>Request travel / one-time SSO login ticket to the Arena realm.</summary>
    public const byte ActionTravel = 1;

    /// <summary>Join the 1v1 ranked duel queue.</summary>
    public const byte ActionRankedJoin = 2;

    /// <summary>Leave the 1v1 ranked duel queue.</summary>
    public const byte ActionRankedLeave = 3;

    /// <summary>Buy an item from the Arena points shop by <c>Index</c> (requires full 6-byte packet).</summary>
    public const byte ActionShopBuy = 4;

    /// <summary>Join the team battle queue.</summary>
    public const byte ActionTeamJoin = 5;

    /// <summary>Leave the team battle queue.</summary>
    public const byte ActionTeamLeave = 6;

    /// <summary>Join the battle royale queue.</summary>
    public const byte ActionRoyaleJoin = 7;

    /// <summary>Leave the battle royale queue.</summary>
    public const byte ActionRoyaleLeave = 8;

    /// <summary>Join the guild war queue.</summary>
    public const byte ActionGuildWarJoin = 9;

    /// <summary>Leave the guild war queue.</summary>
    public const byte ActionGuildWarLeave = 10;

    private const int FullPacketLength = 6;
    private const string UnavailableJson = "{\"enabled\":false,\"inArena\":false,\"account\":\"\",\"ticket\":\"\",\"message\":\"unavailable\",\"ranked\":null,\"team\":null,\"royale\":null,\"guildWar\":null,\"shop\":null}";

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
        if (!HnmoF5HandlerGuards.TryEnter(player, packet.Span, FullPacketLength, FullPacketLength, this.RateLimiter, out var sender))
        {
            return;
        }

        var request = (HnmoArenaTravelRequestRef)packet.Span;
        var action = request.Action;
        var index = request.Index;
        if (action == ActionShopBuy && packet.Length < FullPacketLength)
        {
            return;
        }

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

        var shopCfg = shopPlugIn?.StateOf(sender.GameContext);
        var ticket = string.Empty;
        var message = string.Empty;

        switch (action)
        {
            case ActionQuery:
                break;

            case ActionTravel:
                message = inArena
                    ? sender.GetText("You are already in the Arena realm.", "Bạn đang ở máy chủ Arena.")
                    : sender.GetText("Arena travel ticket service is unavailable.", "Dịch vụ vé chuyển máy chủ Arena hiện không khả dụng.");
                break;

            case ActionRankedJoin:
                message = HandleJoin(sender, battleService, ArenaMode.Duel1v1);
                break;

            case ActionRankedLeave:
                message = HandleLeave(sender, battleService, ArenaMode.Duel1v1);
                break;

            case ActionShopBuy:
                message = await HandleShopBuyAsync(sender, shopPlugIn, shopCfg, battleService, inArena, index).ConfigureAwait(false);
                break;

            case ActionTeamJoin:
                message = HandleJoin(sender, battleService, ArenaMode.Team5v5);
                break;

            case ActionTeamLeave:
                message = HandleLeave(sender, battleService, ArenaMode.Team5v5);
                break;

            case ActionRoyaleJoin:
                message = HandleJoin(sender, battleService, ArenaMode.BattleRoyale);
                break;

            case ActionRoyaleLeave:
                message = HandleLeave(sender, battleService, ArenaMode.BattleRoyale);
                break;

            case ActionGuildWarJoin:
                message = HandleJoin(sender, battleService, ArenaMode.GuildWar);
                break;

            case ActionGuildWarLeave:
                message = HandleLeave(sender, battleService, ArenaMode.GuildWar);
                break;

            default:
                message = sender.GetText("Unknown Arena action.", "Thao tác Arena không hợp lệ.");
                break;
        }

        if (!string.IsNullOrEmpty(message))
        {
            await sender.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(message, MessageType.BlueNormal)).ConfigureAwait(false);
        }

        var account = sender.Account?.LoginName ?? string.Empty;
        var rankingEntry = battleService?.RankingStore.GetEntry(account);
        var points = rankingEntry?.Points ?? 0;

        object? ranked = null;
        object? team = null;
        object? royale = null;
        object? guildWar = null;
        object? shop = null;

        if (inArena)
        {
            var queuedMode = battleService?.GetQueuedMode(sender) ?? ArenaMode.None;
            var queueCounts = battleService?.GetQueueCounts();
            var activeMatch = battleService?.GetActiveMatch(sender);
            var topRows = BuildRankRows(battleService?.RankingStore.GetTopPlayers(20));

            ranked = new
            {
                rating = rankingEntry?.Rating ?? ArenaRankingEntry.DefaultRating,
                wins = rankingEntry?.Wins ?? 0,
                losses = rankingEntry?.Losses ?? 0,
                weekWins = 0,
                weekLosses = 0,
                queued = queuedMode == ArenaMode.Duel1v1,
                inDuel = activeMatch?.Mode == ArenaMode.Duel1v1,
                waiting = queueCounts is not null && queueCounts.TryGetValue(nameof(ArenaMode.Duel1v1), out var rc) ? rc : 0,
                top = topRows,
                week = topRows,
            };

            team = BuildTeamState(sender, battleService, queuedMode, queueCounts, activeMatch);
            royale = BuildRoyaleState(sender, queuedMode, queueCounts, activeMatch);
            guildWar = await BuildGuildWarStateAsync(sender, battleService, queuedMode, queueCounts, activeMatch).ConfigureAwait(false);
        }
        else
        {
            var shopItems = (shopCfg?.Items ?? [])
                .Select((item, itemIndex) => BuildShopItem(sender, item, itemIndex))
                .ToList();
            shop = new
            {
                points,
                items = shopItems,
            };
        }

        var json = JsonSerializer.Serialize(
            new
            {
                inArena,
                account,
                ticket,
                message,
                ranked,
                team,
                royale,
                guildWar,
                shop,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(v => v.ShowArenaTravelAsync(json)).ConfigureAwait(false);
    }

    private static ShopItemDto BuildShopItem(Player sender, ArenaShopItem item, int index)
    {
        var def = sender.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == item.Group && d.Number == item.Number);
        var defaultName = def?.Name.ToString();
        if (string.IsNullOrWhiteSpace(defaultName))
        {
            defaultName = item.Key;
        }

        return new ShopItemDto(
            index,
            !string.IsNullOrWhiteSpace(item.Category) ? item.Category : "general",
            !string.IsNullOrWhiteSpace(item.NameEn) ? item.NameEn : defaultName,
            !string.IsNullOrWhiteSpace(item.NameVi) ? item.NameVi : defaultName,
            item.EffectivePrice);
    }

    private static List<ArenaRankRowDto> BuildRankRows(IReadOnlyList<ArenaRankingEntry>? entries)
        => entries?.Select(e => new ArenaRankRowDto(e.CharacterName, string.Empty, e.Rating, e.Wins, e.Losses, 0, 0)).ToList() ?? [];

    private static object BuildTeamState(
        Player sender,
        ArenaBattleService? battleService,
        ArenaMode queuedMode,
        IReadOnlyDictionary<string, int>? queueCounts,
        ArenaMatch? activeMatch)
    {
        var isTeamMatch = activeMatch?.Mode == ArenaMode.Team5v5;
        var me = isTeamMatch ? activeMatch!.FindParticipant(sender) : null;
        return new
        {
            queued = queuedMode == ArenaMode.Team5v5,
            waiting = queueCounts is not null && queueCounts.TryGetValue(nameof(ArenaMode.Team5v5), out var c) ? c : 0,
            size = battleService?.Team5v5SideSize ?? 5,
            minSize = 1,
            killsToWin = isTeamMatch ? activeMatch!.KillTarget : 15,
            minutes = 10,
            running = isTeamMatch && activeMatch!.State == ArenaMatchState.Active,
            side = ToTeamSide(me?.Team),
            scoreA = isTeamMatch ? activeMatch!.TeamAScore : 0,
            scoreB = isTeamMatch ? activeMatch!.TeamBScore : 0,
            secondsLeft = 0,
            ended = isTeamMatch && activeMatch!.State == ArenaMatchState.Finished,
            winner = isTeamMatch && activeMatch!.State == ArenaMatchState.Finished ? ToTeamWinner(activeMatch.WinningTeam) : 0,
            teamA = isTeamMatch
                ? activeMatch!.Participants.Where(p => p.Team == ArenaTeam.TeamA).Select(p => new { name = p.CharacterName, kills = p.Kills }).ToList()
                : null,
            teamB = isTeamMatch
                ? activeMatch!.Participants.Where(p => p.Team == ArenaTeam.TeamB).Select(p => new { name = p.CharacterName, kills = p.Kills }).ToList()
                : null,
        };
    }

    private static object BuildRoyaleState(
        Player sender,
        ArenaMode queuedMode,
        IReadOnlyDictionary<string, int>? queueCounts,
        ArenaMatch? activeMatch)
    {
        var isRoyale = activeMatch?.Mode == ArenaMode.BattleRoyale;
        var me = isRoyale ? activeMatch!.FindParticipant(sender) : null;
        var alive = isRoyale ? activeMatch!.Participants.Count(p => p.IsActive) : 0;
        var total = isRoyale ? activeMatch!.Participants.Count : 0;
        return new
        {
            times = string.Empty,
            next = string.Empty,
            nextSydney = string.Empty,
            secondsToStart = 0,
            signupOpen = true,
            signedUp = queuedMode == ArenaMode.BattleRoyale,
            signups = queueCounts is not null && queueCounts.TryGetValue(nameof(ArenaMode.BattleRoyale), out var c) ? c : 0,
            minPlayers = 3,
            running = isRoyale && activeMatch!.State == ArenaMatchState.Active,
            fighter = isRoyale && me is not null,
            alive = me?.IsActive ?? false,
            kills = me?.Kills ?? 0,
            left = alive,
            total,
            secondsLeft = 0,
            zoneX = 0,
            zoneY = 0,
            zoneRadius = 0,
            finalX = 0,
            finalY = 0,
            ended = isRoyale && activeMatch!.State == ArenaMatchState.Finished,
            place = 0,
            winner = isRoyale ? (activeMatch!.WinnerCharacterName ?? string.Empty) : string.Empty,
        };
    }

    private static async ValueTask<object> BuildGuildWarStateAsync(
        Player sender,
        ArenaBattleService? battleService,
        ArenaMode queuedMode,
        IReadOnlyDictionary<string, int>? queueCounts,
        ArenaMatch? activeMatch)
    {
        var isWar = activeMatch?.Mode == ArenaMode.GuildWar;
        var me = isWar ? activeMatch!.FindParticipant(sender) : null;
        var signups = battleService?.GetGuildWarSignups() ?? [];
        var guilds = new List<object>(signups.Count);
        foreach (var (guildId, count) in signups)
        {
            var guildName = await ResolveGuildNameAsync(sender, guildId).ConfigureAwait(false);
            guilds.Add(new { name = guildName, count });
        }

        var myGuild = await ResolveGuildNameAsync(sender, sender.GuildStatus?.GuildId ?? 0).ConfigureAwait(false);
        var guildA = isWar ? await ResolveGuildNameAsync(sender, activeMatch!.TeamAGuildId).ConfigureAwait(false) : string.Empty;
        var guildB = isWar ? await ResolveGuildNameAsync(sender, activeMatch!.TeamBGuildId).ConfigureAwait(false) : string.Empty;

        return new
        {
            days = string.Empty,
            times = string.Empty,
            nextSydney = string.Empty,
            secondsToStart = 0,
            signupOpen = true,
            signedUp = queuedMode == ArenaMode.GuildWar,
            myGuild,
            minMembers = battleService?.GuildWarMinPerGuild ?? 1,
            guilds,
            running = isWar && activeMatch!.State == ArenaMatchState.Active,
            waiting = queueCounts is not null && queueCounts.TryGetValue(nameof(ArenaMode.GuildWar), out var c) ? c : 0,
            side = ToTeamSide(me?.Team),
            guildA,
            guildB,
            scoreA = isWar ? activeMatch!.TeamAScore : 0,
            scoreB = isWar ? activeMatch!.TeamBScore : 0,
            secondsLeft = 0,
            flags = (object?)null,
            captureSeconds = 0,
            ended = isWar && activeMatch!.State == ArenaMatchState.Finished,
            winner = isWar && activeMatch!.State == ArenaMatchState.Finished ? ToTeamWinner(activeMatch.WinningTeam) : 0,
            champion = string.Empty,
        };
    }

    private static int ToTeamSide(ArenaTeam? team) => team switch
    {
        ArenaTeam.TeamA => 1,
        ArenaTeam.TeamB => 2,
        _ => 0,
    };

    private static int ToTeamWinner(ArenaTeam team) => team switch
    {
        ArenaTeam.TeamA => 1,
        ArenaTeam.TeamB => -1,
        _ => 0,
    };

    private static async ValueTask<string> ResolveGuildNameAsync(Player sender, uint guildId)
    {
        if (guildId == 0 || sender.GameContext is not IGameServerContext serverContext)
        {
            return string.Empty;
        }

        var guild = await serverContext.GuildServer.GetGuildAsync(guildId).ConfigureAwait(false);
        return guild?.Name ?? string.Empty;
    }

    private static string HandleJoin(Player sender, ArenaBattleService? battleService, ArenaMode mode)
    {
        if (battleService is null)
        {
            return sender.GetText("Arena matchmaking is currently unavailable.", "Hệ thống ghép trận Arena hiện không khả dụng.");
        }

        if (HnmoF5HandlerGuards.HasOfferedItems(sender))
        {
            return sender.GetText("Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
        }

        if (!battleService.JoinQueue(sender, mode, out var joinError, out var startedMatch))
        {
            return LocalizeQueueError(sender, joinError);
        }

        return startedMatch is not null
            ? sender.GetText($"Arena {startedMatch.Mode} match started!", $"Trận Arena {startedMatch.Mode} đã bắt đầu!")
            : sender.GetText("Joined Arena queue.", "Đã vào hàng chờ Arena.");
    }

    private static string HandleLeave(Player sender, ArenaBattleService? battleService, ArenaMode mode)
    {
        if (battleService is null || battleService.GetQueuedMode(sender) != mode || !battleService.LeaveQueue(sender))
        {
            return sender.GetText("You are not in that Arena queue.", "Bạn không ở trong hàng chờ Arena đó.");
        }

        return sender.GetText("Left Arena queue.", "Đã rời hàng chờ Arena.");
    }

    private static async ValueTask<string> HandleShopBuyAsync(
        Player sender,
        ArenaShopPlugIn? shopPlugIn,
        ArenaShopConfiguration? shopCfg,
        ArenaBattleService? battleService,
        bool inArena,
        byte index)
    {
        if (inArena)
        {
            return sender.GetText("Arena shop is only available on home realms.", "Cửa hàng Arena chỉ mở ở máy chủ gốc.");
        }

        if (shopPlugIn is null || shopCfg is null || battleService is null)
        {
            return sender.GetText("Arena shop is currently unavailable.", "Cửa hàng Arena hiện không khả dụng.");
        }

        if (index >= shopCfg.Items.Count)
        {
            return sender.GetText("Invalid Arena shop item.", "Vật phẩm cửa hàng Arena không hợp lệ.");
        }

        var (ok, error) = await shopPlugIn.BuyByIndexWithStoreAsync(sender, index, battleService.RankingStore).ConfigureAwait(false);
        return ok
            ? sender.GetText("Arena shop purchase complete.", "Đã mua vật phẩm cửa hàng Arena.")
            : error switch
            {
                "notEnoughPoints" => sender.GetText("Not enough Arena points.", "Không đủ điểm Arena."),
                "noSpace" => sender.GetText("Not enough inventory space.", "Không đủ chỗ trống trong hành trang."),
                "saveFailed" => sender.GetText("Could not save purchase; points refunded.", "Không thể lưu giao dịch; đã hoàn điểm."),
                "savePending" => sender.GetText("Purchase could not be confirmed; points are held for automatic refund.", "Chưa thể xác nhận giao dịch; điểm đang được giữ để hoàn lại tự động."),
                _ => sender.GetText("Arena shop purchase failed.", "Mua vật phẩm cửa hàng Arena thất bại."),
            };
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

    private sealed record ShopItemDto(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("Category")] string Category,
        [property: JsonPropertyName("NameEn")] string NameEn,
        [property: JsonPropertyName("NameVi")] string NameVi,
        [property: JsonPropertyName("Price")] int Price);

    private sealed record ArenaRankRowDto(
        string Name,
        string ClassName,
        int Rating,
        int Wins,
        int Losses,
        int WeekWins,
        int WeekLosses);
}
