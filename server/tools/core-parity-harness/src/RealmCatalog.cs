// <copyright file="RealmCatalog.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness;

/// <summary>
/// Supported HNMO realms, matching the canonical definitions in <c>HNMO.Interfaces.HnmoSeasonInstance</c>.
/// </summary>
public enum RealmId
{
    /// <summary>Season 6.3 (<c>s6</c>, database <c>hnmo</c>).</summary>
    S6 = 0,

    /// <summary>Season 9 (<c>s9</c>, database <c>hnmo_s9</c>).</summary>
    S9 = 1,

    /// <summary>Arena (<c>arena</c>, database <c>hnmo_arena</c>).</summary>
    Arena = 2,

    /// <summary>Classic 0.97d (<c>classic</c>, database <c>hnmo_classic</c>).</summary>
    Classic = 3,
}

/// <summary>
/// Canonical realm metadata mirrored from <c>HNMO.Interfaces.HnmoSeasonInstance</c>.
/// </summary>
/// <param name="Id">Typed realm identifier.</param>
/// <param name="Key">CLI and environment key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="DisplayName">Human-readable realm label.</param>
/// <param name="DatabaseName">Canonical PostgreSQL database name.</param>
/// <param name="PortOffset">Port offset relative to Season 6.3.</param>
public sealed record RealmDescriptor(
    RealmId Id,
    string Key,
    string DisplayName,
    string DatabaseName,
    int PortOffset);

/// <summary>
/// Registry and parser for the four canonical HNMO realms.
/// </summary>
public static class RealmCatalog
{
    /// <summary>Ordered metadata table for all four realms.</summary>
    public static IReadOnlyList<RealmDescriptor> All { get; } =
    [
        new(RealmId.S6, "s6", "Season 6.3", "hnmo", 0),
        new(RealmId.S9, "s9", "Season 9", "hnmo_s9", 100),
        new(RealmId.Arena, "arena", "Arena", "hnmo_arena", 200),
        new(RealmId.Classic, "classic", "Classic 0.97d", "hnmo_classic", 300),
    ];

    private static readonly Dictionary<RealmId, RealmDescriptor> ById =
        All.ToDictionary(r => r.Id);

    private static readonly Dictionary<string, RealmDescriptor> ByKey =
        All.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets metadata for a typed realm identifier.</summary>
    public static RealmDescriptor Get(RealmId realm) => ById[realm];

    /// <summary>Tries to parse a single realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public static bool TryParseSingle(string? value, out RealmId realm)
    {
        var key = value?.Trim();
        if (!string.IsNullOrEmpty(key) && ByKey.TryGetValue(key, out var descriptor))
        {
            realm = descriptor.Id;
            return true;
        }

        realm = default;
        return false;
    }

    /// <summary>Parses a single realm key or throws <see cref="FormatException"/>.</summary>
    public static RealmId ParseSingle(string value)
    {
        if (TryParseSingle(value, out var realm))
        {
            return realm;
        }

        throw new FormatException($"Unknown realm '{value}'. Expected one of: s6, s9, arena, classic.");
    }

    /// <summary>
    /// Parses a <c>--realm</c> selection (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>, or <c>all</c>).
    /// </summary>
    public static IReadOnlyList<RealmId> ParseSelection(string? value)
    {
        var key = value?.Trim();
        if (string.Equals(key, "all", StringComparison.OrdinalIgnoreCase))
        {
            return All.Select(r => r.Id).ToArray();
        }

        if (TryParseSingle(key, out var single))
        {
            return [single];
        }

        throw new FormatException($"Unknown realm selector '{value}'. Expected one of: s6, s9, arena, classic, all.");
    }

    /// <summary>Checks whether a realm selector matches a target realm (<c>all</c> matches every realm).</summary>
    public static bool SelectorMatches(string? selector, RealmId target)
    {
        var trimmed = selector?.Trim();
        if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return TryParseSingle(trimmed, out var parsed) && parsed == target;
    }
}
