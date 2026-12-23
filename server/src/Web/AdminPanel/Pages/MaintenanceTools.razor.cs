// <copyright file="MaintenanceTools.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel page for audited maintenance operations with dry-run previews (ROADMAP 14.8).
/// </summary>
public partial class MaintenanceTools : ComponentBase
{
    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();
    private IReadOnlyList<MaintenanceAccountCandidate> _inactiveCandidates = [];
    private IReadOnlyList<MaintenanceDuplicateItemOccurrence> _duplicateItems = [];
    private IReadOnlyList<MaintenanceExperienceIssue> _expIssues = [];
    private int _minInactiveDays = 90;
    private bool _emptyOnly = true;
    private bool _inactivePreviewed;
    private bool _dupePreviewed;
    private bool _expPreviewed;
    private bool _isBusy;
    private PendingAction? _pending;

    [Inject]
    private MaintenanceToolsOperations Operations { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<MaintenanceTools> Logger { get; set; } = null!;

    private IControlBridgeClient Bridge => this.ServiceProvider.GetService<IControlBridgeClient>() ?? new ControlBridgeClient();

    private string OnlyThisSeason => L(
        "Only the characters and items of this season are checked and changed. Open the panel of another season for its characters.",
        "Chỉ kiểm tra và thay đổi nhân vật, vật phẩm của mùa này. Hãy mở trang quản trị của mùa khác để xử lý nhân vật của mùa đó.");

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string PlaceLabel(MaintenanceDuplicateItemOccurrence item) => item.Place switch
    {
        "inventory" => L($"Bag of {item.CharacterName}", $"Túi đồ của {item.CharacterName}"),
        "vault" => L("Vault", "Rương"),
        _ => L("Market, escrow or another vault page", "Chợ, ký gửi hoặc trang rương khác"),
    };

    private static string SydneyTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SydneyZone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveSydneyZone() => HNMO.Interfaces.HostSettings.CurrentTimeZone();

    private async Task PreviewInactiveAsync()
    {
        await this.RunAsync(async () =>
        {
            this._inactiveCandidates = [];
            this._inactiveCandidates = await this.Operations.PreviewInactiveAccountsAsync(this._minInactiveDays, this._emptyOnly, default).ConfigureAwait(true);
            this._inactivePreviewed = true;
        }).ConfigureAwait(true);
    }

    private void AskPurgeInactive() => this.Ask(
        "inactive",
        L($"Delete these {this._inactiveCandidates.Count} account(s)? They can be restored on the accounts page for 30 days.", $"Xóa {this._inactiveCandidates.Count} tài khoản này? Có thể khôi phục ở trang tài khoản trong 30 ngày."),
        async () =>
        {
            var removed = await this.Operations.PurgeInactiveAccountsAsync(this._minInactiveDays, this._emptyOnly, this._inactiveCandidates.Select(a => a.LoginName).ToList(), default).ConfigureAwait(true);
            this._inactiveCandidates = await this.Operations.PreviewInactiveAccountsAsync(this._minInactiveDays, this._emptyOnly, default).ConfigureAwait(true);
            this.ToastService.ShowSuccess(L($"Deleted {removed} inactive account(s).", $"Đã xóa {removed} tài khoản không hoạt động."));
        });

    private Task PreviewDuplicatesAsync() => this.RunAsync(async () =>
    {
        this._duplicateItems = [];
        this._duplicateItems = await this.Operations.PreviewDuplicateItemsAsync((await this.ReadDuplicateSettingsAsync().ConfigureAwait(true)).FileName, default).ConfigureAwait(true);
        this._dupePreviewed = true;
    });

    private void AskRemoveDuplicate(MaintenanceDuplicateItemOccurrence item) => this.Ask(
        "dupe",
        L($"Remove \"{item.ItemName} +{item.Level}\" of account {item.AccountLogin} ({PlaceLabel(item)})? The other copies stay.", $"Xóa \"{item.ItemName} +{item.Level}\" của tài khoản {item.AccountLogin} ({PlaceLabel(item)})? Các bản khác được giữ lại."),
        () => this.RemoveDuplicatesAsync([item.ItemId]));

    private void AskRemoveAllDuplicates()
    {
        var ids = this._duplicateItems.Where(i => i.IsSuspicious).Select(i => i.ItemId).ToList();
        this.Ask(
            "dupe",
            L($"Remove all {ids.Count} items marked as copies? Of each item the oldest copy stays. A player who got a copy in good faith loses it.", $"Xóa tất cả {ids.Count} món được đánh dấu là bản sao? Mỗi món giữ lại bản cũ nhất. Người chơi nhận bản sao mà không biết cũng sẽ mất món đó."),
            () => this.RemoveDuplicatesAsync(ids));
    }

    private async Task RemoveDuplicatesAsync(IReadOnlyCollection<Guid> itemIds)
    {
        var settings = await this.ReadDuplicateSettingsAsync().ConfigureAwait(true);
        var removed = await this.Operations.RemoveDuplicateItemsAsync(itemIds, settings.FileName, default).ConfigureAwait(true);
        DuplicateItemsPlugIn.Refresh(settings.FileName, settings.FreezeDuplicates);
        this._duplicateItems = await this.Operations.PreviewDuplicateItemsAsync(settings.FileName, default).ConfigureAwait(true);
        if (removed < itemIds.Count)
        {
            this.ToastService.ShowWarning(L($"Removed {removed} of {itemIds.Count}. The items of players who are online stay; try again when they are offline.", $"Đã xóa {removed} trên {itemIds.Count}. Đồ của người chơi đang online được giữ lại; hãy thử lại khi họ thoát game."));
        }
        else
        {
            this.ToastService.ShowSuccess(L($"Removed {removed} duplicate item(s).", $"Đã xóa {removed} vật phẩm trùng."));
        }
    }

    private async Task<DuplicateItemsConfiguration> ReadDuplicateSettingsAsync()
        => (await PlugInSettings.ReadStoredAsync<DuplicateItemsConfiguration>(this.PersistenceContextProvider, typeof(DuplicateItemsPlugIn), default).ConfigureAwait(true)).Settings ?? new DuplicateItemsConfiguration();

    private async Task PreviewExpAsync()
    {
        await this.RunAsync(async () =>
        {
            this._expIssues = [];
            this._expIssues = await this.Operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(true);
            this._expPreviewed = true;
        }).ConfigureAwait(true);
    }

    private void AskFixExp() => this.Ask(
        "exp",
        L($"Correct the experience of these {this._expIssues.Count} character(s)?", $"Sửa kinh nghiệm của {this._expIssues.Count} nhân vật này?"),
        async () =>
        {
            var fixedCount = await this.Operations.FixExperienceIssuesAsync(default).ConfigureAwait(true);
            this._expIssues = await this.Operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(true);
            this.ToastService.ShowSuccess(L($"Fixed experience on {fixedCount} character(s).", $"Đã sửa kinh nghiệm cho {fixedCount} nhân vật."));
        });

    private void Ask(string tool, string question, Func<Task> action) => this._pending = new PendingAction(tool, question, action);

    /// <summary>Makes a backup of all databases and only then does what the host has confirmed.</summary>
    private Task ConfirmAsync()
    {
        var pending = this._pending;
        this._pending = null;
        return pending is null ? Task.CompletedTask : this.RunAsync(async () =>
        {
            var backup = await this.Bridge.CreateBackupAsync().ConfigureAwait(true);
            if (backup is not { Ok: true, Value.DatabaseDump: true })
            {
                this.Logger.LogWarning("The maintenance tool changed nothing, because the backup failed (status {Status}).", backup.StatusCode);
                this.ToastService.ShowError(L(
                    "Nothing was changed, because no backup of the databases could be made. Check the page Server control and try again.",
                    "Chưa thay đổi gì vì không tạo được bản sao lưu cơ sở dữ liệu. Hãy kiểm tra trang Điều khiển máy chủ rồi thử lại."));
                return;
            }

            await pending.Action().ConfigureAwait(true);
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        this._isBusy = true;
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Maintenance operation failed.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private sealed record PendingAction(string Tool, string Question, Func<Task> Action);
}
