// <copyright file="ItemTrace.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Admin Panel page <c>/item-trace</c> (K4): searches item origins and movement timelines, and shows the result of
/// the daily missing-origin scan (with a button to run it now).
/// </summary>
public partial class ItemTrace : ComponentBase
{
    [Inject]
    private ILogger<ItemTrace> Logger { get; set; } = null!;

    private string _query = string.Empty;
    private string? _searchError;
    private List<TraceResult> _results = [];
    private bool _searching;
    private bool _scanning;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private string L(string en, string vi) => IsVi ? vi : en;

    private async Task SearchAsync()
    {
        this._searchError = null;
        this._results = [];
        var q = this._query.Trim();
        if (string.IsNullOrWhiteSpace(q))
        {
            this._searchError = this.L("Enter a serial UUID, character name, or account login.", "Nhập serial UUID, tên nhân vật hoặc tài khoản.");
            return;
        }

        this._searching = true;
        try
        {
            IReadOnlyList<Guid> serials = Guid.TryParse(q, out var exactSerial) && exactSerial != Guid.Empty
                ? [exactSerial]
                : await ItemTraceRegistry.SearchSerialsAsync(q).ConfigureAwait(true);

            var results = new List<TraceResult>();
            foreach (var serial in serials)
            {
                results.Add(new TraceResult(
                    serial,
                    await ItemTraceRegistry.GetOriginAsync(serial).ConfigureAwait(true),
                    await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(true)));
            }

            this._results = results;
            if (results.Count == 0)
            {
                this._searchError = this.L("No matching traced items found.", "Không tìm thấy lịch sử vật phẩm phù hợp.");
            }
        }
        catch (Exception ex)
        {
            this._searchError = AdminHostError.ForHost(
                ex,
                this.Logger,
                "Failed to read item trace",
                "The trace could not be read. Check the server logs and try again.",
                "Không đọc được dữ liệu truy vết. Vui lòng kiểm tra nhật ký server và thử lại.");
        }
        finally
        {
            this._searching = false;
        }
    }

    private async Task ScanNowAsync()
    {
        if (this._scanning || ItemTraceScan.IsRunning)
        {
            return;
        }

        this._scanning = true;
        try
        {
            await ItemTraceScan.RunAsync("Manual").ConfigureAwait(true);
        }
        finally
        {
            this._scanning = false;
        }
    }

    private sealed record TraceResult(Guid Serial, ItemOriginRecord? Origin, IReadOnlyList<ItemTraceEvent> Moves);
}
