// <copyright file="RealmAdmission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic;

/// <summary>Decides which of the realms may run which the host has switched on.</summary>
public sealed class RealmAdmission
{
    private static readonly RealmKind[] PlayableOrder = [RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Classic];

    private readonly RealmSwitches _switches;
    private readonly HashSet<RealmKind> _admittedPlayable = [];
    private readonly bool _arenaAdmitted;
    private readonly bool _shouldDeferSealing;
    private readonly Dictionary<RealmKind, string> _exclusionReasons = [];

    /// <summary>Initializes a new instance of the <see cref="RealmAdmission"/> class.</summary>
    /// <param name="switches">What the host has switched on.</param>
    /// <param name="isLinked">Whether the host is linked to the hub.</param>
    /// <param name="isGrandfathered">Whether the host has had several realms since before the link was needed.</param>
    /// <param name="hasSeasonNineData">Whether Season 9 data is installed. When <c>false</c>, Season 9 doesn't count.</param>
    /// <param name="previousRealms">The realms which the host already ran together before the link was needed, if known.</param>
    /// <param name="soleRealmWithCharacters">The one playable season which already had characters before the link was needed, if any.</param>
    /// <param name="grandfatherProbe">Optional tri-state database probe result; <see cref="GrandfatherProbeResult.Unknown"/> defers sealing without granting unverified multi-realm rights.</param>
    /// <param name="unknownProbeSeasons">Optional seasons whose probe state was inconclusive; an unlinked single playable season is still admitted.</param>
    public RealmAdmission(
        RealmSwitches switches,
        bool isLinked,
        bool isGrandfathered,
        bool hasSeasonNineData = true,
        IReadOnlyCollection<RealmKind>? previousRealms = null,
        RealmKind? soleRealmWithCharacters = null,
        GrandfatherProbeResult? grandfatherProbe = null,
        IReadOnlyCollection<RealmKind>? unknownProbeSeasons = null)
    {
        this._switches = switches ?? throw new ArgumentNullException(nameof(switches));
        this.UnknownProbeSeasons = unknownProbeSeasons is { Count: > 0 } ? [.. unknownProbeSeasons.Distinct()] : [];
        this._shouldDeferSealing = grandfatherProbe == GrandfatherProbeResult.Unknown;
        var effectiveGrandfathered = grandfatherProbe switch
        {
            GrandfatherProbeResult.Grandfathered => true,
            GrandfatherProbeResult.NotGrandfathered or GrandfatherProbeResult.Unknown => false,
            _ => isGrandfathered,
        };

        var effectivePlayable = new List<RealmKind>(3);
        if (switches.SeasonSix)
        {
            effectivePlayable.Add(RealmKind.SeasonSix);
        }

        if (switches.SeasonNine)
        {
            if (hasSeasonNineData)
            {
                effectivePlayable.Add(RealmKind.SeasonNine);
            }
            else
            {
                this._exclusionReasons[RealmKind.SeasonNine] = BuildSeasonNineMissingDataMessage();
            }
        }

        if (switches.Classic)
        {
            effectivePlayable.Add(RealmKind.Classic);
        }

        if (isLinked)
        {
            foreach (var realm in effectivePlayable)
            {
                this._admittedPlayable.Add(realm);
            }

            if (switches.Arena)
            {
                if (this._admittedPlayable.Count > 0)
                {
                    this._arenaAdmitted = true;
                }
                else
                {
                    this._exclusionReasons[RealmKind.Arena] = BuildArenaAloneMessage();
                }
            }

            return;
        }

        if (effectivePlayable.Count == 0)
        {
            if (switches.Arena)
            {
                this._exclusionReasons[RealmKind.Arena] = BuildArenaAloneMessage();
            }

            return;
        }

        var previousSet = previousRealms?.ToHashSet();
        var hasOldMultiRealmRight = effectiveGrandfathered && previousSet is { Count: >= 2 };
        var unlinkedRule = 0;
        if (effectivePlayable.Count == 1)
        {
            // An unlinked single-season boot is admitted even when that season appears in UnknownProbeSeasons.
            var only = effectivePlayable[0];
            this._admittedPlayable.Add(only);
            if (switches.Arena)
            {
                if (hasOldMultiRealmRight && previousSet!.Contains(RealmKind.Arena) && previousSet.Contains(only))
                {
                    this._arenaAdmitted = true;
                }
                else
                {
                    this._exclusionReasons[RealmKind.Arena] = BuildArenaNeedsLinkMessage();
                }
            }

            return;
        }

        if (hasOldMultiRealmRight)
        {
            var keptPlayable = effectivePlayable.Where(previousSet!.Contains).ToList();
            if (keptPlayable.Count > 0)
            {
                foreach (var realm in keptPlayable)
                {
                    this._admittedPlayable.Add(realm);
                }

                if (switches.Arena)
                {
                    if (previousSet.Contains(RealmKind.Arena))
                    {
                        this._arenaAdmitted = true;
                    }
                    else
                    {
                        this._exclusionReasons[RealmKind.Arena] = BuildArenaNeedsLinkMessage();
                    }
                }

                unlinkedRule = 1;
            }
        }

        if (this._admittedPlayable.Count == 0
            && soleRealmWithCharacters is { } sole
            && effectivePlayable.Contains(sole))
        {
            this._admittedPlayable.Add(sole);
            unlinkedRule = 2;
        }

        if (this._admittedPlayable.Count == 0)
        {
            this._admittedPlayable.Add(effectivePlayable[0]);
            unlinkedRule = 3;
        }

        var keptNames = string.Join(", ", PlayableOrder.Where(this._admittedPlayable.Contains).Concat(this._arenaAdmitted ? [RealmKind.Arena] : []).Select(GetDisplayName));
        foreach (var realm in effectivePlayable.Where(x => !this._admittedPlayable.Contains(x)))
        {
            this._exclusionReasons[realm] = BuildUnlinkedExcludedMessage(realm, unlinkedRule, keptNames);
        }

        if (switches.Arena && !this._arenaAdmitted && !this._exclusionReasons.ContainsKey(RealmKind.Arena))
        {
            this._exclusionReasons[RealmKind.Arena] = BuildArenaNeedsLinkMessage();
        }
    }

    /// <summary>Gets a value indicating whether the first realm starts its game servers and its chat server.</summary>
    /// <remarks>Its process always runs, because the other realms need it. So it also starts them if nothing at all is switched on.</remarks>
    public bool ShouldStartGameServers
        => this._admittedPlayable.Contains(RealmKind.SeasonSix)
            || this._switches is { SeasonSix: false, SeasonNine: false, Arena: false, Classic: false };

    /// <summary>Gets a value indicating whether sealing should be deferred because the grandfather probe returned <see cref="GrandfatherProbeResult.Unknown"/>.</summary>
    public bool ShouldDeferSealing => this._shouldDeferSealing;

    /// <summary>Gets the seasons reported as having an unknown probe state.</summary>
    public IReadOnlyCollection<RealmKind> UnknownProbeSeasons { get; }

    /// <summary>Gets the explanation for each switched-on realm that isn't allowed to run.</summary>
    public IReadOnlyDictionary<RealmKind, string> ExclusionReasons => this._exclusionReasons;

    /// <summary>Checks whether the process of a realm may run.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns><c>false</c>, if it has to end.</returns>
    public bool IsAdmitted(RealmKind realm) => realm switch
    {
        RealmKind.SeasonNine => this._admittedPlayable.Contains(RealmKind.SeasonNine),
        RealmKind.Classic => this._admittedPlayable.Contains(RealmKind.Classic),
        RealmKind.Arena => this._arenaAdmitted,
        _ => true,
    };

    /// <summary>Gets the bilingual explanation for why a realm (or Season 6.3's game servers) isn't running, or <c>null</c> if it is running.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The reason, or <c>null</c> when running.</returns>
    public string? GetExclusionReason(RealmKind realm)
    {
        if (this._exclusionReasons.TryGetValue(realm, out var reason))
        {
            return reason;
        }

        if (this.IsAdmitted(realm))
        {
            return null;
        }

        var name = GetSeasonKey(realm);
        return $"The realm {name} isn't admitted. It has to be switched on."
            + Environment.NewLine
            + $"Mùa {name} chưa được phép chạy. Cần bật mùa này.";
    }

    private static string GetSeasonKey(RealmKind realm) => realm switch
    {
        RealmKind.SeasonNine => "s9",
        RealmKind.Arena => "arena",
        RealmKind.Classic => "classic",
        _ => "s6",
    };

    private static string GetDisplayName(RealmKind realm) => realm switch
    {
        RealmKind.SeasonNine => "Season 9",
        RealmKind.Arena => "Arena",
        RealmKind.Classic => "Classic",
        _ => "Season 6.3",
    };

    private static string BuildSeasonNineMissingDataMessage()
        => "The realm s9 isn't admitted. Season 9 data is missing, so Season 9 doesn't run."
            + Environment.NewLine
            + "Mùa s9 chưa được phép chạy. Thiếu dữ liệu Mùa 9 nên Mùa 9 không chạy.";

    private static string BuildArenaAloneMessage()
        => "The realm arena isn't admitted. Arena can't run alone without a playable season (Season 6.3, Season 9, or Classic)."
            + Environment.NewLine
            + "Mùa arena chưa được phép chạy. Arena không thể chạy một mình khi không có mùa chơi nào chạy (Season 6.3, Season 9 hoặc Classic).";

    private static string BuildArenaNeedsLinkMessage()
        => "The realm arena isn't admitted. Running Arena alongside another season needs a link to the hub."
            + Environment.NewLine
            + "Mùa arena chưa được phép chạy. Chạy Arena cùng với mùa khác cần liên kết với hub.";

    private static string BuildUnlinkedExcludedMessage(RealmKind realm, int rule, string keptNames)
    {
        var key = GetSeasonKey(realm);
        return rule switch
        {
            1 => $"The realm {key} isn't admitted. Without a hub link, only the seasons that already ran together remain active ({keptNames})."
                + Environment.NewLine
                + $"Mùa {key} chưa được phép chạy. Khi chưa liên kết với hub, chỉ giữ các mùa đã chạy cùng nhau trước đó ({keptNames}).",
            2 => $"The realm {key} isn't admitted. Without a hub link, only the season that already had characters remains active ({keptNames})."
                + Environment.NewLine
                + $"Mùa {key} chưa được phép chạy. Khi chưa liên kết với hub, chỉ giữ mùa đã có nhân vật trước đó ({keptNames}).",
            _ => $"The realm {key} isn't admitted. Without a hub link, only one season runs, chosen in the order Season 6.3, Season 9, Classic ({keptNames})."
                + Environment.NewLine
                + $"Mùa {key} chưa được phép chạy. Khi chưa liên kết với hub, chỉ chạy một mùa theo thứ tự Season 6.3, Season 9, Classic ({keptNames}).",
        };
    }
}
