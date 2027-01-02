// <copyright file="LiveView.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The settings of the live character view on the website, for the season of this panel.
/// </summary>
public partial class LiveView : ComponentBase
{
    private const string FeatureId = "ultimate-autoplay:live-view";
    private const int MaxVipLevel = 100;

    private LiveViewConfig _config = new();
    private LiveEventStreamConfiguration _eventStreamConfig = new();
    private EventLiveTelemetrySnapshot _eventTelemetry = EventSpectatorFanoutHub.Default.GetTelemetry();
    private PlugInSettingsEdit? _eventStreamEdit;
    private bool _isLicensed = true;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    [Inject]
    private ILogger<LiveView> Logger { get; set; } = null!;

    private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<(string Id, string Name, string Hint, Func<int> Get, Action<int> Set)> Parts =>
    [
        ("lv-stats", this.L("Values, bag and loot", "Chỉ số, túi đồ và đồ nhặt"), this.L("Level, experience, zen, the bag, the picked up items and the last 30 days.", "Cấp độ, kinh nghiệm, zen, túi đồ, đồ đã nhặt và 30 ngày gần nhất."), () => this._config.StatsLootVipTier, value => this._config.StatsLootVipTier = value),
        ("lv-map", this.L("Small map", "Bản đồ nhỏ"), this.L("The place of the character with the monsters and items around it.", "Vị trí nhân vật cùng quái và đồ rơi xung quanh."), () => this._config.MinimapVipTier, value => this._config.MinimapVipTier = value),
        ("lv-watch", this.L("Watch live", "Xem trực tiếp"), this.L("The game around the character as moving picture.", "Hình ảnh game đang chạy quanh nhân vật."), () => this._config.WatchLiveVipTier, value => this._config.WatchLiveVipTier = value),
        ("lv-control", this.L("Stop and return to town", "Dừng và về thành"), this.L("Only for characters which play or trade offline.", "Chỉ cho nhân vật đang treo máy hoặc bán hàng offline."), () => this._config.ControlsVipTier, value => this._config.ControlsVipTier = value),
        ("lv-push", this.L("Alerts on the phone", "Thông báo về điện thoại"), this.L("For example when the character dies or the bag is full.", "Ví dụ khi nhân vật chết hoặc túi đồ đầy."), () => this._config.PushVipTier, value => this._config.PushVipTier = value),
    ];

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        // The normalized settings are a copy: nothing changes in the game before it's saved.
        this._config = LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get().Normalized();
        this._isLicensed = HubFeatureGate.Default.IsFeatureAllowed(FeatureId);
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<LiveEventStreamConfiguration>(this.PersistenceContextProvider, typeof(LiveEventStreamPlugIn), default).ConfigureAwait(true);
        this._eventStreamConfig = active && saved is not null
            ? new LiveEventStreamConfiguration
            {
                Enabled = saved.Enabled,
                MaxViewers = saved.MaxViewers,
                AllowBloodCastle = saved.AllowBloodCastle,
                AllowDevilSquare = saved.AllowDevilSquare,
            }
            : new LiveEventStreamConfiguration();
        this._eventStreamEdit = PlugInSettingsEdit.Of(typeof(LiveEventStreamPlugIn), saved, !exists || active, this._eventStreamConfig);
        this.RefreshEventTelemetry();
    }

    private void RefreshEventTelemetry()
        => this._eventTelemetry = EventSpectatorFanoutHub.Default.GetTelemetry();

    private async Task DisconnectRoomAsync(string roomId)
    {
        if (!await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            this.ToastService.ShowError(this.L("You may not disconnect event viewers.", "Bạn không có quyền ngắt người xem sự kiện."));
            return;
        }

        EventSpectatorFanoutHub.Default.DisconnectRoomViewers(roomId);
        this.RefreshEventTelemetry();
        this.ToastService.ShowSuccess(this.L($"Disconnected viewers in room {roomId}.", $"Đã ngắt người xem ở phòng {roomId}."));
    }

    private async Task DisconnectAllEventViewersAsync()
    {
        if (!await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            this.ToastService.ShowError(this.L("You may not disconnect event viewers.", "Bạn không có quyền ngắt người xem sự kiện."));
            return;
        }

        EventSpectatorFanoutHub.Default.DisconnectAllViewers();
        this.RefreshEventTelemetry();
        this.ToastService.ShowSuccess(this.L("Disconnected all event viewers.", "Đã ngắt tất cả người xem sự kiện."));
    }

    private static int ParseNumber(object? value, int previous)
        => int.TryParse(value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, 0, MaxVipLevel) : previous;

    private string L(string en, string vi) => IsVi ? vi : en;

    private async Task SaveAsync()
    {
        if (!await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            this.ToastService.ShowError(this.L("You may not change these settings.", "Bạn không có quyền đổi cài đặt này."));
            return;
        }

        try
        {
            var store = LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current);
            store.Save(this._config);
            this._config = store.Get().Normalized();
            if (this._eventStreamEdit is not null)
            {
                await this._eventStreamEdit.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, this._eventStreamConfig, true).ConfigureAwait(true);
                EventSpectatorFanoutHub.Default.SetEnabled(this._eventStreamConfig.Enabled);
                this.RefreshEventTelemetry();
            }

            this.ToastService.ShowSuccess(this.L("Saved. The new settings work at once.", "Đã lưu. Cài đặt mới có tác dụng ngay."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HnmoStateOwnershipException)
        {
            this.Logger.LogError(ex, "The settings of the live view could not be saved.");
            this.ToastService.ShowError(this.L("The settings could not be saved. Check that the disk is not full, then try again.", "Không lưu được cài đặt. Hãy kiểm tra ổ đĩa còn trống rồi thử lại."));
        }
    }
}
