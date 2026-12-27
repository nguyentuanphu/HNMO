// <copyright file="S9MatchingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9Matching;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic.Views;

/// <summary>Handles Season 9 party/guild matching commands and session cleanup.</summary>
public static class S9MatchingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Removes all listings and pending applications owned by <paramref name="player"/> and notifies affected players.</summary>
    /// <param name="player">The leaving player.</param>
    /// <returns>The task.</returns>
    public static async ValueTask LeaveAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var charName = player.SelectedCharacter?.Name ?? player.Name;
        var board = S9MatchingBoard.Of(player.GameContext);
        var notices = new List<(Player Recipient, string Kind, string Event, string Name, string Message)>();

        lock (board.SyncRoot)
        {
            for (var i = board.Listings.Count - 1; i >= 0; i--)
            {
                var listing = board.Listings[i];
                if (ReferenceEquals(listing.LeaderPlayer, player))
                {
                    foreach (var app in listing.Applicants)
                    {
                        notices.Add((app.Player, listing.Kind, "removed", listing.LeaderName, "Listing was closed."));
                    }

                    board.Listings.RemoveAt(i);
                    continue;
                }

                var removedApps = listing.Applicants.Where(a => ReferenceEquals(a.Player, player)).ToList();
                if (removedApps.Count > 0)
                {
                    listing.Applicants.RemoveAll(a => ReferenceEquals(a.Player, player));
                    notices.Add((listing.LeaderPlayer, listing.Kind, "removed", charName, "Applicant left."));
                }
            }
        }

        foreach (var (recipient, kind, ev, name, message) in notices)
        {
            var payload = JsonSerializer.Serialize(new { kind, @event = ev, name, message }, JsonOptions);
            await recipient.ShowAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowMatchingNoticeAsync(payload)).ConfigureAwait(false);
        }
    }

    /// <summary>Processes a client matching command (<c>F5 67</c>) and sends the resulting state/notices.</summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="json">The command JSON.</param>
    /// <returns>The task.</returns>
    public static async ValueTask HandleAsync(Player player, string json)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        JsonObject? cmd;
        try
        {
            cmd = JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject;
        }
        catch (JsonException)
        {
            await SendStateAsync(player, "party", "list", false, "invalidJson", "Invalid command.", S9MatchingBoard.Of(player.GameContext)).ConfigureAwait(false);
            return;
        }

        var kind = NormalizeKind(cmd?["kind"]?.GetValue<string>());
        var action = (cmd?["action"]?.GetValue<string>() ?? "list").Trim().ToLowerInvariant();
        var board = S9MatchingBoard.Of(player.GameContext);
        var notices = new List<(Player Recipient, string Kind, string Event, string Name, string Message)>();
        var ok = true;
        var error = string.Empty;
        var message = string.Empty;

        lock (board.SyncRoot)
        {
            switch (action)
            {
                case "list":
                case "applicants":
                    break;

                case "post":
                    if (board.Listings.Any(l => l.Kind == kind && ReferenceEquals(l.LeaderPlayer, player)))
                    {
                        ok = false;
                        error = "alreadyPosted";
                        message = "You already have an active listing.";
                        break;
                    }

                    var title = (cmd?["title"]?.GetValue<string>() ?? $"{character.Name}'s {kind}").Trim();
                    if (title.Length > 40)
                    {
                        title = title[..40];
                    }

                    var minLevel = Math.Clamp(cmd?["minLevel"]?.GetValue<int>() ?? 1, 1, 400);
                    var maxLevel = Math.Clamp(cmd?["maxLevel"]?.GetValue<int>() ?? 400, minLevel, 400);
                    var maxMembers = Math.Clamp(cmd?["maxMembers"]?.GetValue<int>() ?? (kind == "party" ? 5 : 40), 2, 80);

                    board.Listings.Add(new S9MatchingBoard.MatchingListing
                    {
                        Kind = kind,
                        LeaderPlayer = player,
                        LeaderName = character.Name,
                        Title = title,
                        MinLevel = minLevel,
                        MaxLevel = maxLevel,
                        MaxMembers = maxMembers,
                        GuildName = player.GuildStatus?.GuildId.ToString() ?? string.Empty,
                    });
                    message = "Listing posted.";
                    break;

                case "remove":
                    var removed = board.Listings.FirstOrDefault(l => l.Kind == kind && ReferenceEquals(l.LeaderPlayer, player));
                    if (removed is null)
                    {
                        ok = false;
                        error = "notFound";
                        message = "No active listing.";
                        break;
                    }

                    foreach (var app in removed.Applicants)
                    {
                        notices.Add((app.Player, kind, "removed", removed.LeaderName, "Listing removed."));
                    }

                    board.Listings.Remove(removed);
                    message = "Listing removed.";
                    break;

                case "join":
                    var listingId = cmd?["id"]?.GetValue<string>()?.Trim();
                    var target = board.Listings.FirstOrDefault(l => l.Kind == kind && string.Equals(l.Id, listingId, StringComparison.OrdinalIgnoreCase));
                    if (target is null)
                    {
                        ok = false;
                        error = "notFound";
                        message = "Listing not found.";
                        break;
                    }

                    if (ReferenceEquals(target.LeaderPlayer, player))
                    {
                        ok = false;
                        error = "ownListing";
                        message = "Cannot join your own listing.";
                        break;
                    }

                    if (target.Applicants.Any(a => ReferenceEquals(a.Player, player)))
                    {
                        ok = false;
                        error = "alreadyApplied";
                        message = "Already applied.";
                        break;
                    }

                    target.Applicants.Add(new S9MatchingBoard.MatchingApplicant
                    {
                        Player = player,
                        Name = character.Name,
                        Level = (int)(player.Attributes?[Attributes.Stats.Level] ?? 1),
                        ClassName = character.CharacterClass?.Name ?? string.Empty,
                    });
                    notices.Add((target.LeaderPlayer, kind, "applied", character.Name, $"{character.Name} applied."));
                    message = "Application sent.";
                    break;

                case "cancel":
                    var appListing = board.Listings.FirstOrDefault(l => l.Kind == kind && l.Applicants.Any(a => ReferenceEquals(a.Player, player)));
                    if (appListing is null)
                    {
                        ok = false;
                        error = "notFound";
                        message = "No active application.";
                        break;
                    }

                    appListing.Applicants.RemoveAll(a => ReferenceEquals(a.Player, player));
                    notices.Add((appListing.LeaderPlayer, kind, "removed", character.Name, "Application cancelled."));
                    message = "Application cancelled.";
                    break;

                case "accept":
                case "reject":
                    var applicantName = cmd?["name"]?.GetValue<string>()?.Trim();
                    var myListing = board.Listings.FirstOrDefault(l => l.Kind == kind && ReferenceEquals(l.LeaderPlayer, player));
                    var applicant = myListing?.Applicants.FirstOrDefault(a => string.Equals(a.Name, applicantName, StringComparison.OrdinalIgnoreCase));
                    if (myListing is null || applicant is null)
                    {
                        ok = false;
                        error = "notFound";
                        message = "Applicant not found.";
                        break;
                    }

                    myListing.Applicants.Remove(applicant);
                    var ev = action == "accept" ? "accepted" : "rejected";
                    notices.Add((applicant.Player, kind, ev, character.Name, $"Application {ev}."));
                    message = $"Applicant {ev}.";
                    break;

                default:
                    ok = false;
                    error = "unknownAction";
                    message = "Unknown action.";
                    break;
            }
        }

        await SendStateAsync(player, kind, action, ok, error, message, board).ConfigureAwait(false);
        foreach (var (recipient, nKind, nEvent, nName, nMessage) in notices)
        {
            var noticeJson = JsonSerializer.Serialize(new { kind = nKind, @event = nEvent, name = nName, message = nMessage }, JsonOptions);
            await recipient.ShowAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowMatchingNoticeAsync(noticeJson)).ConfigureAwait(false);
        }
    }

    private static async ValueTask SendStateAsync(
        Player player,
        string kind,
        string action,
        bool ok,
        string error,
        string message,
        S9MatchingBoard board)
    {
        object payload;
        lock (board.SyncRoot)
        {
            var listings = board.Listings.Where(l => l.Kind == kind).ToList();
            var mine = listings.FirstOrDefault(l => ReferenceEquals(l.LeaderPlayer, player));
            var myApp = listings.FirstOrDefault(l => l.Applicants.Any(a => ReferenceEquals(a.Player, player)));

            payload = new
            {
                kind,
                action,
                ok,
                error,
                message,
                listings = listings.Select(l => new
                {
                    id = l.Id,
                    leader = l.LeaderName,
                    title = l.Title,
                    minLevel = l.MinLevel,
                    maxLevel = l.MaxLevel,
                    members = l.LeaderPlayer.Party?.PartyList.Count ?? 1,
                    maxMembers = l.MaxMembers,
                    guild = l.GuildName,
                    mine = ReferenceEquals(l.LeaderPlayer, player),
                }).ToList(),
                myListingId = mine?.Id ?? string.Empty,
                myApplication = myApp?.Id ?? string.Empty,
                applicants = (mine?.Applicants ?? []).Select(a => new
                {
                    name = a.Name,
                    level = a.Level,
                    @class = a.ClassName,
                }).ToList(),
            };
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoS9ServerFeaturesViewPlugIn>(v => v.ShowMatchingStateAsync(json)).ConfigureAwait(false);
    }

    private static string NormalizeKind(string? kind)
        => string.Equals(kind?.Trim(), "guild", StringComparison.OrdinalIgnoreCase) ? "guild" : "party";
}
