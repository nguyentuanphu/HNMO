// <copyright file="PaymentsOverview.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The players' top-ups in one place (#506 Phase 2, i047): totals of the last 30 days, the ones waiting for the money,
/// and the credited ones per day and method, in the host's timezone. Today the only way players pay money is the bank
/// transfer with VietQR (Bank top-ups); its list keeps the newest finished top-ups (see <see cref="BankTopUpPendingStore"/>).
/// </summary>
public partial class PaymentsOverview
{
    [Inject]
    private ILogger<PaymentsOverview> Logger { get; set; } = null!;

    /// <summary>The most top-ups in the "latest" table.</summary>
    internal const int LatestShown = 50;

    private PaymentsSummary _summary = PaymentsSummary.Empty;
    private IReadOnlyList<BankTopUpPending> _latest = [];
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
    private string _zoneLabel = "UTC";
    private string? _error;

    /// <summary>Gets or sets where the top-ups are read from; <c>null</c> for the host's state file.</summary>
    [Parameter]
    public BankTopUpPendingStore? Store { get; set; }

    private static string Title => L("Payments overview", "Tổng quan thanh toán");

    private static string HelpText => L(
        "Every top-up of the players in one list: what was credited in the last 30 days, what is waiting for the money, and the credited top-ups per day and method. Days follow the timezone of the host settings. This page only shows; confirm or reject a transfer on Bank top-ups. Today players pay by bank transfer with VietQR only.",
        "Mọi lần nạp của người chơi trong một danh sách: số đã cộng trong 30 ngày qua, số đang chờ tiền về, và các lần nạp đã cộng theo ngày và phương thức. Ngày tính theo múi giờ trong cài đặt máy chủ. Trang này chỉ để xem; xác nhận hoặc từ chối chuyển khoản ở Nạp qua ngân hàng. Hiện người chơi chỉ trả bằng chuyển khoản ngân hàng VietQR.");

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        string? zoneId = null;
        try
        {
            zoneId = (this.Services.GetService(typeof(IHostSettingsService)) as IHostSettingsService)?.Load().TimeZoneId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Unreadable settings: the computer's own timezone.
        }

        this._zone = HostSettings.ResolveTimeZone(zoneId);
        this._zoneLabel = HostClock.OffsetLabel(this._zone.GetUtcOffset(DateTime.UtcNow));

        try
        {
            var all = (this.Store ?? BankTopUpPendingStore.Open()).All();
            this._summary = PaymentsSummary.From(all, this._zone, DateTime.UtcNow);
            this._latest = all.Take(LatestShown).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            this._error = AdminHostError.ForHost(
                ex,
                this.Logger,
                "Failed to read top-up list",
                "The list of top-ups could not be read. Check the server logs and try again.",
                "Không đọc được danh sách nạp. Vui lòng kiểm tra nhật ký server và thử lại.");
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string Vnd(long amount) => amount.ToString("N0", CultureInfo.CurrentCulture) + " VND";

    private static string MethodName(string method) => method switch
    {
        PaymentsSummary.BankMethod => L("Bank transfer (VietQR)", "Chuyển khoản (VietQR)"),
        _ => method,
    };

    private static string StatusName(BankTopUpPendingStatus status) => status switch
    {
        BankTopUpPendingStatus.Credited => L("Credited", "Đã cộng"),
        BankTopUpPendingStatus.Rejected => L("Rejected", "Từ chối"),
        _ => L("Waiting", "Đang chờ"),
    };
}
