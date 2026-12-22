// <copyright file="ServerPlanText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Text.RegularExpressions;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>
/// The words the admin panel uses for the host's player limit (owner decision 6 Dec 2026): it is the "Server plan" /
/// "Gói máy chủ", and a host without a plan file is on the Community plan, never "without a licence". The plan file, its
/// messages in the log and every internal name keep the old licence names.
/// </summary>
public static partial class ServerPlanText
{
    /// <summary>The page's address (the old address <c>licence</c> still opens it).</summary>
    public const string Route = "server-plan";

    /// <summary>Gets the page's name.</summary>
    /// <param name="vi">Whether in Vietnamese.</param>
    /// <returns>"Server plan" or "Gói máy chủ".</returns>
    public static string Name(bool vi) => vi ? "Gói máy chủ" : "Server plan";

    /// <summary>
    /// Why a plan file that is there can't be used, in plan words (the status message is written for the log).
    /// </summary>
    /// <param name="status">The plan status; only meaningful when the file exists and is not valid.</param>
    /// <param name="freeLimitsNow">Whether to add that the Free plan's limits apply now (false for a file only checked).</param>
    /// <returns>The English and Vietnamese text.</returns>
    public static (string En, string Vi) Problem(LicenseStatusInfo status, bool freeLimitsNow = true)
    {
        var message = status.Message ?? string.Empty;
        var free = LicensedPlayerLimit.DefaultMaximum;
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
            reason = ("The HNMO developer ended this plan.", "Nhà phát triển HNMO đã dừng gói này.");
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

    [GeneratedRegex(@"expired on (\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex EndedOn();
}
