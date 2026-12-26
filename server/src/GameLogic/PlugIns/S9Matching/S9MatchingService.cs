// <copyright file="S9MatchingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9Matching;

using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;

/// <summary>
/// Season 9 Party and Guild matching for the client: a command (<c>F5 67</c>, JSON) is done on the board of the
/// server, the player gets the board's state (<c>F5 68</c>), and the other players concerned get a notice
/// (<c>F5 69</c>).
/// </summary>
public static class S9MatchingService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Does a command of the client and answers it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="json">The command (action, kind, q, title, minLevel, maxLevel, id, name).</param>
    /// <returns>The outcome (for tests).</returns>
    public static async ValueTask<S9MatchingResult> HandleAsync(Player player, string? json)
    {
        string action;
        S9MatchingKind kind;
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            root = document.RootElement.Clone();
            action = Text(root, "action") ?? "list";
            kind = string.Equals(Text(root, "kind"), "guild", StringComparison.OrdinalIgnoreCase) ? S9MatchingKind.Guild : S9MatchingKind.Party;
        }
        catch (JsonException)
        {
            await SendStateAsync(player, S9MatchingKind.Party, "list", S9MatchingError.Invalid, null).ConfigureAwait(false);
            return S9MatchingResult.Fail(S9MatchingError.Invalid);
        }

        var board = S9MatchingBoard.Of(player.GameContext);
        var result = action switch
        {
            "list" or "applicants" => S9MatchingResult.Ok,
            "post" => await board.PostAsync(player, kind, Text(root, "title"), Number(root, "minLevel") ?? 1, Number(root, "maxLevel") ?? 400).ConfigureAwait(false),
            "remove" => board.Remove(player, kind),
            "join" => board.Join(player, kind, Number(root, "id") ?? 0),
            "cancel" => board.Cancel(player, kind),
            "accept" => await board.AcceptAsync(player, kind, Text(root, "name")).ConfigureAwait(false),
            "reject" => board.Reject(player, kind, Text(root, "name")),
            _ => S9MatchingResult.Fail(S9MatchingError.Invalid),
        };

        await SendStateAsync(player, kind, action, result.Error, Text(root, "q")).ConfigureAwait(false);
        await NotifyAsync(result.Notices, kind).ConfigureAwait(false);
        return result;
    }

    /// <summary>Removes a player who leaves the world from the board and tells the others.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task.</returns>
    public static async ValueTask LeaveAsync(Player player)
    {
        var notices = S9MatchingBoard.Of(player.GameContext).Leave(player);
        await NotifyAsync(notices, null).ConfigureAwait(false);
    }

    /// <summary>The board's state for the player as JSON (<c>F5 68</c>).</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <param name="action">The action answered.</param>
    /// <param name="error">The error, or none.</param>
    /// <param name="keyword">The search keyword.</param>
    /// <returns>The JSON.</returns>
    internal static string StateJson(Player player, S9MatchingKind kind, string action, S9MatchingError error, string? keyword)
    {
        var board = S9MatchingBoard.Of(player.GameContext);
        var mine = board.ListingOf(player, kind);
        var application = board.ApplicationOf(player, kind);
        var state = new
        {
            kind = kind == S9MatchingKind.Guild ? "guild" : "party",
            action,
            ok = error == S9MatchingError.None,
            error = error == S9MatchingError.None ? null : JsonNamingPolicy.CamelCase.ConvertName(error.ToString()),
            message = error == S9MatchingError.None ? null : Message(player, error),
            listings = board.Search(kind, keyword).Select(l => new
            {
                id = l.Id,
                leader = l.Leader.Name,
                title = l.Title,
                minLevel = l.MinLevel,
                maxLevel = l.MaxLevel,
                members = kind == S9MatchingKind.Party ? l.Leader.Party?.PartyList.Count ?? 1 : 0,
                maxMembers = kind == S9MatchingKind.Party ? l.Leader.Party?.MaxPartySize ?? player.GameContext.Configuration.MaximumPartySize : 0,
                guild = l.Guild,
                mine = ReferenceEquals(l.Leader, player),
            }).ToList(),
            myListingId = mine?.Id,
            myApplication = application?.Id,
            applicants = board.ApplicantsOf(player, kind).Select(a => new { name = a.Name, level = a.Level, @class = a.SelectedCharacter?.CharacterClass?.Name.ToString() }).ToList(),
        };
        return JsonSerializer.Serialize(state, JsonOptions);
    }

    private static async ValueTask SendStateAsync(Player player, S9MatchingKind kind, string action, S9MatchingError error, string? keyword)
    {
        var json = StateJson(player, kind, action, error, keyword);
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowMatchingStateAsync(json)).ConfigureAwait(false);
    }

    private static async ValueTask NotifyAsync(IReadOnlyList<(Player To, string Event, string Name)> notices, S9MatchingKind? kind)
    {
        foreach (var (to, @event, name) in notices)
        {
            var json = JsonSerializer.Serialize(new { kind = kind == S9MatchingKind.Guild ? "guild" : "party", @event, name, message = NoticeMessage(to, @event, name, kind ?? S9MatchingKind.Party) }, JsonOptions);
            try
            {
                await to.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowMatchingNoticeAsync(json)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                to.Logger.LogDebug(ex, "Matching notice to {Player} not sent.", to.Name);
            }
        }
    }

    private static string? Text(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static bool Vi(Player player) => player.Culture.TwoLetterISOLanguageName == "vi";

    private static string Message(Player player, S9MatchingError error) => (error, Vi(player)) switch
    {
        (S9MatchingError.NotFound, false) => "That listing or player is no longer there.",
        (S9MatchingError.NotFound, true) => "Tin đăng hoặc người chơi này không còn nữa.",
        (S9MatchingError.NotLeader, false) => "Only a party master (or a player without a party) or a guild master can post.",
        (S9MatchingError.NotLeader, true) => "Chỉ trưởng nhóm (hoặc người chưa có nhóm) hay chủ bang mới đăng được.",
        (S9MatchingError.AlreadyMember, false) => "You (or that player) already have a party or guild.",
        (S9MatchingError.AlreadyMember, true) => "Bạn (hoặc người đó) đã có nhóm hoặc bang hội.",
        (S9MatchingError.Level, false) => "Your level is outside the listing's range.",
        (S9MatchingError.Level, true) => "Cấp độ của bạn không nằm trong khoảng yêu cầu.",
        (S9MatchingError.Full, false) => "It's full.",
        (S9MatchingError.Full, true) => "Đã đầy.",
        (S9MatchingError.Busy, false) => "You or the other player is busy right now.",
        (S9MatchingError.Busy, true) => "Bạn hoặc người kia đang bận.",
        (S9MatchingError.Denied, false) => "The server's rules don't allow it (e.g. different Gens).",
        (S9MatchingError.Denied, true) => "Luật của máy chủ không cho phép (ví dụ khác Gens).",
        (S9MatchingError.Own, false) => "That's your own listing.",
        (S9MatchingError.Own, true) => "Đó là tin đăng của bạn.",
        (S9MatchingError.BoardFull, false) => "The board is full. Try again later.",
        (S9MatchingError.BoardFull, true) => "Bảng tin đã đầy. Hãy thử lại sau.",
        (S9MatchingError.GuildLevel, false) => $"A character below level {S9MatchingBoard.MinimumGuildLevel} can't join a guild.",
        (S9MatchingError.GuildLevel, true) => $"Nhân vật dưới cấp {S9MatchingBoard.MinimumGuildLevel} không thể vào bang hội.",
        (S9MatchingError.TooFast, false) => "You are doing that too fast. Wait 3 seconds and try again.",
        (S9MatchingError.TooFast, true) => "Bạn thao tác quá nhanh. Hãy đợi 3 giây rồi thử lại.",
        (_, false) => "Check the title (1-40 characters) and the levels.",
        (_, true) => "Kiểm tra tiêu đề (1-40 ký tự) và cấp độ.",
    };

    private static string NoticeMessage(Player to, string @event, string name, S9MatchingKind kind)
    {
        var what = kind == S9MatchingKind.Guild ? (Vi(to) ? "bang hội" : "guild") : (Vi(to) ? "nhóm" : "party");
        return (@event, Vi(to)) switch
        {
            ("applied", false) => $"{name} asks to join your {what} listing.",
            ("applied", true) => $"{name} muốn tham gia tin tìm {what} của bạn.",
            ("accepted", false) => $"{name} accepted you into the {what}.",
            ("accepted", true) => $"{name} đã nhận bạn vào {what}.",
            ("rejected", false) => $"{name} declined your request.",
            ("rejected", true) => $"{name} đã từ chối yêu cầu của bạn.",
            (_, false) => $"{name}'s listing was removed.",
            (_, true) => $"Tin đăng của {name} đã bị gỡ.",
        };
    }
}

/// <summary>Removes a player who leaves the world (logout, character selection) from the matching board.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.S9MatchingSessionPlugIn_Name), Description = nameof(PlugInResources.S9MatchingSessionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6F1C2B84-0D3A-4E57-9B26-8A4E1C7D3F95")]
public sealed class S9MatchingSessionPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection || currentState == PlayerState.Disconnected || currentState == PlayerState.Finished)
        {
            await S9MatchingService.LeaveAsync(player).ConfigureAwait(false);
        }
    }
}
