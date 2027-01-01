// <copyright file="HostFeatureRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;

/// <summary>
/// What a host may use, by the kind of its account: a host whose folder is linked to a Google account may use everything
/// by default, a host without one gets the smaller set. The HNMO Hub can switch every function for each kind of host
/// and for a single host; the switch of the single host goes first.
/// </summary>
/// <remarks>
/// This is the only place which knows the defaults. It reads no files, so the game server, the admin panel and the
/// launcher decide the same way.
/// </remarks>
public sealed class HostFeatureRules
{
    /// <summary>The players who can be online at once on a server without a linked account.</summary>
    public const int DefaultOfflinePlayerLimit = 3;

    /// <summary>The bots which can be online at once in a season of a server without a linked account.</summary>
    public const int DefaultOfflineBotLimit = 10;

    /// <summary>The days a server which already existed keeps everything after the update.</summary>
    public const int NoticeDays = HNMO.Interfaces.HostRulesNotice.Days;

    private static readonly Dictionary<string, HostFeature> Catalogue = CreateCatalogue();

    private readonly bool _isLinked;
    private readonly bool _isNoticeTime;
    private readonly DateTimeOffset? _noticeEndsUtc;
    private readonly HostFeatureSwitches _kindSwitches;
    private readonly HostFeatureSwitches _hostSwitches;

    /// <summary>Initializes a new instance of the <see cref="HostFeatureRules"/> class.</summary>
    /// <param name="isLinked">Whether the folder is linked to a Google account.</param>
    /// <param name="noticeEndsUtc">When the notice time of a server which already existed ends; <see langword="null"/> for a new server.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="kindSwitches">The Hub's switches for this kind of host.</param>
    /// <param name="hostSwitches">The Hub's switches for this single host.</param>
    public HostFeatureRules(
        bool isLinked,
        DateTimeOffset? noticeEndsUtc,
        DateTimeOffset nowUtc,
        HostFeatureSwitches? kindSwitches = null,
        HostFeatureSwitches? hostSwitches = null)
    {
        this._isLinked = isLinked;
        this._noticeEndsUtc = noticeEndsUtc;
        this._isNoticeTime = !isLinked && noticeEndsUtc is { } end && nowUtc < end;
        this._kindSwitches = kindSwitches ?? HostFeatureSwitches.None;
        this._hostSwitches = hostSwitches ?? HostFeatureSwitches.None;
    }

    /// <summary>Gets a value indicating whether the host is linked to a Google account: signing in opens nothing more.</summary>
    public bool IsLinked => this._isLinked;

    /// <summary>Gets all functions which can be switched, in the order in which the Hub shows them.</summary>
    public static IReadOnlyCollection<HostFeature> All => Catalogue.Values;

    /// <summary>Gets a value indicating whether the server still has everything, because its notice time runs.</summary>
    public bool IsNoticeTime => this._isNoticeTime;

    /// <summary>Gets when the notice period ends (UTC) when present; <see langword="null"/> for a new server.</summary>
    public DateTimeOffset? NoticeEndsUtc => this._noticeEndsUtc;

    /// <summary>Maximum raised free player limit granted by the 5-host referral gift (Row 49).</summary>
    public const int MaxReferralPlayerCap = 25;

    /// <summary>Gets the players who can be online at once; <see langword="null"/> when only the licence decides. This cap only ever lowers.</summary>
    public int? PlayerLimit => this.Limit(this._hostSwitches.PlayerLimit, this._kindSwitches.PlayerLimit, DefaultOfflinePlayerLimit);

    /// <summary>Gets the signed raised free player limit from the 5-host referral gift (Row 49), capped at <see cref="MaxReferralPlayerCap"/>; <see langword="null"/> for offline or non-qualifying hosts.</summary>
    public int? ReferralPlayerCap => this._isLinked && this._hostSwitches.ReferralPlayers is > 0 and var rp
        ? Math.Min(MaxReferralPlayerCap, rp)
        : null;

    /// <summary>Gets the bots which can be online at once in one season; <see langword="null"/> for no limit.</summary>
    public int? BotLimit => this.Limit(this._hostSwitches.BotLimit, this._kindSwitches.BotLimit, DefaultOfflineBotLimit);

    /// <summary>Determines whether the host may use a function.</summary>
    /// <param name="key">The key of the function, see <see cref="HostFeatureKeys"/>.</param>
    /// <returns><see langword="true"/> when the host may use it.</returns>
    /// <exception cref="ArgumentException">The key isn't in the catalogue: a typing error must not open or lock anything.</exception>
    public bool IsAllowed(string key)
    {
        if (!Catalogue.TryGetValue(key, out var feature))
        {
            throw new ArgumentException($"Unknown host function '{key}'.", nameof(key));
        }

        if (this._hostSwitches.Features.TryGetValue(key, out var forThisHost))
        {
            return forThisHost;
        }

        if (this._isNoticeTime)
        {
            return true;
        }

        if (this._kindSwitches.Features.TryGetValue(key, out var forThisKind))
        {
            return forThisKind;
        }

        return this._isLinked || feature.OfflineDefault;
    }

    /// <summary>Explains whether a function is allowed and which layer decided it (<c>host</c>, <c>notice</c>, <c>hub</c>, or <c>default</c>).</summary>
    /// <param name="key">The key of the function, see <see cref="HostFeatureKeys"/>.</param>
    /// <returns>The effective decision and source layer.</returns>
    public (bool Allowed, string Source) Explain(string key)
    {
        if (!Catalogue.TryGetValue(key, out var feature))
        {
            throw new ArgumentException($"Unknown host function '{key}'.", nameof(key));
        }

        if (this._hostSwitches.Features.TryGetValue(key, out var forThisHost))
        {
            return (forThisHost, "host");
        }

        if (this._isNoticeTime)
        {
            return (true, "notice");
        }

        if (this._kindSwitches.Features.TryGetValue(key, out var forThisKind))
        {
            return (forThisKind, "hub");
        }

        return (this._isLinked || feature.OfflineDefault, "default");
    }

    private static Dictionary<string, HostFeature> CreateCatalogue()
    {
        var result = new Dictionary<string, HostFeature>(StringComparer.Ordinal);

        // Off for a host without a linked account.
        Add(HostFeatureKeys.CashShop, false);
        Add(HostFeatureKeys.CoinTopUp, false);
        Add(HostFeatureKeys.Bank, false);
        Add(HostFeatureKeys.Escrow, false);
        Add(HostFeatureKeys.PublicWebAddress, false);
        Add(HostFeatureKeys.OwnDomain, false);
        Add(HostFeatureKeys.OpenPorts, false);
        Add(HostFeatureKeys.RemoteControl, false);
        Add(HostFeatureKeys.RemoteAdminPanel, false);
        Add(HostFeatureKeys.LiveView, false);
        Add(HostFeatureKeys.TestBots, false);
        Add(HostFeatureKeys.ApiKeys, false);
        Add(HostFeatureKeys.Assistant, false);
        Add(HostFeatureKeys.GameDataEditing, false);
        Add(HostFeatureKeys.CommunityPages, false);
        Add(HostFeatureKeys.ItemAuction, false);
        Add(HostFeatureKeys.WebMarket, false);
        Add(HostFeatureKeys.OwnBrand, false);
        Add(HostFeatureKeys.ActivityHistory, false);
        Add(HostFeatureKeys.DuplicateItemsPage, false);
        Add(HostFeatureKeys.Charts, false);
        Add(HostFeatureKeys.OfflineTraining, false);
        Add(HostFeatureKeys.Vip, false);
        Add(HostFeatureKeys.DailyCheckIn, false);
        Add(HostFeatureKeys.CoinQuests, false);
        Add(HostFeatureKeys.AdvancedAntiCheat, false);
        Add(HostFeatureKeys.SeveralSeasons, false);

        // On for every host; the Hub can still switch them.
        Add(HostFeatureKeys.Tailscale, true);
        Add(HostFeatureKeys.PhonePlay, true);
        Add(HostFeatureKeys.Rates, true);
        Add(HostFeatureKeys.OwnEvents, true);
        Add(HostFeatureKeys.Gifts, true);
        Add(HostFeatureKeys.Bots, true);
        Add(HostFeatureKeys.AdminTeam, true);
        Add(HostFeatureKeys.CastleSiege, true);
        Add(HostFeatureKeys.GuildWar, true);
        return result;

        void Add(string key, bool offlineDefault) => result.Add(key, new HostFeature(key, offlineDefault));
    }

    private int? Limit(int? forThisHost, int? forThisKind, int offlineDefault)
    {
        if (forThisHost is >= 0)
        {
            return forThisHost;
        }

        if (this._isNoticeTime)
        {
            return null;
        }

        if (forThisKind is >= 0)
        {
            return forThisKind;
        }

        return this._isLinked ? null : offlineDefault;
    }
}
