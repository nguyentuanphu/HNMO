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
    private readonly HashSet<Guid> _pickedItems = [];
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
        "loose" => L("In no storage (on the ground or left over)", "Không nằm trong kho nào (trên mặt đất hoặc còn sót lại)"),
        _ => L("Market, escrow or another vault page", "Chợ, ký gửi hoặc trang rương khác"),
    };

    private static string MarkLabel(MaintenanceDuplicateItemOccurrence item) => item switch
    {
        { IsSuspicious: true, IsOwnerBanned: true } => L("Copy (account banned or deleted)", "Bản sao (tài khoản bị khóa hoặc đã xóa)"),
        { IsSuspicious: true } => L("Copy", "Bản sao"),
        { IsInAccount: true, IsOwnerBanned: true } => L("Account banned or deleted", "Tài khoản bị khóa hoặc đã xóa"),
        { IsInAccount: true } => L("Stays", "Giữ lại"),
        _ => L("Can't be removed here", "Không thể xóa tại đây"),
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

    private void AskPurgeInactive()
    {
        // The question names these accounts, so later changes of the fields or the list don't count.
        var (days, emptyOnly) = (this._minInactiveDays, this._emptyOnly);
        var logins = this._inactiveCandidates.Select(a => a.LoginName).ToList();
        var retention = AccountDeletionStore.GetRetentionDays();
        this.Ask(
            "inactive",
            L($"Delete these {logins.Count} account(s)? They can be restored on the accounts page for {retention} days.", $"Xóa {logins.Count} tài khoản này? Có thể khôi phục ở trang tài khoản trong {retention} ngày."),
            async () =>
            {
                var removed = await this.Operations.PurgeInactiveAccountsAsync(days, emptyOnly, logins, default).ConfigureAwait(true);
                this._inactiveCandidates = await this.Operations.PreviewInactiveAccountsAsync(days, emptyOnly, default).ConfigureAwait(true);
                this.ToastService.ShowSuccess(L($"Deleted {removed} inactive account(s).", $"Đã xóa {removed} tài khoản không hoạt động."));
            });
    }

    private Task PreviewDuplicatesAsync() => this.RunAsync(async () =>
    {
        this._duplicateItems = [];
        this._pickedItems.Clear();
        this._duplicateItems = await this.Operations.PreviewDuplicateItemsAsync((await this.ReadDuplicateSettingsAsync().ConfigureAwait(true)).FileName, default).ConfigureAwait(true);
        this._dupePreviewed = true;
    });

    private void Pick(Guid itemId, bool picked)
    {
        if (picked)
        {
            this._pickedItems.Add(itemId);
        }
        else
        {
            this._pickedItems.Remove(itemId);
        }

        this._pending = null;
    }

    private void AskRemovePicked()
    {
        var ids = this._pickedItems.ToList();
        if (this._duplicateItems.GroupBy(i => i.Serial).Any(copies => copies.Any(i => ids.Contains(i.ItemId)) && !copies.Any(i => i.CanStay && !ids.Contains(i.ItemId))))
        {
            this.ToastService.ShowWarning(L("One copy of each item must stay with a player who isn't permanently banned or deleted. Untick one of them.", "Mỗi món phải giữ lại một bản ở người chơi không bị khóa vĩnh viễn hoặc xóa. Hãy bỏ chọn một bản."));
            return;
        }

        this.Ask(
            "dupe",
            L($"Remove the {ids.Count} ticked item(s)? A player who got a copy in good faith loses it.", $"Xóa {ids.Count} món đã chọn? Người chơi nhận bản sao mà không biết cũng sẽ mất món đó."),
            () => this.RemoveDuplicatesAsync(ids));
    }

    private void AskRemoveAllDuplicates()
    {
        var ids = this._duplicateItems.Where(i => i.IsSuspicious).Select(i => i.ItemId).ToList();
        this.Ask(
            "dupe",
            L($"Remove all {ids.Count} items marked as copies? Of each item the oldest copy of a player who isn't permanently banned or deleted stays. A player who got a copy in good faith loses it.", $"Xóa tất cả {ids.Count} món được đánh dấu là bản sao? Mỗi món giữ lại bản cũ nhất của người chơi không bị khóa vĩnh viễn hoặc xóa. Người chơi nhận bản sao mà không biết cũng sẽ mất món đó."),
            () => this.RemoveDuplicatesAsync(ids));
    }

    private async Task RemoveDuplicatesAsync(IReadOnlyCollection<Guid> itemIds)
    {
        var settings = await this.ReadDuplicateSettingsAsync().ConfigureAwait(true);
        var (removed, errors) = await this.Operations.RemoveDuplicateItemsAsync(itemIds, settings.FileName, default).ConfigureAwait(true);
        DuplicateItemsPlugIn.Refresh(settings.FileName, settings.FreezeDuplicates);
        this._pickedItems.Clear();
        this._duplicateItems = await this.Operations.PreviewDuplicateItemsAsync(settings.FileName, default).ConfigureAwait(true);
        if (errors.Count > 0)
        {
            this.Logger.LogError(new AggregateException(errors), "Errors occurred while duplicate items were removed.");
            this.ToastService.ShowError(L($"Removed {removed} of {itemIds.Count}. {errors.Count} error(s) occurred; the log has the details. The list shows what is left.", $"Đã xóa {removed} trên {itemIds.Count}. Có {errors.Count} lỗi; xem chi tiết trong nhật ký. Danh sách cho thấy những gì còn lại."));
        }
        else if (removed < itemIds.Count)
        {
            this.ToastService.ShowWarning(L($"Removed {removed} of {itemIds.Count}. The others were left alone, because a player who has one of the copies is online, or something has changed or could not be saved. Look at the list and try again when the players are offline.", $"Đã xóa {removed} trên {itemIds.Count}. Các món khác được giữ nguyên vì người chơi có một trong các bản đang online, hoặc có gì đó đã thay đổi hay không lưu được. Hãy xem lại danh sách và thử lại khi người chơi thoát game."));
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

    private void AskFixExp()
    {
        var ids = this._expIssues.Select(i => i.CharacterId).ToList();
        this.Ask(
            "exp",
            L($"Correct the experience of these {ids.Count} character(s)?", $"Sửa kinh nghiệm của {ids.Count} nhân vật này?"),
            async () =>
            {
                var fixedCount = await this.Operations.FixExperienceIssuesAsync(ids, default).ConfigureAwait(true);
                this._expIssues = await this.Operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(true);
                this.ToastService.ShowSuccess(L($"Fixed experience on {fixedCount} character(s).", $"Đã sửa kinh nghiệm cho {fixedCount} nhân vật."));
            });
    }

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

        // A question about an older list must not be answered any more.
        this._pending = null;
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
