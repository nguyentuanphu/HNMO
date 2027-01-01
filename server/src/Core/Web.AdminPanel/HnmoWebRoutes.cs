// <copyright file="HnmoWebRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.CustomModules;

/// <summary>
/// Single route-table file containing provisional HTTP route constants for all HNMO web endpoints.
/// Keep all provisional route paths here so final paths can be renamed in one place.
/// </summary>
public static class HnmoWebRoutes
{
    /// <summary>Provisional anonymous read-only endpoint for the public item trail.</summary>
    public const string PublicItemTrail = "/api/public/item-trail";

    /// <summary>Provisional anonymous read-only endpoint for public weekly leaderboards.</summary>
    public const string PublicLeaderboard = "/api/public/leaderboards";

    /// <summary>Provisional anonymous non-cached read-only endpoint for public item auctions.</summary>
    public const string PublicAuction = "/api/public/auctions";

    /// <summary>Provisional anonymous non-cached read-only endpoint for open public escrow contracts.</summary>
    public const string PublicEscrowBrowse = "/api/public/escrow";

    /// <summary>Provisional authenticated non-cached read-only endpoint for a caller's own escrow account view.</summary>
    public const string EscrowAccountView = "/api/escrow/account";

    /// <summary>Provisional anonymous read-only endpoint for sanitized custom module client slices.</summary>
    public const string CustomModulesClientSlice = CustomModuleRoutes.ClientSlice;

    /// <summary>Provisional host/admin-only endpoint for atomic custom module hot-reload.</summary>
    public const string CustomModulesHostReload = CustomModuleRoutes.HostReload;

    /// <summary>Provisional admin-only base route for the activity log viewer.</summary>
    public const string ActivityLogAdminBase = ActivityLogAdminRoutes.Base;

    /// <summary>Provisional admin-only route for querying activity log entries.</summary>
    public const string ActivityLogAdminQuery = ActivityLogAdminRoutes.Query;

    /// <summary>Provisional admin-only route for reading and updating activity log settings.</summary>
    public const string ActivityLogAdminSettings = ActivityLogAdminRoutes.Settings;

    /// <summary>Provisional admin-only route for previewing archived activity log cleanup.</summary>
    public const string ActivityLogAdminArchivePreview = ActivityLogAdminRoutes.ArchivePreview;

    /// <summary>Provisional admin-only route for executing confirmation-gated archived activity log cleanup.</summary>
    public const string ActivityLogAdminArchiveCleanup = ActivityLogAdminRoutes.ArchiveCleanup;

    /// <summary>Provisional authenticated read-only route for live Blood Castle / Devil Square snapshots.</summary>
    public const string LiveEventView = "/api/live-events/view";

    /// <summary>Provisional admin-only route for reading and toggling Castle Siege skills on ordinary maps.</summary>
    public const string HostCastleSiegeSkills = "/api/admin/host/castle-siege-skills";

    /// <summary>Provisional admin-only route for reading and saving party voice STUN/enabled settings.</summary>
    public const string HostPartyVoiceSettings = "/api/admin/host/party-voice";

    /// <summary>Provisional admin-only route for reading and updating bots' personal store settings.</summary>
    public const string HostBotStoreSettings = "/api/admin/host/bot-store";

    /// <summary>Provisional admin-only route evaluating the deduplicated startup-only restart banner.</summary>
    public const string HostRestartBanner = "/api/admin/host/restart-banner";

    /// <summary>Provisional admin-only route for reading and updating the setup wizard checklist.</summary>
    public const string HostSetupWizard = "/api/admin/host/setup-wizard";

    /// <summary>Provisional admin-only route for validating setup wizard fields without saving.</summary>
    public const string HostSetupWizardValidate = "/api/admin/host/setup-wizard/validate";

    /// <summary>Provisional owner-only no-store route returning read-only live status for account watch.</summary>
    public const string AccountWatchStatus = "/api/account-watch/status";

    /// <summary>Provisional owner-only no-store route executing quick actions for account watch.</summary>
    public const string AccountWatchAction = "/api/account-watch/action";

    /// <summary>Provisional admin-only route inspecting character slot repair plans and uniqueness readiness.</summary>
    public const string HostCharacterSlots = "/api/admin/host/character-slots";

    /// <summary>Provisional admin-only route applying a live-reloadable setting fail-closed.</summary>
    public const string HostApplyLive = "/api/admin/host/apply-live";

    /// <summary>Provisional admin-only route triggering a planned restart countdown notice, save, log, and disconnect.</summary>
    public const string HostPlannedRestart = "/api/admin/host/planned-restart";

    /// <summary>Provisional admin-only route cancelling an active planned restart countdown.</summary>
    public const string HostPlannedRestartCancel = "/api/admin/host/planned-restart/cancel";

    /// <summary>Provisional admin-only route executing bounded Hub host-account link polling.</summary>
    public const string HostSetupWizardHubPoll = "/api/admin/host/setup-wizard/hub-poll";

    /// <summary>Provisional admin-only route running a bounded reachability check for the chosen public address.</summary>
    public const string HostSetupWizardProbe = "/api/admin/host/setup-wizard/probe";

    /// <summary>Provisional admin-only route sending a bounded SMTP test email without blocking or ending setup.</summary>
    public const string HostSetupWizardTestMail = "/api/admin/host/setup-wizard/test-mail";
}
