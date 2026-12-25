// <copyright file="DeveloperHub.HostAgreement.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using HNMO.Interfaces;

/// <summary>
/// Sends the acceptances of the host agreement (<see cref="HostAgreementLog"/>) to the hub account this server is linked
/// to, each one once. The log itself isn't touched; which ones the hub has is kept in the hub state, for each hub account
/// and computer apart.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The most acceptances the hub takes in one message.</summary>
    internal const int HostAgreementsPerMessage = 20;

    private static readonly TimeSpan HostAgreementInterval = TimeSpan.FromMinutes(55);

    private static readonly TimeSpan HostAgreementRefusedInterval = TimeSpan.FromHours(6);

    /// <summary>What the hub refused for good stays in the log and is hardly ever sent again.</summary>
    private static readonly TimeSpan HostAgreementHeldInterval = TimeSpan.FromDays(30);

    /// <summary>A hub that doesn't know this message yet is asked once a day.</summary>
    private static readonly TimeSpan HostAgreementUnknownInterval = TimeSpan.FromDays(1);

    /// <summary>Whether acceptances should be sent now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to send.</returns>
    public static bool IsHostAgreementDue(DateTime nowUtc) => IsHostAgreementDue(nowUtc, IsHostLinkedToHub().IsLinked);

    /// <summary>
    /// Whether an acceptance was handed to the hub by another account than the one linked now, and not by this one: this
    /// server has a new owner, who hasn't accepted yet.
    /// </summary>
    /// <param name="acceptanceId">The id of the acceptance.</param>
    /// <returns><c>true</c> for another account's acceptance; <c>false</c>, while no account is linked.</returns>
    public static bool IsHostAgreementOfAnotherAccount(Guid acceptanceId) => IsOfAnotherAccount(ReadState(), acceptanceId);

    /// <summary>Sends the oldest acceptances the hub doesn't have yet.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>How many the hub stored.</returns>
    public static async Task<int> SendHostAgreementsAsync(DateTime nowUtc, HttpClient? client = null)
    {
        var state = ReadState();
        var token = state.HostAccountToken;
        var waiting = UnsentHostAgreements(state, nowUtc).Take(HostAgreementsPerMessage).ToList();
        if (waiting.Count == 0 || string.IsNullOrWhiteSpace(token) || !IsSecureOrLoopbackHubUrl(Url))
        {
            return 0;
        }

        var account = AccountIdOf(state);
        var (stored, status) = await SendHostAgreementsAsync(waiting, account, token, nowUtc, client).ConfigureAwait(false);
        if (status is not (400 or 413))
        {
            return stored;
        }

        // The hub couldn't read the message at all: one by one, the entry it stumbles over is held back alone.
        foreach (var acceptance in waiting)
        {
            (var storedAlone, status) = await SendHostAgreementsAsync([acceptance], account, token, nowUtc, client).ConfigureAwait(false);
            stored += storedAlone;
            if (status is 400 or 413)
            {
                ChangeState(s => s.HostAgreementsHeldUntilUtc[KeyOf(account, acceptance.Id)] = nowUtc + HostAgreementHeldInterval);
            }
            else if (status != 200)
            {
                // Too often, or no connection: the rest waits for the next time.
                break;
            }
        }

        return stored;
    }

    /// <summary>Whether acceptances should be sent now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="isLinked">Whether the server is linked to a hub account.</param>
    /// <returns>Whether to send.</returns>
    internal static bool IsHostAgreementDue(DateTime nowUtc, bool isLinked)
    {
        if (!isLinked)
        {
            return false;
        }

        var state = ReadState();
        return !string.IsNullOrWhiteSpace(state.HostAccountToken)
            && (state.HostAgreementNextUtc is not { } next || nowUtc >= next || next - nowUtc > HostAgreementUnknownInterval)
            && UnsentHostAgreements(state, nowUtc).Any();
    }

    private static async Task<(int Stored, int Status)> SendHostAgreementsAsync(List<HostAgreementAcceptance> waiting, string account, string token, DateTime nowUtc, HttpClient? client)
    {
        var acceptances = new JsonArray();
        foreach (var acceptance in waiting)
        {
            var entry = new JsonObject
            {
                ["id"] = acceptance.Id.ToString("D"),
                ["acceptedAt"] = acceptance.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["version"] = acceptance.Version,
                ["language"] = acceptance.Language,
                ["textHash"] = acceptance.TextHash,
                ["via"] = acceptance.Via,
            };
            if (acceptance.IsOpened)
            {
                entry["opened"] = true;
            }

            acceptances.Add((JsonNode)entry);
        }

        // The sign-in belongs to this computer and folder: the hub takes nothing for another one.
        var message = new JsonObject { ["acceptances"] = acceptances };
        AddFolder(message);
        var (ok, status, answer, _, _, _) = await PostWithStatusAndDateAsync("api/account/host-agreement", message, client, accountToken: token).ConfigureAwait(false);
        var wait = status == 404 ? HostAgreementUnknownInterval
            : IsAccountRefusal(status) ? HostAgreementRefusedInterval
            : HostAgreementInterval;
        if (status != 404 && (answer as JsonObject)?["retryAfterSeconds"] is JsonValue retry && retry.TryGetValue<int>(out var seconds) && seconds is > 0 and <= 86_400)
        {
            wait = TimeSpan.FromSeconds(seconds);
        }

        var stored = ok ? IdsIn(answer, "stored", id => id).Intersect(waiting.Select(a => a.Id)).ToList() : [];
        var refused = ok ? IdsIn(answer, "refused", entry => (entry as JsonObject)?["id"]) : [];
        var later = ok ? IdsIn(answer, "refused", entry => (entry as JsonObject) is { } e && e["reason"] is JsonValue reason && reason.TryGetValue<string>(out var text) && text == "too-many" ? e["id"] : null) : [];
        ChangeState(s =>
        {
            s.HostAgreementNextUtc = nowUtc + wait;
            foreach (var id in stored)
            {
                s.HostAgreementsSentUtc[KeyOf(account, id)] = nowUtc;
                s.HostAgreementsHeldUntilUtc.Remove(KeyOf(account, id));
            }

            foreach (var id in ok ? waiting.Select(a => a.Id).Except(stored).Except(later) : [])
            {
                // Refused for good, or passed over for the second time: held back for long. Passed over once: after all others.
                var key = KeyOf(account, id);
                s.HostAgreementsHeldUntilUtc[key] = nowUtc + (refused.Contains(id) || s.HostAgreementsHeldUntilUtc.ContainsKey(key) ? HostAgreementHeldInterval : wait);
            }

            if (s.HostAccountToken == token)
            {
                NoteAccountAnswer(s, ok, status, nowUtc);
            }
        });
        return (stored.Count, status);
    }

    private static List<Guid> IdsIn(JsonNode? answer, string list, Func<JsonNode?, JsonNode?> idOf)
        => (answer as JsonObject)?[list] is JsonArray entries
            ? entries.Select(entry => idOf(entry) is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList()
            : [];

    private static string AccountIdOf(DeveloperHubState state) => state.HostAccountLink?.AccountId ?? string.Empty;

    private static string KeyOf(string account, Guid acceptanceId) => $"{account}|{MachineId}|{acceptanceId:D}";

    private static bool IsOfAnotherAccount(DeveloperHubState state, Guid acceptanceId)
    {
        var account = AccountIdOf(state);
        var id = $"|{acceptanceId:D}";
        return account.Length > 0
            && state.HostAgreementsSentUtc.Keys.Where(key => key[0] != '|' && key.EndsWith(id, StringComparison.Ordinal)).ToList() is { Count: > 0 } keys
            && !keys.Exists(key => key.StartsWith(account + "|", StringComparison.Ordinal));
    }

    /// <summary>The acceptances of this computer and folder the hub account doesn't have, those that were passed over once last.</summary>
    private static IEnumerable<HostAgreementAcceptance> UnsentHostAgreements(DeveloperHubState state, DateTime nowUtc)
    {
        if (StateFile is not { } file || Path.GetDirectoryName(Path.GetFullPath(file)) is not { } saveDirectory)
        {
            return [];
        }

        var account = AccountIdOf(state);
        try
        {
            return HostAgreementLog.ReadOwn(saveDirectory)
                .Where(a => !state.HostAgreementsSentUtc.ContainsKey(KeyOf(account, a.Id)) && !IsOfAnotherAccount(state, a.Id))
                .Select(a => (Acceptance: a, HeldUntil: state.HostAgreementsHeldUntilUtc.TryGetValue(KeyOf(account, a.Id), out var until) ? until : (DateTime?)null))
                .Where(a => a.HeldUntil is not { } until || nowUtc >= until)
                .OrderBy(a => a.HeldUntil is null ? 0 : 1)
                .Select(a => a.Acceptance);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
