// <copyright file="HnmoStateOwnership.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// Which program owns a state when the seasons run next to a Shared Host: every state has exactly one owner, and no
/// other program writes it. The Shared Host owns what is the same for all seasons; everything else (news, gift codes,
/// second passwords, the activity log, ...) belongs to the program of the season, which keeps it in
/// its memory and answers the website with it.
/// </summary>
public static class HnmoStateOwnership
{
    /// <summary>The section of the website's mail settings.</summary>
    public const string WebsiteMailSection = "websiteMail";

    /// <summary>The section of the paid top-ups which a season still has to count for its milestones.</summary>
    public const string PaidTopUpsSection = "bankTopUpPaid";

    /// <summary>The section of the transfers for an escrow contract, which its season carries out.</summary>
    public const string PaidEscrowSection = "bankEscrowPaid";

    /// <summary>The section which names the top-ups the Shared Host took over from the seasons' own files.</summary>
    public const string TakenTopUpsSection = "bankTopUpTaken";

    /// <summary>
    /// The activity log only ever gets new lines, so each program keeps its own part: the Shared Host the bans, sign-ins
    /// and settings done on its panel, a season what happens in its game. The way back joins them.
    /// </summary>
    public const string ActivityLogFeature = "activityLog.entry";

    /// <summary>Gets the sections of <c>hnmo-state.json</c> which the Shared Host owns.</summary>
    public static IReadOnlySet<string> SharedSections { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "hostFeaturePauses",
        "hostPhoneReach",
        WebsiteMailSection,
        "bankTopUps",
        "bankTopUpUnverified",
        "bankTopUpParked",
        "bankTopUpReceipts",
        PaidTopUpsSection,
        PaidEscrowSection,
        TakenTopUpsSection,
    };

    /// <summary>
    /// Gets the shared sections which a season never writes: the coins are shared, so there is one list of top-ups with
    /// one lock, and a season which is off can't hide an open one.
    /// </summary>
    private static readonly HashSet<string> SharedHostOnlySections = new(SharedSections.Except(["hostFeaturePauses", "hostPhoneReach"]), StringComparer.Ordinal);

    /// <summary>Gets the features of <c>hnmo.player_feature_state</c> which the Shared Host's database owns.</summary>
    public static IReadOnlySet<string> SharedFeatures { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "accounts.softDelete",
        "accounts.purgedTombstones",
        "accounts.lastLogin",
        "bootstrap.nameDuplicates",
        "accountSafety.login",
        "host.setupChecklist",
    };

    /// <summary>Gets the beginnings of further features which the Shared Host's database owns.</summary>
    public static IReadOnlyList<string> SharedFeaturePrefixes { get; } = ["moderation.", "website.email."];

    /// <summary>Gets a value indicating whether this program is a season next to a Shared Host.</summary>
    public static bool IsNextToSharedHost
        => HnmoHostModeParser.TryParse(Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName), out var mode) && mode == HnmoHostMode.Realm;

    /// <summary>Whether the Shared Host owns a section of the state file.</summary>
    /// <param name="section">The section key.</param>
    /// <returns><c>true</c> for the Shared Host's, <c>false</c> for a season's.</returns>
    public static bool IsSharedSection(string section) => SharedSections.Contains(section);

    /// <summary>Whether the Shared Host's database owns a feature's rows.</summary>
    /// <param name="feature">The feature key.</param>
    /// <returns><c>true</c> for the Shared Host's, <c>false</c> for a season's.</returns>
    public static bool IsSharedFeature(string feature)
        => SharedFeatures.Contains(feature) || SharedFeaturePrefixes.Any(p => feature.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Whether this program may write a section.</summary>
    /// <param name="section">The section key.</param>
    /// <returns><c>false</c> on the Shared Host for a season's, and on a season next to one for the Shared Host's.</returns>
    public static bool IsSectionWritableHere(string section)
        => HnmoSeasonInstance.IsStandaloneSharedHostEnabled() ? IsSharedSection(section) : !(IsNextToSharedHost && SharedHostOnlySections.Contains(section));

    /// <summary>Refuses to write a season's section from the Shared Host, and the Shared Host's from a season.</summary>
    /// <param name="section">The section key.</param>
    /// <exception cref="HnmoStateOwnershipException">Another program owns the section.</exception>
    public static void EnsureSectionWritableHere(string section)
    {
        EnsureWritableHere(section, IsSharedSection(section));
        if (!IsSectionWritableHere(section))
        {
            throw new HnmoStateOwnershipException($"'{section}' belongs to the Shared Host. Open this page in the shared admin panel. / Dữ liệu này do máy chủ dùng chung giữ, hãy mở trang này ở trang quản trị dùng chung.");
        }
    }

    /// <summary>Refuses to write a season's rows from the Shared Host.</summary>
    /// <param name="feature">The feature key.</param>
    public static void EnsureFeatureWritableHere(string feature)
        => EnsureWritableHere(feature, IsSharedFeature(feature) || feature == ActivityLogFeature);

    /// <summary>
    /// Refuses to write a season's state from the Shared Host. No season would read it: a gift code would be refused, a
    /// news post never shown, a locked player stay locked, while the page says that it's done.
    /// </summary>
    /// <param name="state">The section or feature key.</param>
    /// <param name="isShared">Whether the Shared Host owns it.</param>
    /// <exception cref="HnmoStateOwnershipException">This is the Shared Host and the state belongs to a season.</exception>
    private static void EnsureWritableHere(string state, bool isShared)
    {
        if (!isShared && HnmoSeasonInstance.IsStandaloneSharedHostEnabled())
        {
            throw new HnmoStateOwnershipException($"'{state}' belongs to each season. Open this page in the season's own admin panel. / Dữ liệu này do từng mùa giữ, hãy mở trang này ở trang quản trị của mùa đó.");
        }
    }
}
