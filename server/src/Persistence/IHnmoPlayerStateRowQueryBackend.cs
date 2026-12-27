// <copyright file="IHnmoPlayerStateRowQueryBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Optional bounded row reads for account-facing plug-ins; existing backends remain compatible.</summary>
public interface IHnmoPlayerStateRowQueryBackend : IHnmoPlayerStateRowBackend
{
    /// <summary>Reads one exact active feature/scope key without loading unrelated player payloads.</summary>
    /// <param name="feature">The feature key.</param>
    /// <param name="scopeId">The exact scope identifier.</param>
    /// <returns>The existing row, or null.</returns>
    HnmoFeatureRow? FindRow(string feature, string scopeId);

    /// <summary>Reads a bounded literal scope prefix, newest first with a stable scope-key tie-break.</summary>
    /// <param name="feature">The feature key.</param>
    /// <param name="scopePrefix">The literal scope prefix. Use an empty string to query the whole feature.</param>
    /// <param name="offset">The nonnegative number of matching rows to skip.</param>
    /// <param name="limit">The maximum rows, between 1 and 101.</param>
    /// <returns>Only the bounded matching page.</returns>
    IReadOnlyList<HnmoFeatureRow> LoadScopePage(string feature, string scopePrefix, int offset, int limit);

    /// <summary>Reads the active log rows containing an exact origin serial, using the same activity store.</summary>
    /// <param name="serial">The origin serial, maintained by item persistence.</param>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <returns>The bounded results, or null if this backend does not support indexed serial reads.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit) => null;

    /// <summary>Reads recent active activity rows with optional server-side bot and kind filtering.</summary>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <param name="excludeBots">Whether rows flagged <c>isBot</c> are excluded before limiting.</param>
    /// <param name="excludedKeys">Optional case-insensitive bot login/character keys to exclude before limiting.</param>
    /// <param name="allowedKinds">Optional serialized activity kind values to include before limiting.</param>
    /// <returns>The bounded results, or null if this backend does not support filtered recent reads.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null, IReadOnlyCollection<int>? allowedKinds = null) => null;

    /// <summary>Reads recent active activity rows with server-side bot, kind, and non-blank account filtering before limiting.</summary>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <param name="excludeBots">Whether rows flagged <c>isBot</c> are excluded before limiting.</param>
    /// <param name="excludedKeys">Optional case-insensitive bot login/character keys to exclude before limiting.</param>
    /// <param name="allowedKinds">Optional serialized activity kind values to include before limiting.</param>
    /// <param name="requireAccount">Whether rows with blank accounts are excluded before limiting.</param>
    /// <returns>The bounded results, or null if this backend does not support account-required recent reads.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys, IReadOnlyCollection<int>? allowedKinds, bool requireAccount)
        => requireAccount ? null : this.LoadActivityRecentPage(fromUtc, limit, excludeBots, excludedKeys, allowedKinds);

    /// <summary>Reads active item log rows with optional server-side bot exclusion before limiting.</summary>
    /// <param name="serial">The origin serial, maintained by item persistence.</param>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <param name="excludeBots">Whether rows flagged <c>isBot</c> are excluded before limiting.</param>
    /// <param name="excludedKeys">Optional case-insensitive bot login/character keys to exclude before limiting.</param>
    /// <returns>The bounded results, or null if filtered item reads are not supported.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null)
        => excludeBots || excludedKeys is { Count: > 0 } ? null : this.LoadActivityItemPage(serial, fromUtc, limit);

    /// <summary>Reads active item log rows with server-side bot, kind, and non-blank account filtering before limiting.</summary>
    /// <param name="serial">The origin serial, maintained by item persistence.</param>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <param name="excludeBots">Whether rows flagged <c>isBot</c> are excluded before limiting.</param>
    /// <param name="excludedKeys">Optional case-insensitive bot login/character keys to exclude before limiting.</param>
    /// <param name="allowedKinds">Optional serialized activity kind values to include before limiting.</param>
    /// <param name="requireAccount">Whether rows with blank accounts are excluded before limiting.</param>
    /// <returns>The bounded results, or null if kind/account filtered item reads are not supported.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys, IReadOnlyCollection<int>? allowedKinds, bool requireAccount = false)
        => allowedKinds is { Count: > 0 } || requireAccount ? null : this.LoadActivityItemPage(serial, fromUtc, limit, excludeBots, excludedKeys);

    /// <summary>
    /// Reads one page of the active activity rows which may match the filter, newest first (then by descending ordinal scope id).
    /// No matching row is left out, but the caller has to check the rows: some which don't match may be among them.
    /// </summary>
    /// <param name="filter">The filter.</param>
    /// <param name="after">The last row of the previous page, or null for the first page.</param>
    /// <param name="limit">The maximum number of rows. Fewer rows mean that there are no more.</param>
    /// <returns>The page, or null if this backend does not support filtered activity reads.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityFilteredPage(HnmoActivityRowFilter filter, HnmoFeatureRow? after, int limit) => null;

    /// <summary>Reads only the latest stored economy jewel projection.</summary>
    /// <returns>The bounded projection, or null when none is available.</returns>
    HnmoFeatureRow? LoadLatestEconomyJewels() => null;

    /// <summary>Reads a bounded active activity page for a recorded kind and combat mode.</summary>
    /// <param name="kind">The persisted numeric activity kind.</param>
    /// <param name="mode">The persisted numeric PvP mode.</param>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <returns>The bounded results, or null if this backend has no mode query.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityCombatPage(int kind, int mode, DateTime fromUtc, int limit) => null;

    /// <summary>Reads a bounded active PvP combat page with optional server-side bot exclusion before limiting.</summary>
    /// <param name="kind">The persisted numeric activity kind.</param>
    /// <param name="mode">The persisted numeric PvP mode.</param>
    /// <param name="fromUtc">The inclusive retention cutoff.</param>
    /// <param name="limit">The maximum number of matches, between 1 and 101.</param>
    /// <param name="excludeBots">Whether rows flagged <c>isBot</c> are excluded before limiting.</param>
    /// <param name="excludedKeys">Optional case-insensitive bot login/character keys to exclude before limiting.</param>
    /// <returns>The bounded results, or null if filtered combat reads are not supported.</returns>
    IReadOnlyList<HnmoFeatureRow>? LoadActivityCombatPage(int kind, int mode, DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null)
        => excludeBots || excludedKeys is { Count: > 0 } ? null : this.LoadActivityCombatPage(kind, mode, fromUtc, limit);
}
