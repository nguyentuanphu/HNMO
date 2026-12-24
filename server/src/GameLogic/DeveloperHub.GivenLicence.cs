// <copyright file="DeveloperHub.GivenLicence.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Net.Http;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// The licence the developer gave this server, fetched without a request (owner, 2026-12-24: what is given on the hub
/// arrives by itself). Only a server linked to a hub account asks, with the account's token.
/// </summary>
public static partial class DeveloperHub
{
    private static readonly TimeSpan GivenLicenceInterval = TimeSpan.FromMinutes(55);

    private static readonly TimeSpan GivenLicenceRefusedInterval = TimeSpan.FromHours(6);

    /// <summary>Whether this server should ask for its licence now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to ask.</returns>
    public static bool IsGivenLicenceCheckDue(DateTime nowUtc) => IsGivenLicenceCheckDue(nowUtc, IsHostLinkedToHub().IsLinked);

    /// <summary>Asks the hub for this server's own licence.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>What came of it, with the licence file when it is another or a newer one than the one in use.</returns>
    public static async Task<GivenLicenceAnswer> FetchGivenLicenceAsync(DateTime nowUtc, HttpClient? client = null)
    {
        var token = ReadState().HostAccountToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return new(GivenLicenceOutcome.SignInEnded);
        }

        if (!IsSecureOrLoopbackHubUrl(Url))
        {
            return new(GivenLicenceOutcome.NotAnswered);
        }

        var ask = new JsonObject
        {
            ["haveId"] = LicenceIdOf(LicenceFile),
            ["haveRevision"] = LicenceRevisionOf(LicenceFile) ?? 0,
        };
        var (ok, status, answer, _, _, _) = await PostWithStatusAndDateAsync("api/account/host-licence", ask, client, accountToken: token).ConfigureAwait(false);

        // Not signed in, not linked or an older hub: asking every hour wouldn't change it.
        var wait = ok || status == 0 || status >= 500 ? GivenLicenceInterval : GivenLicenceRefusedInterval;
        if (answer?["retryAfterSeconds"] is JsonValue retry && retry.TryGetValue<int>(out var seconds) && seconds is > 0 and <= 86_400)
        {
            wait = TimeSpan.FromSeconds(seconds);
        }

        // The sign-in ends some time after its last renewal: the hub sends a new one while it still holds.
        var renewed = ok && answer?["accountToken"] is JsonValue fresh && fresh.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        ChangeState(s =>
        {
            s.GivenLicenceNextUtc = nowUtc + wait;
            if (s.HostAccountToken == token)
            {
                // Otherwise the host signed in again or unlinked the server meanwhile, and this answer is about the old sign-in.
                s.HostAccountToken = renewed ?? token;
                NoteAccountAnswer(s, ok, status, nowUtc);
            }
        });
        if (!ok)
        {
            return new(IsAccountRefusal(status) ? GivenLicenceOutcome.SignInEnded : GivenLicenceOutcome.NotAnswered);
        }

        if (answer?["licence"] is not JsonValue value
            || !value.TryGetValue<string>(out var licence)
            || LicenceIdOf(licence) is null
            || !MayReplace(LicenceFile, licence))
        {
            return new(GivenLicenceOutcome.NothingNew);
        }

        return new(GivenLicenceOutcome.Given, licence);
    }

    /// <summary>Whether the host has to sign in with the hub account once more before the hub gives or takes anything for this server.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c>, when the sign-in is missing or the hub refused it.</returns>
    public static bool IsAccountSignInNeeded(DeveloperHubState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return string.IsNullOrWhiteSpace(state.HostAccountToken) || state.HostAccountRefusedUtc is not null;
    }

    /// <summary>The hub refuses the account: not signed in any more (401), not allowed (403) or not linked to this computer (409).</summary>
    private static bool IsAccountRefusal(int status) => status is 401 or 403 or 409;

    /// <summary>Remembers whether the hub took the account's sign-in; an answer that says nothing about it changes nothing.</summary>
    private static void NoteAccountAnswer(DeveloperHubState state, bool ok, int status, DateTime nowUtc)
    {
        if (ok)
        {
            state.HostAccountRefusedUtc = null;
        }
        else if (IsAccountRefusal(status))
        {
            state.HostAccountRefusedUtc ??= nowUtc;
        }
    }

    /// <summary>Whether the licence in use stays although the hub holds another one nobody asked for here.</summary>
    /// <param name="current">The licence in use.</param>
    /// <param name="given">The licence of the hub.</param>
    /// <param name="licence">The hub's licence file.</param>
    /// <returns>Whether the running, not withdrawn licence with another id gives something the hub's one doesn't.</returns>
    public static bool KeepsLicenceInUse(LicenseStatusInfo current, LicenseStatusInfo given, string licence) =>
        current.IsValid
        && !IsWithdrawn(LicenceFile)
        && LicenceIdOf(LicenceFile) != LicenceIdOf(licence)
        && GivesLess(current, given);

    /// <summary>Whether a licence takes something away that the one in use gives.</summary>
    /// <param name="current">The licence in use.</param>
    /// <param name="next">The other licence.</param>
    /// <returns>Whether players, days, folders, a season or a feature would be lost.</returns>
    internal static bool GivesLess(LicenseStatusInfo current, LicenseStatusInfo next) =>
        next.MaximumPlayers < current.MaximumPlayers
        || (next.Expires is { } end && (current.Expires is not { } currentEnd || end < currentEnd))
        || next.Folders < current.Folders
        || (next.Seasons is { Count: > 0 } seasons && (current.Seasons is not { Count: > 0 } currentSeasons || currentSeasons.Except(seasons, StringComparer.OrdinalIgnoreCase).Any()))
        || (current.Features ?? []).Except(next.Features ?? [], StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>Whether this server should ask for its licence now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="isLinked">Whether the server is linked to a hub account.</param>
    /// <returns>Whether to ask.</returns>
    internal static bool IsGivenLicenceCheckDue(DateTime nowUtc, bool isLinked)
    {
        var state = ReadState();

        // A purchase waits for its own licence: another one installed meanwhile would leave it waiting for good.
        return isLinked
            && !string.IsNullOrWhiteSpace(state.HostAccountToken)
            && state.Purchase is null
            && (state.GivenLicenceNextUtc is not { } next || nowUtc >= next || next - nowUtc > TimeSpan.FromDays(1));
    }
}
