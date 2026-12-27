// <copyright file="LoginLimits.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.Web.AdminPanel.Services;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified Login limits page replacing ConnectServer IP limits, MaximumConnectionsPerIpPlugIn, and AntiCheat MaxConnectionsPerIp (C5).
/// </summary>
public partial class LoginLimits : ComponentBase
{
    [Inject]
    private ILogger<LoginLimits> Logger { get; set; } = null!;

    private LoginLimitsSettings _settings = new();
    private string _newExceptionIp = string.Empty;
    private int _newExceptionLimit = 8;
    private string _newExceptionNote = string.Empty;
    private string? _message;
    private string? _statusWarning;
    private string? _statusError;
    private int _mostWindowsFromOneIp;
    private string _mostWindowsIp = string.Empty;
    private int _blockedToday;
    private bool _hasPersistenceStatus;
    private bool _antiCheatExists;
    private bool _antiCheatPluginActive;
    private bool _antiCheatEnabled;
    private bool _autoEnableEnforcement = true;
    private bool _saving;

    /// <summary>Whether the limits in force (saved, not what is chosen in the form) block nobody.</summary>
    private bool _onlyMarks;

    /// <summary>Gets or sets the settings path override (tests only).</summary>
    internal static Func<string>? SettingsPathForTests { get; set; }

    /// <summary>Gets a value indicating whether limits are saved here, which then count instead of those of the Anti-Cheat page.</summary>
    internal static bool HasSavedLimits => LoginLimitsStore.TryLoad(ResolvePath()) is not null;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        var savedLimits = LoginLimitsStore.TryLoad(ResolvePath());
        this._settings = savedLimits ?? new LoginLimitsSettings();
        this._blockedToday = LoginLimitsStore.GetBlockedToday();
        await this.ComputeRightNowAsync().ConfigureAwait(true);
        var savedAntiCheat = await this.LoadAntiCheatStatusAsync().ConfigureAwait(true);
        if (savedLimits is null && savedAntiCheat is not null)
        {
            // Nothing was saved here yet, so what the host chose on the Anti-Cheat page is in force: the first save keeps that.
            this._settings.MaxWindowsPerIp = savedAntiCheat.MaxConnectionsPerIp;
            this._settings.ExemptHostPc = savedAntiCheat.ExemptLoopbackFromIpLimit;
            this._settings.OverLimitMode = savedAntiCheat.IpLimitLogOnly ? "log" : "block";
        }

        if (savedLimits is null && File.Exists(ResolvePath()))
        {
            this._statusWarning = L(
                "The saved login limits (save/login-limits.json) can't be read. Until you save here again, the limit per IP of the Anti-Cheat page is in force, and the exceptions don't count.",
                "Không đọc được giới hạn đăng nhập đã lưu (save/login-limits.json). Cho tới khi bạn lưu lại tại đây, giới hạn mỗi IP của trang Chống gian lận có hiệu lực và các ngoại lệ không được tính.");
        }

        this._onlyMarks = OnlyMarks(this._settings);
    }

    private static bool OnlyMarks(LoginLimitsSettings settings) => settings.OverLimitMode == "log" && settings.PcOverLimitMode == "log";

    private static string ResolvePath() =>
        SettingsPathForTests?.Invoke() ?? LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task ComputeRightNowAsync()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var gameServers = this.Services.GetService<IDictionary<int, IGameServer>>();
        if (gameServers is not null)
        {
            foreach (var server in gameServers.Values)
            {
                if (server is IGameServerContextProvider provider)
                {
                    foreach (var p in await provider.Context.GetPlayersAsync().ConfigureAwait(true))
                    {
                        var ip = LoginLimitsStore.NormalizeIp((p as IHasIpAddress)?.IpAddress);
                        if (!string.IsNullOrEmpty(ip))
                        {
                            counts[ip] = counts.GetValueOrDefault(ip) + 1;
                        }
                    }
                }
            }
        }

        if (counts.Count > 0)
        {
            var top = counts.OrderByDescending(kv => kv.Value).First();
            this._mostWindowsFromOneIp = top.Value;
            this._mostWindowsIp = top.Key;
        }
    }

    private void AddException()
    {
        var ip = LoginLimitsStore.NormalizeIp(this._newExceptionIp);
        if (string.IsNullOrWhiteSpace(ip))
        {
            return;
        }

        this._settings.Exceptions.RemoveAll(e => string.Equals(LoginLimitsStore.NormalizeIp(e.Ip), ip, StringComparison.Ordinal));
        this._settings.Exceptions.Add(new LoginLimitException
        {
            Ip = ip,
            Limit = Math.Clamp(this._newExceptionLimit, 0, 500),
            Note = this._newExceptionNote.Trim(),
        });
        this._newExceptionIp = string.Empty;
        this._newExceptionNote = string.Empty;
    }

    private void RemoveException(int index)
    {
        if (index >= 0 && index < this._settings.Exceptions.Count)
        {
            this._settings.Exceptions.RemoveAt(index);
        }
    }

    private async Task<AntiCheatConfiguration?> LoadAntiCheatStatusAsync()
    {
        var persistence = this.Services.GetService<IPersistenceContextProvider>();
        if (persistence is null)
        {
            return null;
        }

        try
        {
            var (exists, active, cfg) = await PlugInSettings.ReadStoredAsync<AntiCheatConfiguration>(
                persistence,
                typeof(AntiCheatPlugIn),
                default).ConfigureAwait(true);
            this._hasPersistenceStatus = true;
            this._antiCheatExists = exists;
            this._antiCheatPluginActive = active;
            this._antiCheatEnabled = cfg?.Enabled ?? false;
            return cfg;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or NotSupportedException)
        {
            this._hasPersistenceStatus = false;
            this._statusError = AdminHostError.ForHost(ex, this.Logger, "LoginLimits.LoadAntiCheatStatusAsync failed");
            return null;
        }
    }

    private async Task SaveAsync()
    {
        if (this._saving)
        {
            return;
        }

        this._saving = true;
        this._statusError = null;
        this._statusWarning = null;
        this._message = null;
        try
        {
            this._settings.MaxWindowsPerIp = Math.Clamp(this._settings.MaxWindowsPerIp, 0, 500);
            this._settings.MaxWindowsPerPc = Math.Clamp(this._settings.MaxWindowsPerPc, 0, 500);
            LoginLimitsStore.Save(ResolvePath(), this._settings);
            this._onlyMarks = OnlyMarks(this._settings);
            HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
            {
                Id = $"login-limits-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                Account = "host",
                Details = $"Updated login limits: perIp={this._settings.MaxWindowsPerIp}, perPc={this._settings.MaxWindowsPerPc}, mode={this._settings.OverLimitMode}, pcMode={this._settings.PcOverLimitMode}, exemptHost={this._settings.ExemptHostPc}, exceptions={this._settings.Exceptions.Count}.",
            });

            var hasAnyCap = this._settings.MaxWindowsPerIp > 0 || this._settings.MaxWindowsPerPc > 0;
            var persistence = this.Services.GetService<IPersistenceContextProvider>();
            var pluginOps = this.Services.GetService<PluginWriteOperations>();
            if (persistence is null || pluginOps is null)
            {
                await this.LoadAntiCheatStatusAsync().ConfigureAwait(true);
                if (hasAnyCap)
                {
                    this.ReportWarning(
                        this._autoEnableEnforcement
                            ? L(
                                "Settings were saved to login-limits.json only, but Anti-Cheat enforcement could not be enabled because season database plugin services are unavailable.",
                                "Đã lưu cài đặt vào login-limits.json, nhưng không thể bật thực thi Anti-Cheat vì dịch vụ plug-in của CSDL season không khả dụng.")
                            : L(
                                "Settings were saved to login-limits.json only; Anti-Cheat enforcement status could not be verified without season database services.",
                                "Đã lưu cài đặt vào login-limits.json (chỉ lưu tệp); không thể kiểm tra trạng thái thực thi Anti-Cheat khi thiếu dịch vụ CSDL season."));
                    return;
                }

                this.ReportSuccess(hasAnyCap: false);
                return;
            }

            var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<AntiCheatConfiguration>(
                persistence,
                typeof(AntiCheatPlugIn),
                default).ConfigureAwait(true);
            if (!exists)
            {
                await this.LoadAntiCheatStatusAsync().ConfigureAwait(true);
                if (hasAnyCap)
                {
                    this.ReportWarning(L(
                        "Settings were saved to login-limits.json only, but Anti-Cheat enforcement could not be enabled because the Anti-Cheat plug-in row is not in this season database yet. Open Plug-ins or start the server once, then save again.",
                        "Đã lưu cài đặt vào login-limits.json, nhưng không thể bật thực thi Anti-Cheat vì chưa có dòng plug-in Anti-Cheat trong CSDL season này. Hãy mở trang Plug-in hoặc khởi động server một lần rồi lưu lại."));
                    return;
                }

                this.ReportSuccess(hasAnyCap: false);
                return;
            }

            await this.SyncAntiCheatAsync(pluginOps, saved, active, hasAnyCap).ConfigureAwait(true);
            await this.LoadAntiCheatStatusAsync().ConfigureAwait(true);
            var enforcing = this._antiCheatExists && this._antiCheatPluginActive && this._antiCheatEnabled;
            if (hasAnyCap && !enforcing)
            {
                if (this._autoEnableEnforcement)
                {
                    this.ReportError(L(
                        "Settings were saved to login-limits.json only, but Anti-Cheat enforcement is still inactive after syncing.",
                        "Đã lưu cài đặt vào login-limits.json, nhưng thực thi Anti-Cheat vẫn chưa bật sau khi đồng bộ."));
                }
                else
                {
                    this.ReportWarning(L(
                        "Settings were saved to login-limits.json only. Anti-Cheat enforcement is currently OFF, so login limits are not enforced until Anti-Cheat is enabled.",
                        "Đã lưu cài đặt vào login-limits.json (chỉ lưu tệp). Thực thi Anti-Cheat hiện đang TẮT nên giới hạn đăng nhập chưa có hiệu lực cho tới khi bật Anti-Cheat."));
                }

                return;
            }

            this.ReportSuccess(hasAnyCap);
        }
        catch (Exception ex) when (ex is AdminOperationException or InvalidOperationException or JsonException)
        {
            await this.LoadAntiCheatStatusAsync().ConfigureAwait(true);
            var detail = AdminHostError.ForHost(
                ex,
                this.Logger,
                "Anti-Cheat enforcement update failed after saving login limits",
                "Check the server logs and try again.",
                "Vui lòng kiểm tra nhật ký server và thử lại.");
            this.ReportError(L(
                $"Settings were saved to login-limits.json only, but Anti-Cheat enforcement could not be enabled: {detail}",
                $"Đã lưu cài đặt vào login-limits.json, nhưng không thể bật thực thi Anti-Cheat: {detail}"));
        }
        finally
        {
            this._saving = false;
        }
    }

    private async Task SyncAntiCheatAsync(PluginWriteOperations pluginOps, AntiCheatConfiguration? saved, bool active, bool hasAnyCap)
    {
        var cfg = JsonSerializer.Deserialize<AntiCheatConfiguration>(
            JsonSerializer.Serialize(saved ?? new AntiCheatConfiguration())) ?? new AntiCheatConfiguration();
        cfg.MaxConnectionsPerIp = Math.Clamp(this._settings.MaxWindowsPerIp, 0, 100);
        cfg.ExemptLoopbackFromIpLimit = this._settings.ExemptHostPc;
        cfg.IpLimitLogOnly = string.Equals(this._settings.OverLimitMode, "log", StringComparison.OrdinalIgnoreCase);
        if (this._autoEnableEnforcement && hasAnyCap)
        {
            cfg.Enabled = true;
        }

        var serialized = new PlugInConfiguration();
        serialized.SetConfiguration(cfg, null);
        var json = serialized.CustomConfiguration ?? "{}";
        var id = typeof(AntiCheatPlugIn).GUID;

        var preview = await pluginOps.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
        if (preview["confirmationToken"]?.GetValue<string>() is { } token)
        {
            await pluginOps.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
        }
        else if (this._autoEnableEnforcement && hasAnyCap)
        {
            throw new InvalidOperationException("Anti-Cheat configuration change did not produce a confirmation token.");
        }

        if (this._autoEnableEnforcement && hasAnyCap && !active)
        {
            var activePreview = await pluginOps.SetActiveAsync(id, true, false, null, default).ConfigureAwait(true);
            if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
            {
                await pluginOps.SetActiveAsync(id, true, true, activeToken, default).ConfigureAwait(true);
            }
            else
            {
                throw new InvalidOperationException("Anti-Cheat activation did not produce a confirmation token.");
            }
        }
    }

    private void ReportSuccess(bool hasAnyCap)
    {
        this._message = !hasAnyCap
            ? L("Login limits saved (no IP/PC cap active).", "Đã lưu giới hạn đăng nhập (chưa đặt ngưỡng IP/máy).")
            : (this._settings.MaxWindowsPerIp > 100
                ? L("Login limits saved (up to 500 enforced via login-limits.json; Anti-Cheat fallback setting capped at 100).", "Đã lưu giới hạn đăng nhập (hiệu lực tới 500 qua login-limits.json; mức dự phòng Anti-Cheat giới hạn tối đa 100).")
                : L("Login limits saved.", "Đã lưu giới hạn đăng nhập."));
        this.Services.GetService<IToastService>()?.ShowSuccess(this._message);
    }

    private void ReportWarning(string message)
    {
        this._statusWarning = message;
        this.Services.GetService<IToastService>()?.ShowWarning(message);
    }

    private void ReportError(string message)
    {
        this._statusError = message;
        this.Services.GetService<IToastService>()?.ShowError(message);
    }
}
