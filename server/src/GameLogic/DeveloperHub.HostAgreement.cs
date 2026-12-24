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
/// to, each one once. The log itself isn't touched; which ones the hub has is kept in the hub state.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The most acceptances the hub takes in one message.</summary>
    internal const int HostAgreementsPerMessage = 20;

    private static readonly TimeSpan HostAgreementInterval = TimeSpan.FromMinutes(55);

    private static readonly TimeSpan HostAgreementRefusedInterval = TimeSpan.FromHours(6);

    /// <summary>A hub that doesn't know this message yet is asked once a day.</summary>
    private static readonly TimeSpan HostAgreementUnknownInterval = TimeSpan.FromDays(1);

    /// <summary>Whether acceptances should be sent now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to send.</returns>
    public static bool IsHostAgreementDue(DateTime nowUtc) => IsHostAgreementDue(nowUtc, IsHostLinkedToHub().IsLinked);

    /// <summary>Sends the oldest acceptances the hub doesn't have yet.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>How many the hub stored.</returns>
    public static async Task<int> SendHostAgreementsAsync(DateTime nowUtc, HttpClient? client = null)
    {
        var state = ReadState();
        var token = state.HostAccountToken;
        var waiting = UnsentHostAgreements(state).Take(HostAgreementsPerMessage).ToList();
        if (waiting.Count == 0 || string.IsNullOrWhiteSpace(token) || !IsSecureOrLoopbackHubUrl(Url))
        {
            return 0;
        }

        var acceptances = new JsonArray();
        foreach (var acceptance in waiting)
        {
            acceptances.Add((JsonNode)new JsonObject
            {
                ["id"] = acceptance.Id.ToString("D"),
                ["acceptedAt"] = acceptance.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["version"] = acceptance.Version,
                ["language"] = acceptance.Language,
                ["textHash"] = acceptance.TextHash,
                ["via"] = acceptance.Via,
            });
        }

        var (ok, status, answer, _, _, _) = await PostWithStatusAndDateAsync("api/account/host-agreement", new JsonObject { ["acceptances"] = acceptances }, client, accountToken: token).ConfigureAwait(false);
        var wait = status == 404 ? HostAgreementUnknownInterval
            : IsAccountRefusal(status) ? HostAgreementRefusedInterval
            : HostAgreementInterval;
        if (status != 404 && answer?["retryAfterSeconds"] is JsonValue retry && retry.TryGetValue<int>(out var seconds) && seconds is > 0 and <= 86_400)
        {
            wait = TimeSpan.FromSeconds(seconds);
        }

        var stored = ok && answer?["stored"] is JsonArray ids
            ? ids.Select(id => id is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var parsed) ? parsed : Guid.Empty)
                .Intersect(waiting.Select(a => a.Id))
                .ToList()
            : [];
        ChangeState(s =>
        {
            s.HostAgreementNextUtc = nowUtc + wait;
            foreach (var id in stored)
            {
                s.HostAgreementsSentUtc[id.ToString("D")] = nowUtc;
            }

            if (s.HostAccountToken == token)
            {
                NoteAccountAnswer(s, ok, status, nowUtc);
            }
        });
        return stored.Count;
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
            && UnsentHostAgreements(state).Any();
    }

    private static IEnumerable<HostAgreementAcceptance> UnsentHostAgreements(DeveloperHubState state)
    {
        if (StateFile is not { } file || Path.GetDirectoryName(Path.GetFullPath(file)) is not { } saveDirectory)
        {
            return [];
        }

        try
        {
            return HostAgreementLog.Read(saveDirectory).Where(a => !state.HostAgreementsSentUtc.ContainsKey(a.Id.ToString("D")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
