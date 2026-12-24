// <copyright file="DeveloperHub.Withdrawals.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// The hub's signed list of withdrawn licences, which comes with the answer to the weekly report. A server which has one no longer
/// follows the unsigned word "revoked" of that answer.
/// </summary>
public static partial class DeveloperHub
{
    private static WithdrawalList? _openedWithdrawals;

    /// <summary>
    /// Gets the signed list, if this licence stands on it and wasn't confirmed by the hub after the list was made. The save folder can
    /// come from an older backup: a host whose plan is in force again must not wait for the next weekly report.
    /// </summary>
    /// <param name="licenceId">The licence's id.</param>
    /// <returns>The signed document; <c>null</c> when it says nothing against this licence.</returns>
    public static byte[]? WithdrawalListAgainst(string? licenceId)
    {
        var state = ReadState();
        if (licenceId is not { Length: > 0 }
            || OpenWithdrawals(state.WithdrawalList) is not { } list
            || !list.LicenceIds.Contains(licenceId))
        {
            return null;
        }

        var isConfirmedLater = string.Equals(state.HeartbeatLicenceId, licenceId, StringComparison.Ordinal)
            && state.PlanConfirmedHubUtc is { } confirmed
            && confirmed > list.IssuedUtc;
        return isConfirmedLater ? null : Encoding.UTF8.GetBytes(list.Document);
    }

    /// <summary>Keeps the signed list of an answer when it is genuine and not older than the one which is kept.</summary>
    /// <param name="state">The state.</param>
    /// <param name="answer">The hub's answer.</param>
    /// <returns>Whether this server has a genuine list, now or from before.</returns>
    private static bool ApplyWithdrawalList(DeveloperHubState state, JsonNode? answer)
    {
        var known = OpenWithdrawals(state.WithdrawalList);
        if ((answer as JsonObject)?["withdrawals"] is JsonObject document
            && OpenWithdrawals(document.ToJsonString()) is { } received
            && (known is null || received.Revision > known.Revision))
        {
            state.WithdrawalList = received.Document;

            // The unsigned word from before ends with the first signed list; what the hub signed for this very licence stays.
            var signedId = state.HeartbeatWithdrawnExtras ? state.HeartbeatLicenceId : null;
            state.WithdrawnLicences.RemoveAll(id => !received.LicenceIds.Contains(id) && !string.Equals(id, signedId, StringComparison.Ordinal));
            return true;
        }

        return known is not null;
    }

    private static WithdrawalList? OpenWithdrawals(string? document)
    {
        if (document is not { Length: > 0 })
        {
            return null;
        }

        var testKey = Volatile.Read(ref _testHeartbeatPublicKeyPem);
        if (Volatile.Read(ref _openedWithdrawals) is { } opened && string.Equals(opened.Document, document, StringComparison.Ordinal) && ReferenceEquals(opened.TestKey, testKey))
        {
            return opened;
        }

        var bytes = Encoding.UTF8.GetBytes(document);
        var payload = testKey is { Length: > 0 }
            ? SignedHubDocument.Open(bytes, SignedHubDocument.WithdrawnLicences, [testKey])
            : EntitlementAuthority.OpenWithdrawalList(bytes);
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.GetProperty("v").GetInt32() != 1
                || !DateTimeOffset.TryParse(root.GetProperty("issued").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var issued))
            {
                return null;
            }

            var ids = root.GetProperty("withdrawn").EnumerateArray()
                .Where(id => id.ValueKind == JsonValueKind.String)
                .Select(id => id.GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var revision = root.GetProperty("revision").GetInt64();
            if (revision < 1)
            {
                return null;
            }

            var list = new WithdrawalList(document, testKey, revision, issued.UtcDateTime, ids);
            Volatile.Write(ref _openedWithdrawals, list);
            return list;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }

    private sealed record WithdrawalList(string Document, byte[]? TestKey, long Revision, DateTime IssuedUtc, HashSet<string> LicenceIds);
}
