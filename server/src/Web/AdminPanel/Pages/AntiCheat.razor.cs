// <copyright file="AntiCheat.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.Web.AdminPanel.Services;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration and audit log page for <see cref="AntiCheatPlugIn"/> (<c>/anti-cheat</c>).
/// </summary>
public partial class AntiCheat : ComponentBase
{
    private AntiCheatConfiguration? _configuration;
    private List<AntiCheatViolationEntry> _entries = [];
    private List<AntiCheatPlayFlagEntry> _playFlags = [];
    private string _filter = string.Empty;
    private TimeZoneInfo _hostZone = TimeZoneInfo.Utc;
    private bool _isActive;
    private PlugInSettingsEdit? _edit;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private bool _statusIsError;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<AntiCheat> Logger { get; set; } = null!;

    private List<AntiCheatViolationEntry> FilteredEntries => string.IsNullOrWhiteSpace(this._filter)
        ? this._entries
        : this._entries.Where(e =>
            e.Account.Contains(this._filter, StringComparison.OrdinalIgnoreCase)
            || e.Character.Contains(this._filter, StringComparison.OrdinalIgnoreCase)
            || e.IpAddress.Contains(this._filter, StringComparison.OrdinalIgnoreCase)
            || e.ViolationType.Contains(this._filter, StringComparison.OrdinalIgnoreCase)
            || e.Details.Contains(this._filter, StringComparison.OrdinalIgnoreCase)).ToList();

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private string L(string en, string vi) => IsVi ? vi : en;

    private string AuditStatePath()
    {
        if (!string.IsNullOrWhiteSpace(this._configuration?.FileName))
        {
            return this._configuration.FileName;
        }

        var defaultSaveDir = Path.GetDirectoryName(HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))
            ?? Path.Combine(AppContext.BaseDirectory, "save");
        return Path.Combine(defaultSaveDir, HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);
    }

    private void ReloadAudit()
    {
        var path = this.AuditStatePath();
        var store = AntiCheatAuditStore.Open(path);
        this._hostZone = HNMO.GameLogic.PlugIns.HnmoStateStore.ResolveTimeZone(null);
        this._entries = store.ListRecent();
        this._playFlags = store.ListPlayFlags();
    }

    private void ClearAudit()
    {
        var path = this.AuditStatePath();
        AntiCheatAuditStore.Open(path).Clear();
        this._entries = [];
        this._statusIsError = false;
        this._statusMessage = this.L("Audit log cleared.", "Đã xóa nhật ký vi phạm.");
    }

    private void DismissPlayFlag(string id)
    {
        var path = this.AuditStatePath();
        AntiCheatAuditStore.Open(path).DismissPlayFlag(id);

        // Also when another admin was faster: it's gone from the list either way.
        this._playFlags.RemoveAll(f => string.Equals(f.Id, id, StringComparison.Ordinal));
        this._statusIsError = false;
        this._statusMessage = this.L("Flag dismissed.", "Đã bỏ qua đánh dấu.");
    }

    private string DescribeWindows(AntiCheatPlayFlagEntry flag)
    {
        var max = flag.PcMaxWindows > 0 ? flag.PcMaxWindows.ToString(CultureInfo.InvariantCulture) : this.L("no limit", "không giới hạn");
        var windows = this.L($"Windows: {flag.PcWindows} (allowed: {max})", $"Cửa sổ: {flag.PcWindows} (cho phép: {max})");
        return flag.PcFlaggedPeers > 0
            ? windows + this.L($", {flag.PcFlaggedPeers} other flagged", $", {flag.PcFlaggedPeers} cửa sổ khác bị đánh dấu")
            : windows;
    }

    private string FormatTime(DateTime utc)
        => HNMO.GameLogic.PlugIns.HnmoStateStore.ToTimeZone(utc, this._hostZone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string BuildBanLink(AntiCheatPlayFlagEntry flag)
    {
        var hasAccount = !string.IsNullOrWhiteSpace(flag.Account);
        var target = hasAccount ? flag.Account : flag.Character;
        var kind = hasAccount ? "AccountBan" : "CharacterBan";
        return $"bans?target={Uri.EscapeDataString(target)}&kind={kind}";
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<AntiCheatConfiguration>(
                this.PersistenceContextProvider,
                typeof(AntiCheatPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._edit = PlugInSettingsEdit.Of(typeof(AntiCheatPlugIn), saved, this._isActive);
            var cfg = saved ?? new AntiCheatConfiguration();
            this._configuration = JsonSerializer.Deserialize<AntiCheatConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new AntiCheatConfiguration();
            this.ReloadAudit();
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "Error loading AntiCheat configuration.");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isSaving = true;
        this._statusMessage = null;
        this._statusIsError = false;
        try
        {
            cfg.MaxConnectionsPerIp = Math.Clamp(cfg.MaxConnectionsPerIp, 0, 100);
            cfg.BaseMinAttackIntervalMs = Math.Clamp(cfg.BaseMinAttackIntervalMs, 50, 2000);
            cfg.MinimumAttackIntervalFloorMs = Math.Clamp(cfg.MinimumAttackIntervalFloorMs, 30, 1000);
            cfg.LatencyToleranceFactor = Math.Clamp(cfg.LatencyToleranceFactor, 0.3, 1.5);
            cfg.HitHackMaxAgility = Math.Clamp(cfg.HitHackMaxAgility, 1000, StatLimits.MaximumBaseStat);
            cfg.StrikesBeforeDisconnect = Math.Clamp(cfg.StrikesBeforeDisconnect, 0, 1000);
            cfg.StrikeWindowMinutes = Math.Clamp(cfg.StrikeWindowMinutes, 1, 1440);
            cfg.MaxAuditEntries = Math.Clamp(cfg.MaxAuditEntries, 50, 5000);
            cfg.BotLikeSampleWindow = Math.Clamp(cfg.BotLikeSampleWindow, 4, 100);
            cfg.BotLikeMaxJitterMs = Math.Clamp(cfg.BotLikeMaxJitterMs, 0.0, 100.0);
            cfg.BotLikeCooldownMinutes = Math.Clamp(cfg.BotLikeCooldownMinutes, 1, 1440);
            cfg.PacketFloodWindowSeconds = Math.Clamp(cfg.PacketFloodWindowSeconds, 1, 60);
            cfg.PacketFloodMaxPacketsPerWindow = Math.Clamp(cfg.PacketFloodMaxPacketsPerWindow, 10, 2000);
            cfg.PacketFloodSustainedWindows = Math.Clamp(cfg.PacketFloodSustainedWindows, 1, 20);
            cfg.UnattendedLoopMinMinutes = Math.Clamp(cfg.UnattendedLoopMinMinutes, 5, 1440);
            cfg.UnattendedLoopSampleWindow = Math.Clamp(cfg.UnattendedLoopSampleWindow, 10, 500);
            cfg.UnattendedLoopMaxJitterMs = Math.Clamp(cfg.UnattendedLoopMaxJitterMs, 0.0, 200.0);

            if (await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true))
            {
                await this.LoadAsync().ConfigureAwait(true);
            }

            this._statusMessage = this.L("Anti-cheat settings saved.", "Đã lưu cài đặt chống gian lận.");
            this.ToastService.ShowSuccess(this._statusMessage);
        }
        catch (Exception ex)
        {
            this._statusIsError = true;
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "AntiCheat.SaveAsync failed");
            this._statusMessage = errorMessage;
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
