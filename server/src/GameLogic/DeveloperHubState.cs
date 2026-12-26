// <copyright file="DeveloperHubState.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Interfaces;

/// <summary>What a server keeps of its exchanges with the HNMO developer's hub (<c>save/developer-hub.json</c>).</summary>
public sealed class DeveloperHubState
{
    /// <summary>Gets or sets when the last weekly report was taken (UTC).</summary>
    public DateTime? LastWeeklyUtc { get; set; }

    /// <summary>Gets or sets when a weekly report was last tried (UTC).</summary>
    public DateTime? LastWeeklyTryUtc { get; set; }

    /// <summary>Gets or sets the last licence request.</summary>
    public DeveloperHubRequest? Request { get; set; }

    /// <summary>Gets or sets the earliest next time a linked server asks the hub for its own licence (UTC).</summary>
    public DateTime? GivenLicenceNextUtc { get; set; }

    /// <summary>Gets or sets when this server asks the hub for its switches next.</summary>
    public DateTime? HostPolicyNextUtc { get; set; }

    /// <summary>Gets or sets the hub's mark of the last change this server fetched.</summary>
    public string? HostMark { get; set; }

    /// <summary>Gets or sets when this server looks at the hub's mark next.</summary>
    public DateTime? HostMarkNextUtc { get; set; }

    /// <summary>
    /// Gets or sets the acceptances of the host agreement the hub stored (account, computer and id of the acceptance), and
    /// when they were sent (UTC).
    /// </summary>
    public Dictionary<string, DateTime> HostAgreementsSentUtc { get; set; } = [];

    /// <summary>
    /// Gets or sets the acceptances of the host agreement the hub didn't store, with the same keys, and when each may be sent
    /// again (UTC). They stay in the log.
    /// </summary>
    public Dictionary<string, DateTime> HostAgreementsHeldUntilUtc { get; set; } = [];

    /// <summary>Gets or sets the earliest next time acceptances of the host agreement are sent (UTC).</summary>
    public DateTime? HostAgreementNextUtc { get; set; }

    /// <summary>
    /// Gets or sets when more players than allowed were first in the game at once (UTC): from then, more may play for a
    /// week while the admin panel asks the host to get a licence; after it, the limit holds. A valid licence clears it.
    /// </summary>
    public DateTime? GraceStartedUtc { get; set; }

    /// <summary>
    /// Gets or sets when the notice time of a host without a linked account began (UTC), see
    /// <see cref="DeveloperHub.NoteHostRulesStart"/>. For a new server it lies so far back that the time is over.
    /// </summary>
    public DateTime? HostRulesNoticeStartedUtc { get; set; }

    /// <summary>Gets or sets when the first-setup report was taken by the hub (UTC); none: not yet.</summary>
    public DateTime? SetupReportedUtc { get; set; }

    /// <summary>Gets or sets when the first-setup report was last tried (UTC).</summary>
    public DateTime? SetupTriedUtc { get; set; }

    /// <summary>Gets or sets the host's name for the reports (from the last licence request).</summary>
    public string HostName { get; set; } = string.Empty;

    /// <summary>Gets or sets how the developer can reach the host (from the last licence request).</summary>
    public string HostContact { get; set; } = string.Empty;

    /// <summary>Gets or sets how the host heard about HNMO (optional allow-listed tag for the first-setup report).</summary>
    public string? HeardFrom { get; set; }

    /// <summary>Gets or sets the ids of licences the developer withdrew.</summary>
    public List<string> WithdrawnLicences { get; set; } = [];

    /// <summary>Gets or sets the licence of this folder, as it was signed (<see cref="FolderLicence"/>).</summary>
    public string? Licence { get; set; }

    /// <summary>Gets or sets the mark of the licence file of an earlier version which was taken over last (SHA-256).</summary>
    public string? TakenLicenceFile { get; set; }

    /// <summary>Gets or sets the last genuine licence file this folder used; it counts while the file itself can't be read.</summary>
    public string? LastLicenceFile { get; set; }

    /// <summary>Gets or sets since when the licence file is there but can't be read (UTC).</summary>
    public DateTime? LicenceUnreadableSinceUtc { get; set; }

    /// <summary>Gets or sets the hub's signed list of withdrawn licences, as it came.</summary>
    public string? WithdrawalList { get; set; }

    /// <summary>Gets or sets the ids of licences whose legacy computer-name binding was permanently retired by the Hub.</summary>
    public List<string> RetiredLegacyLicenceIds { get; set; } = [];

    /// <summary>Gets or sets when the last paid-licence concurrency heartbeat completed (UTC).</summary>
    public DateTime? LastHeartbeatUtc { get; set; }

    /// <summary>Gets or sets the earliest time (UTC) the hub asked us to retry <c>/api/licence-heartbeat</c> after a 429 or 503.</summary>
    public DateTime? HeartbeatNextUtc { get; set; }

    /// <summary>Gets or sets the last cryptographically verified Hub timestamp returned by <c>/api/licence-heartbeat</c> (UTC).</summary>
    public DateTime? LastHeartbeatHubUtc { get; set; }

    /// <summary>Gets or sets the latest heartbeat status (<c>active</c>, <c>concurrent-flagged</c>, <c>withdrawn-extras</c>, <c>legacy-rejected</c>, or <c>machine-mismatch</c>).</summary>
    public string? HeartbeatStatus { get; set; }

    /// <summary>Gets or sets whether the Hub withdrew paid extras on the active paid licence (Free 10 + all features remain active).</summary>
    public bool HeartbeatWithdrawnExtras { get; set; }

    /// <summary>Gets or sets the allowed concurrent boot count from the last verified heartbeat (1 + linked second-machine add-ons).</summary>
    public int HeartbeatAllowedConcurrentBoots { get; set; } = 1;

    /// <summary>Gets or sets the observed concurrent boot count from the last verified heartbeat.</summary>
    public int HeartbeatObservedConcurrentBoots { get; set; }

    /// <summary>Gets or sets whether concurrent boot usage exceeded <see cref="HeartbeatAllowedConcurrentBoots"/>.</summary>
    public bool HeartbeatConcurrentFlag { get; set; }

    /// <summary>Gets or sets the plain English notice from the last verified heartbeat.</summary>
    public string? HeartbeatNoticeEn { get; set; }

    /// <summary>Gets or sets the plain Vietnamese notice from the last verified heartbeat.</summary>
    public string? HeartbeatNoticeVi { get; set; }

    /// <summary>Gets or sets the licence the heartbeat values below belong to; another licence starts with none of them.</summary>
    public string? HeartbeatLicenceId { get; set; }

    /// <summary>Gets or sets the highest verified heartbeat revision.</summary>
    public long HeartbeatRevision { get; set; }

    /// <summary>Gets or sets the hub's time of the last answer that confirmed <see cref="HeartbeatLicenceId"/> for this folder (UTC).</summary>
    public DateTime? PlanConfirmedHubUtc { get; set; }

    /// <summary>Gets or sets the id of the computer <see cref="PlanConfirmedHubUtc"/> is about.</summary>
    public string? PlanConfirmedMachine { get; set; }

    /// <summary>Gets or sets the licence, bound to another computer id, which this folder uses since <see cref="NewComputerSinceUtc"/>.</summary>
    public string? NewComputerLicenceId { get; set; }

    /// <summary>Gets or sets the id of the computer <see cref="NewComputerSinceUtc"/> was noted on.</summary>
    public string? NewComputerMachine { get; set; }

    /// <summary>Gets or sets since when the folder uses its licence on a computer with another id (UTC).</summary>
    public DateTime? NewComputerSinceUtc { get; set; }

    /// <summary>Gets or sets the ISO UTC expiry of the offline grace window from the last verified heartbeat.</summary>
    public string? HeartbeatGraceExpiresUtc { get; set; }

    /// <summary>Gets or sets when the developer hub was last reached (UTC).</summary>
    public DateTime? LastHubReachUtc { get; set; }

    /// <summary>Gets or sets when hub unreachability began continuously (UTC); cleared on any response.</summary>
    public DateTime? FirstHubUnreachableUtc { get; set; }

    /// <summary>Gets or sets when a try to reach the developer hub last failed (UTC).</summary>
    public DateTime? LastHubFailedUtc { get; set; }

    /// <summary>Gets or sets the key the hub gave this computer for forwarding automatic error reports.</summary>
    public string? AutoErrorKey { get; set; }

    /// <summary>Gets or sets the purchase or trial whose licence is awaited; none: nothing is awaited.</summary>
    public DeveloperHubPurchase? Purchase { get; set; }

    /// <summary>Gets or sets whether the hub said this computer already had its free trial.</summary>
    public bool TrialUsed { get; set; }

    /// <summary>Gets or sets the hub's last licence package list (JSON), kept for <see cref="DeveloperHub.PackageCacheAge"/>.</summary>
    public string? PackagesJson { get; set; }

    /// <summary>Gets or sets when <see cref="PackagesJson"/> was fetched (UTC).</summary>
    public DateTime? PackagesFetchedUtc { get; set; }

    /// <summary>
    /// Gets or sets the hub's switch for the licence's folder limit, from its last answer (kept under
    /// <see cref="HNMO.Interfaces.HubFolderLimits.StatePropertyName"/>, which the launcher writes too); none: off.
    /// </summary>
    public HNMO.Interfaces.HubFolderLimits? FolderLimits { get; set; }

    /// <summary>Gets or sets the hub's reporting cadence and cap settings from the last answer.</summary>
    public DeveloperHubReportSettings Reports { get; set; } = new();

    /// <summary>Gets or sets the signed feature policy envelope received from the Hub.</summary>
    public System.Text.Json.Nodes.JsonObject? FeaturePolicy { get; set; }

    /// <summary>Gets or sets the monotonic revision of the persisted signed feature policy.</summary>
    public long FeaturePolicyRevision { get; set; }

    /// <summary>Gets or sets the ISO UTC <c>issuedAt</c> timestamp of the persisted signed feature policy.</summary>
    public string? FeaturePolicyIssuedAtUtc { get; set; }

    /// <summary>Gets or sets the monotonic UTC high-water clock timestamp observed during policy verification.</summary>
    public string? FeaturePolicyClockHighWaterUtc { get; set; }

    /// <summary>Gets or sets the ISO UTC timestamp when the persisted feature policy was stored.</summary>
    public string? FeaturePolicyReceivedUtc { get; set; }

    /// <summary>Gets or sets the globally disabled feature identifiers from the most recent cryptographically verified policy.</summary>
    public List<string> LastVerifiedGlobalDisable { get; set; } = [];

    /// <summary>Gets or sets the host-disabled feature identifiers from the most recent cryptographically verified policy.</summary>
    public List<string> LastVerifiedDisabledFeatures { get; set; } = [];

    /// <summary>Gets or sets the remote season switches from the most recent cryptographically verified policy.</summary>
    public List<HNMO.Security.Core.SeasonSwitchEntry> LastVerifiedSeasonSwitches { get; set; } = [];

    /// <summary>Gets or sets when the last bug-report batch was taken by the hub (UTC).</summary>
    public DateTime? LastBugsUtc { get; set; }

    /// <summary>Gets or sets when a bug-report batch was last tried (UTC).</summary>
    public DateTime? LastBugsTryUtc { get; set; }

    /// <summary>Gets or sets the earliest time (UTC) the hub asked us to retry <c>/api/bugs</c> after a 429.</summary>
    public DateTime? BugsNextUtc { get; set; }

    /// <summary>Gets or sets the earliest time (UTC) the hub asked us to retry <c>/api/weekly</c> after a 429.</summary>
    public DateTime? WeeklyNextUtc { get; set; }

    /// <summary>Gets or sets when the hub took the last statistics report (UTC).</summary>
    public DateTime? LastStatisticsUtc { get; set; }

    /// <summary>Gets or sets the earliest time (UTC) of the next statistics report.</summary>
    public DateTime? StatisticsNextUtc { get; set; }

    /// <summary>Gets or sets the signed HNMO Hub host-account link receipt persisted for offline verification.</summary>
    public HostAccountLinkState? HostAccountLink { get; set; }

    /// <summary>Gets or sets the Hub account bearer token used only for host-side Hub link refresh/unlink requests.</summary>
    public string? HostAccountToken { get; set; }

    /// <summary>
    /// Gets or sets when the hub refused the account's sign-in (UTC): it ended there, or the computer isn't linked to it any more.
    /// The host has to sign in once more; <c>null</c> while it holds.
    /// </summary>
    public DateTime? HostAccountRefusedUtc { get; set; }

    /// <summary>Gets or sets the monotonic minimum accepted Hub link revision for anti-rollback protection.</summary>
    public long HostAccountLinkMinRevision { get; set; }

    /// <summary>Gets or sets the monotonic UTC high-water timestamp for offline Hub link anti-rollback.</summary>
    public DateTimeOffset? HostAccountLinkClockHighWaterUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether this host is currently published in the Hub directory (<c>POST /api/directory</c>).</summary>
    public bool DirectoryListed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the Hub directory has an entry of this host which isn't shown, because no
    /// season runs: it keeps the host's short code.
    /// </summary>
    public bool DirectoryHidden { get; set; }

    /// <summary>
    /// Gets or sets the short code which the hub gave this host. It's sent again as long as the entry exists: without a
    /// code chosen by the host it is made of the game's name, and that can differ between the seasons.
    /// </summary>
    public string? DirectoryCode { get; set; }

    /// <summary>Gets or sets the seasons of the Hub directory's entry; a program which stops takes its own out.</summary>
    public List<string> DirectorySeasons { get; set; } = [];

    /// <summary>Gets or sets when reports were sent to the Hub directory in the last hour (UTC), by any program of the folder.</summary>
    public List<DateTime> DirectoryCallsUtc { get; set; } = [];

    /// <summary>Gets or sets the earliest time (UTC) the hub asked us to retry <c>/api/directory</c> after a 429.</summary>
    public DateTime? DirectoryNextUtc { get; set; }

    /// <summary>Gets or sets when the last Hub directory sync completed (UTC); none, when the entry has to be sent again.</summary>
    public DateTime? DirectorySyncedUtc { get; set; }
}

/// <summary>Reporting cadence and cap settings returned by the developer hub in <c>reports</c>.</summary>
public sealed class DeveloperHubReportSettings
{
    /// <summary>Gets or sets the minimum hours between <c>/api/bugs</c> sends.</summary>
    public int BugHours { get; set; } = 24;

    /// <summary>Gets or sets the maximum number of bugs sent per <c>/api/bugs</c> batch.</summary>
    public int BugsPerDay { get; set; } = 20;

    /// <summary>Gets or sets the minimum days between <c>/api/weekly</c> sends.</summary>
    public int WeeklyMinDays { get; set; } = 7;
}
