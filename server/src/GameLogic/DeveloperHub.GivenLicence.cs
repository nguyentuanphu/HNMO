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
    private static readonly TimeSpan GivenLicenceInterval = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan GivenLicenceRefusedInterval = TimeSpan.FromHours(6);

    private static readonly TimeSpan GivenLicenceSoonPause = TimeSpan.FromMinutes(1);

    private static DateTime _givenLicenceSoonUtc;

    /// <summary>
    /// The next round asks the hub for this server's licence instead of waiting for its time: somebody opened the admin panel,
    /// perhaps right after the plan was given. At most once a minute, and not while the hub refuses the sign-in.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether the next round asks because of this call.</returns>
    public static bool AskForGivenLicenceSoon(DateTime nowUtc)
    {
        var state = ReadState();
        if (string.IsNullOrWhiteSpace(state.HostAccountToken)
            || state.HostAccountRefusedUtc is not null
            || state.Purchase is not null
            || state.GivenLicenceNextUtc is not { } next
            || next <= nowUtc
            || (nowUtc >= _givenLicenceSoonUtc && nowUtc - _givenLicenceSoonUtc < GivenLicenceSoonPause))
        {
            return false;
        }

        _givenLicenceSoonUtc = nowUtc;
        ChangeState(s => s.GivenLicenceNextUtc = nowUtc);
        return true;
    }

    /// <summary>For tests: forgets when the admin panel asked last.</summary>
    internal static void ResetGivenLicenceSoon() => _givenLicenceSoonUtc = default;

    /// <summary>Whether this server should ask for its licence now.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to ask.</returns>
    public static bool IsGivenLicenceCheckDue(DateTime nowUtc) => IsGivenLicenceCheckDue(nowUtc, IsHostLinkedToHub().IsLinked);

    /// <summary>
    /// Whether this server should ask only so that its sign-in goes on: while a purchase waits for its own licence no other one
    /// is fetched, but the wait can be longer than the sign-in lasts.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to ask; <see cref="FetchGivenLicenceAsync"/> then brings no licence.</returns>
    public static bool IsSignInRenewalDue(DateTime nowUtc) => IsSignInRenewalDue(nowUtc, IsHostLinkedToHub().IsLinked);

    /// <summary>Asks the hub for this server's own licence; while a purchase waits, only for the sign-in to go on.</summary>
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
        AddFolder(ask);
        var (ok, status, answer, _, _, serverDateUtc) = await PostWithStatusAndDateAsync("api/account/host-licence", ask, client, accountToken: token).ConfigureAwait(false);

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

            if (ok && answer?["featurePolicy"] is JsonObject)
            {
                ApplyFeaturePolicy(s, answer, nowUtc, serverDateUtc);
                s.HostPolicyNextUtc = nowUtc + GivenLicenceInterval + GivenLicenceSoonPause;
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

        // Also when the purchase was started while the hub answered.
        return ReadState().Purchase is null ? new(GivenLicenceOutcome.Given, licence) : new(GivenLicenceOutcome.NothingNew);
    }

    /// <summary>
    /// Whether to ask for the hub's switches for this server (folder limit, functions, seasons). They come with the given
    /// licence too; a server without an account, or whose sign-in ended, asks for them alone.
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to ask.</returns>
    public static bool IsHostPolicyCheckDue(DateTime nowUtc)
        => ReadState().HostPolicyNextUtc is not { } next || nowUtc >= next || next - nowUtc > TimeSpan.FromDays(1);

    /// <summary>Asks the hub for its switches for this server, so that one changed there takes effect within minutes.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>Whether the hub answered with them.</returns>
    public static async Task<bool> FetchHostPolicyAsync(DateTime nowUtc, HttpClient? client = null)
    {
        var (ok, status, answer, _, _, serverDateUtc) = await PostWithStatusAndDateAsync("api/host-policy", new JsonObject(), client).ConfigureAwait(false);
        var isPolicy = ok && answer?["featurePolicy"] is JsonObject;

        // An older hub doesn't know the question: the switches come with the weekly report then.
        var wait = isPolicy || status == 0 || status >= 500 ? GivenLicenceInterval : GivenLicenceRefusedInterval;
        if (answer?["retryAfterSeconds"] is JsonValue retry && retry.TryGetValue<int>(out var seconds) && seconds is > 0 and <= 86_400)
        {
            wait = TimeSpan.FromSeconds(seconds);
        }

        ChangeState(s =>
        {
            s.HostPolicyNextUtc = nowUtc + wait;
            if (isPolicy)
            {
                ApplyFeaturePolicy(s, answer, nowUtc, serverDateUtc);
            }
        });
        return isPolicy;
    }

    /// <summary>Whether the host has to sign in with the hub account once more before the hub gives or takes anything for this server.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c>, when the sign-in is missing or the hub refused it.</returns>
    public static bool IsAccountSignInNeeded(DeveloperHubState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return string.IsNullOrWhiteSpace(state.HostAccountToken) || state.HostAccountRefusedUtc is not null;
    }

    /// <summary>
    /// Whether the hub gave no sign-in for this server when it was linked (an older hub, or a link from before): signing in again
    /// may bring none either. A plan can still be asked for and fetched without it.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c>, when there is no sign-in and none was refused.</returns>
    public static bool IsAccountSignInMissing(DeveloperHubState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return string.IsNullOrWhiteSpace(state.HostAccountToken) && state.HostAccountRefusedUtc is null;
    }

    /// <summary>
    /// The host signed in again, but the hub sent no sign-in for the server: a refused one is given up, so that the page
    /// doesn't send the host to the sign-in again and again.
    /// </summary>
    public static void ForgetRefusedSignIn() => ChangeState(s =>
    {
        if (s.HostAccountRefusedUtc is not null)
        {
            s.HostAccountToken = null;
            s.HostAccountRefusedUtc = null;
        }
    });

    /// <summary>The hub refuses the account: not signed in any more (401), not allowed or signed in for another computer or folder (403) or not linked to this computer (409).</summary>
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
        // A purchase waits for its own licence: another one installed meanwhile would leave it waiting for good.
        var state = ReadState();
        return state.Purchase is null && IsAccountAskDue(state, nowUtc, isLinked);
    }

    /// <summary>Whether this server should ask only so that its sign-in goes on.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="isLinked">Whether the server is linked to a hub account.</param>
    /// <returns>Whether to ask.</returns>
    internal static bool IsSignInRenewalDue(DateTime nowUtc, bool isLinked)
    {
        var state = ReadState();
        return state.Purchase is not null && IsAccountAskDue(state, nowUtc, isLinked);
    }

    private static bool IsAccountAskDue(DeveloperHubState state, DateTime nowUtc, bool isLinked)
    {
        return isLinked
            && !string.IsNullOrWhiteSpace(state.HostAccountToken)
            && (state.GivenLicenceNextUtc is not { } next || nowUtc >= next || next - nowUtc > TimeSpan.FromDays(1));
    }
}
