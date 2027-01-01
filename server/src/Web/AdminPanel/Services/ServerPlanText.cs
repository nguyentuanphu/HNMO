// <copyright file="ServerPlanText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// The words the admin panel uses for the host's player limit (owner decision 6 Dec 2026): it is the "Server plan" /
/// "Gói máy chủ", and a host without a plan file is on the Community plan, never "without a licence". The plan file, its
/// messages in the log and every internal name keep the old licence names.
/// </summary>
public static partial class ServerPlanText
{
    /// <summary>A short outage isn't worth a notice.</summary>
    private static readonly TimeSpan UnconfirmedNoticeAfter = TimeSpan.FromHours(1);

    /// <summary>The page's address (the old address <c>licence</c> still opens it).</summary>
    public const string Route = "server-plan";

    /// <summary>Gets the page's name.</summary>
    /// <param name="vi">Whether in Vietnamese.</param>
    /// <returns>"Server plan" or "Gói máy chủ".</returns>
    public static string Name(bool vi) => vi ? "Gói server" : "Server plan";

    /// <summary>Gets the effective Community plan concurrent player limit allowed by <paramref name="rules"/>.</summary>
    /// <param name="rules">Active host rules, or <see langword="null"/> when no restrictions apply.</param>
    /// <param name="fallback">Default limit when the host rules impose no lower cap.</param>
    /// <returns>Effective player cap.</returns>
    public static int CommunityPlayerLimit(HostFeatureRules? rules, int fallback = LicensedPlayerLimit.DefaultMaximum, bool hasEntitlement = false)
    {
        if (hasEntitlement || rules is null)
        {
            return fallback;
        }

        var effective = rules.PlayerLimit is { } cap ? Math.Min(fallback, cap) : fallback;
        if (rules.PlayerLimit is { } explicitCap && explicitCap < LicensedPlayerLimit.DefaultMaximum)
        {
            return effective;
        }

        return rules.ReferralPlayerCap is { } referralCap ? Math.Max(effective, referralCap) : effective;
    }

    /// <summary>Gets whether any host function is currently closed by <paramref name="rules"/>.</summary>
    /// <param name="rules">Active host rules, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when at least one function is disallowed.</returns>
    public static bool HasClosedFunctions(HostFeatureRules? rules)
        => rules is not null && HostFeatureRules.All.Any(f => !rules.IsAllowed(f.Key));

    /// <summary>Gets the notice cutoff timestamp (UTC) when <paramref name="rules"/> is in its 14-day update notice period.</summary>
    /// <param name="rules">Active host rules, or <see langword="null"/>.</param>
    /// <returns>Notice cutoff UTC timestamp, or <see langword="null"/>.</returns>
    public static DateTimeOffset? NoticeEndsUtc(HostFeatureRules? rules)
        => rules is { IsNoticeTime: true } ? (rules.NoticeEndsUtc ?? DeveloperHub.HostRulesNoticeEndsUtc()) : null;

    /// <summary>Formats a notice cutoff timestamp in the host's local date format for EN or VI.</summary>
    /// <param name="noticeEndsUtc">Cutoff UTC timestamp.</param>
    /// <param name="vi">Whether Vietnamese formatting is requested.</param>
    /// <returns>Formatted local date string.</returns>
    public static string NoticeDateText(DateTimeOffset noticeEndsUtc, bool vi)
        => noticeEndsUtc.ToLocalTime().ToString(vi ? "dd/MM/yyyy" : "d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Formats the Community plan summary line shown on the Start page (<see cref="HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel"/>).</summary>
    /// <param name="rules">Active host rules (<see cref="HostFeatureSource.Current"/>).</param>
    /// <param name="vi">Whether Vietnamese copy is requested.</param>
    /// <returns>Localized Community plan summary sentence.</returns>
    public static string CommunityOverviewSummary(HostFeatureRules? rules, bool vi)
    {
        var cap = CommunityPlayerLimit(rules);
        var closed = HasClosedFunctions(rules);
        if (rules is null || (rules.IsLinked && !closed && rules.PlayerLimit is null))
        {
            return vi
                ? $"Gói hiện tại: Cộng đồng (tối đa {cap} người chơi cùng lúc)."
                : $"Current plan: Community (up to {cap} players at once).";
        }

        if (rules.IsNoticeTime)
        {
            var offlineCap = HostFeatureRules.DefaultOfflinePlayerLimit;
            var offlineBots = HostFeatureRules.DefaultOfflineBotLimit;
            if (NoticeEndsUtc(rules) is { } cutoff)
            {
                var date = NoticeDateText(cutoff, vi);
                return vi
                    ? $"Gói hiện tại: Cộng đồng (tối đa {cap} người chơi cùng lúc đến ngày {date}, sau đó còn {offlineCap} người chơi, 1 season, {offlineBots} bot và một số chức năng sẽ khoá nếu chưa có tài khoản Google)."
                    : $"Current plan: Community (up to {cap} players at once until {date}, then {offlineCap} players, 1 season, {offlineBots} bots, and some functions close without a Google account).";
            }

            return vi
                ? $"Gói hiện tại: Cộng đồng (tối đa {cap} người chơi cùng lúc trong {HostFeatureRules.NoticeDays} ngày sau khi cập nhật, sau đó còn {offlineCap} người chơi, 1 season, {offlineBots} bot và một số chức năng sẽ khoá nếu chưa có tài khoản Google)."
                : $"Current plan: Community (up to {cap} players at once during the {HostFeatureRules.NoticeDays}-day update notice, then {offlineCap} players, 1 season, {offlineBots} bots, and some functions close without a Google account).";
        }

        if (!rules.IsLinked)
        {
            var bots = rules.IsAllowed(HostFeatureKeys.Bots) ? rules.BotLimit : 0;
            var botsTextEn = bots is { } bEn ? $"{bEn} bots" : "unlimited bots";
            var botsTextVi = bots is { } bVi ? $"{bVi} bot" : "không giới hạn bot";
            var closedEn = closed ? ", and some functions stay closed" : string.Empty;
            var closedVi = closed ? ", và một số chức năng bị khoá" : string.Empty;
            return vi
                ? $"Gói hiện tại: Cộng đồng — chưa có tài khoản Google: tối đa {cap} người chơi cùng lúc, 1 season, {botsTextVi}{closedVi}."
                : $"Current plan: Community — without a Google account: up to {cap} players at once, 1 season, {botsTextEn}{closedEn}.";
        }

        return vi
            ? $"Gói hiện tại: Cộng đồng (tối đa {cap} người chơi cùng lúc{(closed ? "; một số chức năng bị khoá" : string.Empty)})."
            : $"Current plan: Community (up to {cap} players at once{(closed ? "; some functions stay closed" : string.Empty)}).";
    }

    /// <summary>Formats the Community plan player-limit bullet shown on the Server plan page.</summary>
    /// <param name="rules">Active host rules (<see cref="HostFeatureSource.Current"/>).</param>
    /// <param name="vi">Whether Vietnamese copy is requested.</param>
    /// <returns>Localized bullet text.</returns>
    public static string CommunityPlayerLimitLine(HostFeatureRules? rules, bool vi)
    {
        var cap = CommunityPlayerLimit(rules);
        if (rules is { IsNoticeTime: true })
        {
            var offlineCap = HostFeatureRules.DefaultOfflinePlayerLimit;
            if (NoticeEndsUtc(rules) is { } cutoff)
            {
                var date = NoticeDateText(cutoff, vi);
                return vi
                    ? $"Tối đa {cap} người chơi cùng lúc đến ngày {date} (sau đó còn {offlineCap} nếu chưa có tài khoản Google)"
                    : $"Up to {cap} players at once until {date} (then {offlineCap} without a Google account)";
            }

            return vi
                ? $"Tối đa {cap} người chơi cùng lúc trong {HostFeatureRules.NoticeDays} ngày (sau đó còn {offlineCap} nếu chưa có tài khoản Google)"
                : $"Up to {cap} players at once for {HostFeatureRules.NoticeDays} days (then {offlineCap} without a Google account)";
        }

        if (rules is { IsLinked: false })
        {
            return vi
                ? $"Tối đa {cap} người chơi cùng lúc (tối đa {LicensedPlayerLimit.DefaultMaximum} khi đăng nhập Google)"
                : $"Up to {cap} players at once (up to {LicensedPlayerLimit.DefaultMaximum} with a Google account)";
        }

        return vi
            ? $"Tối đa {cap} người chơi cùng lúc"
            : $"Up to {cap} players at once";
    }

    /// <summary>Formats the Community plan bot-limit bullet for unlinked or bot-capped hosts; returns <see langword="null"/> when uncapped.</summary>
    /// <param name="rules">Active host rules (<see cref="HostFeatureSource.Current"/>).</param>
    /// <param name="vi">Whether Vietnamese copy is requested.</param>
    /// <returns>Localized bullet text, or <see langword="null"/>.</returns>
    public static string? CommunityBotLimitLine(HostFeatureRules? rules, bool vi)
    {
        if (rules is null)
        {
            return null;
        }

        var bots = rules.IsAllowed(HostFeatureKeys.Bots) ? rules.BotLimit : 0;
        if (rules.IsNoticeTime && bots is null)
        {
            var offlineBots = HostFeatureRules.DefaultOfflineBotLimit;
            if (NoticeEndsUtc(rules) is { } cutoff)
            {
                var date = NoticeDateText(cutoff, vi);
                return vi
                    ? $"Bot: không giới hạn đến ngày {date} (sau đó tối đa {offlineBots} mỗi season nếu chưa có tài khoản Google)"
                    : $"Bots: no limit until {date} (then up to {offlineBots} per season without a Google account)";
            }

            return vi
                ? $"Bot: không giới hạn trong {HostFeatureRules.NoticeDays} ngày (sau đó tối đa {offlineBots} mỗi season nếu chưa có tài khoản Google)"
                : $"Bots: no limit for {HostFeatureRules.NoticeDays} days (then up to {offlineBots} per season without a Google account)";
        }

        if (bots is { } cap)
        {
            return vi
                ? $"Tối đa {cap} bot mỗi season"
                : $"Up to {cap} bots per season";
        }

        return null;
    }

    /// <summary>Formats the feature-availability bullet shown on the Server plan page.</summary>
    /// <param name="rules">Active host rules (<see cref="HostFeatureSource.Current"/>).</param>
    /// <param name="vi">Whether Vietnamese copy is requested.</param>
    /// <returns>Localized bullet text.</returns>
    public static string FeaturesLimitLine(HostFeatureRules? rules, bool vi)
    {
        if (rules is { IsNoticeTime: true })
        {
            if (NoticeEndsUtc(rules) is { } cutoff)
            {
                var date = NoticeDateText(cutoff, vi);
                return vi
                    ? $"Bao gồm mọi tính năng đến ngày {date} (một số chức năng sẽ khoá nếu chưa có tài khoản Google)"
                    : $"All features included until {date} (some close without a Google account after that)";
            }

            return vi
                ? $"Bao gồm mọi tính năng trong {HostFeatureRules.NoticeDays} ngày (một số chức năng sẽ khoá nếu chưa có tài khoản Google)"
                : $"All features included for {HostFeatureRules.NoticeDays} days (some close without a Google account after that)";
        }

        if (!HasClosedFunctions(rules))
        {
            return vi ? "Bao gồm mọi tính năng" : "All features included";
        }

        return rules is { IsLinked: false }
            ? (vi
                ? "Một số chức năng bị khoá khi chưa có tài khoản Google (đăng nhập Google để mở tất cả)"
                : "Some functions stay closed without a Google account (sign in with Google to open everything)")
            : (vi
                ? "Một số chức năng đang tắt cho server này"
                : "Some functions are switched off for this server");
    }

    /// <summary>Formats the Community status alert inside the Server plan details card.</summary>
    /// <param name="license">Resolved local license status.</param>
    /// <param name="rules">Active host rules (<see cref="HostFeatureSource.Current"/>).</param>
    /// <param name="vi">Whether Vietnamese copy is requested.</param>
    /// <returns>Localized alert line.</returns>
    public static string LicenseStatusCommunityLine(LicenseStatusInfo license, HostFeatureRules? rules, bool vi)
    {
        var cap = CommunityPlayerLimit(rules, license.MaximumPlayers, hasEntitlement: license.IsValid);
        if (rules is { IsNoticeTime: true })
        {
            var offlineCap = HostFeatureRules.DefaultOfflinePlayerLimit;
            if (NoticeEndsUtc(rules) is { } cutoff)
            {
                var date = NoticeDateText(cutoff, vi);
                return vi
                    ? $"Gói hiện tại: Cộng đồng: tối đa {cap} người chơi cùng lúc đến ngày {date} (sau đó còn {offlineCap} nếu chưa có tài khoản Google)."
                    : $"Current plan: Community: up to {cap} players at once until {date} (then {offlineCap} without a Google account).";
            }
        }

        return vi
            ? $"Gói hiện tại: Cộng đồng: tối đa {cap} người chơi cùng lúc."
            : $"Current plan: Community: up to {cap} players at once.";
    }

    /// <summary>
    /// Why a plan file that is there can't be used, in plan words (the status message is written for the log).
    /// </summary>
    /// <param name="status">The plan status; only meaningful when the file exists and is not valid.</param>
    /// <param name="freeLimitsNow">Whether to add that the Free plan's limits apply now (false for a file only checked).</param>
    /// <returns>The English and Vietnamese text.</returns>
    public static (string En, string Vi) Problem(LicenseStatusInfo status, bool freeLimitsNow = true)
    {
        var message = status.Message ?? string.Empty;
        var free = CommunityPlayerLimit(HostFeatureSource.Current());
        var tailEn = $" The Community plan's limits apply for now: up to {free} players at once.";
        var tailVi = $" Hiện áp dụng giới hạn của gói Cộng đồng: tối đa {free} người chơi cùng lúc.";
        (string En, string Vi) reason;
        if (EndedOn().Match(message) is { Success: true } ended
            && DateOnly.TryParseExact(ended.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            var text = day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            reason = ($"Your paid plan ended on {text}.", $"Gói trả phí đã kết thúc ngày {text}.");
        }
        else if (message.StartsWith("Licensed to", StringComparison.Ordinal))
        {
            reason = ("The plan file is genuine, but it doesn't raise the limits of this folder right now.", "Tệp gói hợp lệ nhưng hiện không nâng giới hạn của thư mục này.");
        }
        else if (message.Contains("restart", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("A plan file was found; restart HNMO to use it.", "Đã thấy tệp gói; khởi động lại HNMO để dùng.");
        }
        else if (message.Contains("another computer", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("The plan file is for another computer.", "Tệp gói này dành cho máy khác.");
        }
        else if (message.Contains("season", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("Your plan doesn't cover this season.", "Gói của bạn không gồm season này.");
        }
        else if (message.Contains("withdrew", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("The HNMO developer withdrew this plan.", "Nhà phát triển HNMO đã thu hồi gói này.");
        }
        else if (message.Contains("signature", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("The plan file isn't genuine (its signature doesn't match).", "Tệp gói không phải bản gốc (chữ ký không khớp).");
        }
        else if (message.Contains("no players", StringComparison.OrdinalIgnoreCase))
        {
            reason = ("The plan file allows no players.", "Tệp gói không cho người chơi nào.");
        }
        else
        {
            reason = ("The plan file can't be read.", "Không đọc được tệp gói.");
        }

        return freeLimitsNow ? (reason.En + tailEn, reason.Vi + tailVi) : reason;
    }

    /// <summary>
    /// Gets whether a valid server plan activates commercial feature add-ons or multi-folder
    /// entitlements even when the concurrent player cap remains at the base tier.
    /// </summary>
    /// <param name="status">The plan status.</param>
    /// <returns><c>true</c> if paid add-ons are active.</returns>
    public static bool HasActivePaidAddons(LicenseStatusInfo? status)
        => status is { IsValid: true } s
           && (s.FeatureAddonOnly || s.Features is { Count: > 0 } || s.Folders > 1);

    /// <summary>
    /// Formats a localized add-on summary line for the Server Plan page without forbidden wording.
    /// </summary>
    /// <param name="status">The valid plan status.</param>
    /// <param name="vi">Whether Vietnamese text is requested.</param>
    /// <returns>Localized summary text, or an empty string when no add-on entitlement is active.</returns>
    public static string AddonSummary(LicenseStatusInfo status, bool vi)
    {
        if (!HasActivePaidAddons(status))
        {
            return string.Empty;
        }

        var prefix = vi ? "Gói mở rộng thương mại: đang bật" : "Commercial add-ons: active";
        return status.Features is { Count: > 0 } features
            ? $"{prefix} ({string.Join(", ", features)})"
            : prefix;
    }

    /// <summary>
    /// Formats a plain EN/VI alert for concurrent-use, withdrawn-extras, legacy-rejected, or machine-mismatch
    /// states reported by the paid-only heartbeat (<c>/api/licence-heartbeat</c>). Returns <see langword="null"/>
    /// when no notice applies. Never mentions bans or stops because nothing is auto-banned.
    /// </summary>
    /// <param name="hub">Current persisted Hub state.</param>
    /// <returns>Tuple of localized EN/VI text and Bootstrap alert CSS class, or <see langword="null"/>.</returns>
    public static (string En, string Vi, string AlertClass)? HeartbeatAlert(DeveloperHubState? hub)
    {
        if (ProgramFilesAlert() is { } files)
        {
            return files;
        }

        if (HeldFileNotice(DateTime.UtcNow) is { } heldFile)
        {
            return heldFile;
        }

        if (IsComputerToConfirm(hub))
        {
            return ConfirmComputerNotice(DateTime.UtcNow);
        }

        var free = CommunityPlayerLimit(HostFeatureSource.Current());
        if (LicensedPlayerLimit.IsWaitingForConfirmation)
        {
            return (
                $"This server plan could not be confirmed online for {DeveloperHub.HubOfflineGraceDays} days. Nothing has been stopped; your server continues with the Community plan's {free}-player limit and all features. The plan comes back by itself once this computer is online again.",
                $"Đã {DeveloperHub.HubOfflineGraceDays} ngày chưa xác nhận được gói server này qua mạng. Không có gì bị dừng; server vẫn chạy ở giới hạn {free} người chơi của gói Cộng đồng với đầy đủ tính năng. Gói sẽ tự trở lại khi máy này có mạng.",
                "alert-warning");
        }

        if (UnconfirmedNotice(DateTime.UtcNow) is { } unconfirmed)
        {
            return unconfirmed;
        }

        // A notice belongs to the plan it was sent for, not to a later one or to a server without a plan.
        if (hub is null
            || (hub.HeartbeatLicenceId is { } noticeFor && !string.Equals(noticeFor, DeveloperHub.LicenceIdOf(DeveloperHub.LicenceFile)?.Trim(), StringComparison.Ordinal)))
        {
            return null;
        }

        var status = hub.HeartbeatStatus;
        if (string.IsNullOrWhiteSpace(status) || string.Equals(status, "active", StringComparison.Ordinal))
        {
            if (!hub.HeartbeatConcurrentFlag)
            {
                return null;
            }

            var enConcurrent = !string.IsNullOrWhiteSpace(hub.HeartbeatNoticeEn)
                ? hub.HeartbeatNoticeEn
                : "This server plan appears to be running in more than one place at the same time. Nothing has been stopped; please stop extra copies or buy a Second-computer add-on.";
            var viConcurrent = !string.IsNullOrWhiteSpace(hub.HeartbeatNoticeVi)
                ? hub.HeartbeatNoticeVi
                : "Gói server này có vẻ đang chạy ở nhiều nơi cùng lúc. Không có gì bị dừng; vui lòng tắt bản dư hoặc mua thêm gói Máy thứ hai.";
            return (enConcurrent, viConcurrent, "alert-warning");
        }

        var (fallbackEn, fallbackVi) = status switch
        {
            "concurrent-flagged" => (
                "This server plan appears to be running in more than one place at the same time. Nothing has been stopped; please stop extra copies or buy a Second-computer add-on.",
                "Gói server này có vẻ đang chạy ở nhiều nơi cùng lúc. Không có gì bị dừng; vui lòng tắt bản dư hoặc mua thêm gói Máy thứ hai."),
            "withdrawn-extras" => (
                $"Paid extras on this server plan have been withdrawn. Your server continues running with the Community plan's {free}-player limit and all features.",
                $"Các quyền lợi trả phí của gói server này đã bị thu hồi. Server vẫn chạy bình thường ở giới hạn {free} người chơi của gói Cộng đồng với đầy đủ tính năng."),
            "legacy-rejected" => (
                "This server plan can no longer use the old computer-name id. Switch to this computer's real id or contact support to move it.",
                "Gói server này không còn dùng được với mã tên máy cũ. Hãy chuyển sang mã máy thực tế hoặc liên hệ hỗ trợ để di chuyển."),
            "machine-mismatch" => (
                $"This server plan is bound to another computer. Nothing has been stopped; your server continues with the Community plan's {free}-player limit and all features.",
                $"Gói server này gắn với một máy tính khác. Không có gì bị dừng; server vẫn chạy ở giới hạn {free} người chơi của gói Cộng đồng với đầy đủ tính năng."),
            _ => (string.Empty, string.Empty),
        };

        if (fallbackEn.Length == 0)
        {
            return null;
        }

        var en = !string.IsNullOrWhiteSpace(hub.HeartbeatNoticeEn) ? hub.HeartbeatNoticeEn : fallbackEn;
        var vi = !string.IsNullOrWhiteSpace(hub.HeartbeatNoticeVi) ? hub.HeartbeatNoticeVi : fallbackVi;
        return (en, vi, "alert-warning");
    }

    /// <summary>
    /// What the host has to know about the program files: they were changed, or the security library is gone. Nothing is stopped.
    /// </summary>
    /// <returns>The text and the alert's CSS class; <c>null</c> when the files are in order.</returns>
    public static (string En, string Vi, string AlertClass)? ProgramFilesAlert()
    {
        var free = CommunityPlayerLimit(HostFeatureSource.Current());
        var hasPlan = DeveloperHub.LicenceFile is { Length: > 0 };
        var backEn = hasPlan ? " The plan then comes back by itself." : string.Empty;
        var backVi = hasPlan ? " Sau đó gói tự trở lại." : string.Empty;
        return LicensedPlayerLimit.Reason switch
        {
            EntitlementReason.LibraryMissing => (
                $"HNMO's security library is missing or can't be loaded; a virus scanner may have removed it. The server goes on with up to {free} players at once and all features. Allow HNMO in the virus scanner, then install the same version again into this folder; your save stays.{backEn}",
                $"Thư viện bảo mật của HNMO bị thiếu hoặc không nạp được; có thể phần mềm diệt virus đã xóa nó. Server vẫn chạy với tối đa {free} người chơi cùng lúc và đầy đủ tính năng. Hãy cho phép HNMO trong phần mềm diệt virus, rồi cài lại đúng phiên bản này vào thư mục này; dữ liệu của bạn vẫn giữ nguyên.{backVi}",
                "alert-warning"),
            EntitlementReason.PackageChanged => (
                $"Some of HNMO's program files were changed or are missing. The server goes on with up to {free} players at once and all features. Install the same version again into this folder; your save stays.{backEn}",
                $"Một số tệp chương trình của HNMO đã bị thay đổi hoặc bị thiếu. Server vẫn chạy với tối đa {free} người chơi cùng lúc và đầy đủ tính năng. Hãy cài lại đúng phiên bản này vào thư mục này; dữ liệu của bạn vẫn giữ nguyên.{backVi}",
                "alert-warning"),
            _ => null,
        };
    }

    /// <summary>
    /// Gets whether the host has to confirm this computer on the hub, because the system was reinstalled or its id or key is new:
    /// the hub said so, or the plan is used here since a reinstall and the hub hasn't confirmed this computer (it may not have answered).
    /// The notice then has the button which opens the hub (<see cref="ConfirmComputerUrl"/>).
    /// </summary>
    /// <param name="hub">Current persisted Hub state.</param>
    /// <returns><c>true</c>, if so.</returns>
    public static bool IsComputerToConfirm(DeveloperHubState? hub)
        => (hub is { HeartbeatStatus: DeveloperHub.ConfirmComputerStatus }
                && string.Equals(hub.HeartbeatLicenceId, DeveloperHub.LicenceIdOf(DeveloperHub.LicenceFile)?.Trim(), StringComparison.Ordinal))
            || ((LicensedPlayerLimit.HasVerifiedEntitlement || LicensedPlayerLimit.IsWaitingForConfirmation)
                && DeveloperHub.ComputerToConfirmSince(DeveloperHub.LicenceFile, DateTime.UtcNow) is not null);

    /// <summary>Gets the hub page on which the host confirms this computer; empty when the hub is switched off.</summary>
    public static string ConfirmComputerUrl => DeveloperHubAddress.ConfirmComputer;

    private static (string En, string Vi, string AlertClass) ConfirmComputerNotice(DateTime nowUtc)
    {
        var free = CommunityPlayerLimit(HostFeatureSource.Current());
        const string WhyEn = "This server plan is for another computer, or for this one from before a reinstall.";
        const string WhyVi = "Gói server này dành cho máy khác hoặc cho máy này trước khi cài lại.";
        var howEn = "Confirm this computer on the Hub: sign in with the Google account linked to the plan. You can do this yourself once in 90 days.";
        var howVi = "Hãy xác nhận máy này trên Hub: đăng nhập bằng tài khoản Google đã liên kết với gói. Bạn tự làm được một lần trong 90 ngày.";
        if (DeveloperHub.Url.Length == 0)
        {
            howEn = $"The connection to the Hub is switched off on this server. Switch it on (remove the setting {DeveloperHubAddress.EnvironmentVariableName}) and restart HNMO. {howEn}";
            howVi = $"Kết nối tới Hub đang tắt trên server này. Hãy bật lại (bỏ thiết lập {DeveloperHubAddress.EnvironmentVariableName}) và khởi động lại HNMO. {howVi}";
        }

        if (!LicensedPlayerLimit.HasVerifiedEntitlement)
        {
            return (
                $"{WhyEn} The server continues with the Community plan's {free}-player limit and all features. {howEn} The plan then comes back by itself.",
                $"{WhyVi} Server vẫn chạy ở giới hạn {free} người chơi của gói Cộng đồng với đầy đủ tính năng. {howVi} Sau đó gói tự trở lại.",
                "alert-warning");
        }

        var starts = new[] { DeveloperHub.ComputerToConfirmSince(DeveloperHub.LicenceFile, nowUtc), DeveloperHub.PlanUnconfirmedSince(DeveloperHub.LicenceFile, nowUtc) };
        var until = (starts.Min() ?? nowUtc).AddDays(DeveloperHub.HubOfflineGraceDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return (
            $"{WhyEn} The plan stays on until {until}. {howEn}",
            $"{WhyVi} Gói vẫn bật đến ngày {until}. {howVi}",
            "alert-warning");
    }

    /// <summary>The plan is on, but the server couldn't have it confirmed for a while (or lost the last confirmation).</summary>
    private static (string En, string Vi, string AlertClass)? HeldFileNotice(DateTime nowUtc)
    {
        if (LicensedPlayerLimit.LicenceHeldUntil(nowUtc) is { } until)
        {
            var hours = Math.Max(1, (int)Math.Ceiling((until - nowUtc).TotalHours));
            return (
                $"Another program (often a virus scanner or a backup) is holding the server plan's file, so HNMO can't read it. The plan stays on for up to {hours} more hours. Please close that program or allow the HNMO folder in it. HNMO tries again by itself.",
                $"Một chương trình khác (thường là phần mềm diệt virus hoặc sao lưu) đang giữ file gói server nên HNMO không đọc được. Gói vẫn bật thêm tối đa {hours} giờ. Vui lòng tắt chương trình đó hoặc cho phép thư mục HNMO trong đó. HNMO tự thử lại.",
                "alert-warning");
        }

        var free = CommunityPlayerLimit(HostFeatureSource.Current());
        return !LicensedPlayerLimit.IsLicenceFileHeld || LicensedPlayerLimit.HasVerifiedEntitlement
            ? null
            : (
                $"The server plan's file can't be read. Nothing has been stopped; your server continues with the Community plan's {free}-player limit and all features. Please close the program that holds the file, often a virus scanner or a backup. The plan comes back by itself once the file can be read.",
                $"Không đọc được file gói server. Không có gì bị dừng; server vẫn chạy ở giới hạn {free} người chơi của gói Cộng đồng với đầy đủ tính năng. Vui lòng tắt chương trình đang giữ file, thường là phần mềm diệt virus hoặc sao lưu. Gói tự trở lại khi đọc được file.",
                "alert-warning");
    }

    private static (string En, string Vi, string AlertClass)? UnconfirmedNotice(DateTime nowUtc)
    {
        if (!LicensedPlayerLimit.HasVerifiedEntitlement)
        {
            return null;
        }

        if (DeveloperHub.PlanUnconfirmedSince(DeveloperHub.LicenceFile, nowUtc) is { } since && nowUtc - since >= UnconfirmedNoticeAfter)
        {
            var free = CommunityPlayerLimit(HostFeatureSource.Current());
            var until = since.AddDays(DeveloperHub.HubOfflineGraceDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return (
                $"This server plan could not be confirmed online since {since:yyyy-MM-dd}. The plan stays on. If it can't be confirmed by {until}, the server continues with the Community plan's {free}-player limit until this computer is online again. Please check the internet connection and this computer's date and time.",
                $"Chưa xác nhận được gói server này qua mạng từ ngày {since:yyyy-MM-dd}. Gói vẫn đang bật. Nếu đến ngày {until} vẫn chưa xác nhận được, server chạy tiếp ở giới hạn {free} người chơi của gói Cộng đồng cho tới khi máy này có mạng lại. Vui lòng kiểm tra kết nối mạng và ngày giờ của máy này.",
                "alert-info");
        }

        return DeveloperHub.IsPlanRecordUnusable(DeveloperHub.LicenceFile)
            ? (
                "The last online confirmation of this server plan couldn't be read. The plan stays on and is confirmed again the next time this computer is online.",
                "Không đọc được lần xác nhận qua mạng gần nhất của gói server này. Gói vẫn đang bật và sẽ được xác nhận lại khi máy này có mạng.",
                "alert-info")
            : null;
    }

    [GeneratedRegex(@"expired on (\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex EndedOn();
}
