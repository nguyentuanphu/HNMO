// <copyright file="HostSettingsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Admin panel page for editing unified host settings (<c>save/hnmo-settings.json</c>).
/// </summary>
public partial class HostSettingsPage
{
    private HostSettings? _settings;
    private List<string> _errors = [];
    private string _relayAllowedHostsText = string.Empty;
    private string _newDatabasePassword = string.Empty;
    private string _newAdminGoogleClientSecret = string.Empty;
    private string? _statusMessage;
    private string? _timeZoneNotice;
    private string? _gameAddressNotice;
    private string _initialTimeZoneId = string.Empty;
    private string _initialGameAddress = string.Empty;
    private int _initialGameAddressRefreshSeconds = 300;
    private IReadOnlyCollection<TimeZoneInfo> _timeZones = [];
    private bool _confirmRestart;
    private HashSet<int> _initialPorts = [];

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = default!;

    [Inject]
    private IServerRestartService RestartService { get; set; } = default!;

    [Inject]
    private Microsoft.AspNetCore.Http.IHttpContextAccessor HttpContextAccessor { get; set; } = default!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    /// <summary>Gets a value indicating whether this page was opened on the host computer itself (audit 2.5).</summary>
    private bool IsHostComputer { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        // Ports, paths and the database password: only from the host computer, never through the website's admin path or
        // another proxy.
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this._timeZones = TimeZoneInfo.GetSystemTimeZones();
        this._settings = this.SettingsService.Load();
        this._initialTimeZoneId = this._settings.TimeZoneId?.Trim() ?? string.Empty;
        this._initialGameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        this._initialGameAddressRefreshSeconds = this._settings.GameAddressRefreshSeconds;
        this._relayAllowedHostsText = string.Join(", ", this._settings.RelayAllowedHosts);
        this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>
    /// Checks the game address and its refresh interval with the same rules as <see cref="HostSettingsValidator"/>,
    /// with the messages in the admin panel's language.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The errors; empty when both are good.</returns>
    private static List<string> ValidateGameAddress(HostSettings settings)
    {
        var errors = new List<string>();
        if (!HostSettingsValidator.IsValidGameAddress(settings.GameAddress))
        {
            errors.Add(L(
                "Game address: leave it empty, or write public, a DNS name or an IPv4 address (no URL, port or IPv6).",
                "Địa chỉ game: để trống, hoặc ghi public, một tên miền hay một địa chỉ IPv4 (không ghi URL, cổng hay IPv6)."));
        }

        if (settings.GameAddressRefreshSeconds != 0 && settings.GameAddressRefreshSeconds is < 30 or > 86400)
        {
            errors.Add(L(
                "Look up again every: 0 (off) or 30 to 86400 seconds.",
                "Tra lại mỗi: 0 (tắt) hoặc từ 30 đến 86400 giây."));
        }

        return errors;
    }


    private async Task SaveAsync()
    {
        if (!this.IsHostComputer || this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        this._timeZoneNotice = null;
        this._gameAddressNotice = null;
        this._settings.TimeZoneId = this._settings.TimeZoneId?.Trim() ?? string.Empty;
        this._settings.RelayAllowedHosts = this._relayAllowedHostsText
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        this._settings.GameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        this._settings.AdminGoogleSignInMode = this._settings.AdminGoogleSignInMode?.Trim() ?? string.Empty;
        this._settings.AdminGoogleClientId = this._settings.AdminGoogleClientId?.Trim() ?? string.Empty;
        this._settings.AdminGoogleAllowedOrigin = this._settings.AdminGoogleAllowedOrigin?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(this._newAdminGoogleClientSecret))
        {
            var protector = this.ServiceProvider.GetService<AdminUserSecretProtector>();
            if (protector is null)
            {
                this._errors.Add(L(
                    "Google Client Secret encryption is currently unavailable.",
                    "Chức năng mã hóa Google Client Secret hiện không khả dụng."));
                return;
            }

            this._settings.AdminGoogleProtectedClientSecret = protector.Protect(this._newAdminGoogleClientSecret.Trim());
        }

        var gameAddressErrors = ValidateGameAddress(this._settings);
        if (gameAddressErrors.Count > 0)
        {
            this._errors.AddRange(gameAddressErrors);
            return;
        }

        var validationErrors = this.SettingsService.Validate(this._settings, this._initialPorts);
        if (validationErrors.Count > 0)
        {
            this._errors.AddRange(validationErrors);
            return;
        }

        try
        {
            var savedTimeZoneId = this._settings.TimeZoneId;
            var savedGameAddress = this._settings.GameAddress;
            var savedGameAddressRefreshSeconds = this._settings.GameAddressRefreshSeconds;
            await this.SettingsService.SaveAsync(this._settings, this._newDatabasePassword).ConfigureAwait(true);
            AdminHostBranding.Invalidate();
            this._newDatabasePassword = string.Empty;
            this._newAdminGoogleClientSecret = string.Empty;
            this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
            this._statusMessage = Resources.HostSettingsSaved;
            if (!string.Equals(this._initialTimeZoneId, savedTimeZoneId, StringComparison.Ordinal))
            {
                this._initialTimeZoneId = savedTimeZoneId;
                this._timeZoneNotice = L(
                    "Timezone saved. Restart the game servers for schedule changes to take effect.",
                    "Đã lưu múi giờ. Hãy khởi động lại các máy chủ game để áp dụng lịch mới.");
            }

            if (!string.Equals(this._initialGameAddress, savedGameAddress, StringComparison.OrdinalIgnoreCase)
                || this._initialGameAddressRefreshSeconds != savedGameAddressRefreshSeconds)
            {
                this._initialGameAddress = savedGameAddress;
                this._initialGameAddressRefreshSeconds = savedGameAddressRefreshSeconds;
                this._gameAddressNotice = L(
                    "Game address saved. Restart Season 6.3 and any enabled secondary realms (Season 9, Arena) for the new advertised IP or refresh interval to take effect.",
                    "Đã lưu địa chỉ game. Hãy khởi động lại Season 6.3 và các cụm phụ đang bật (Season 9, Arena) để áp dụng IP quảng bá hoặc chu kỳ làm mới mới.");
            }
        }
        catch (Exception ex)
        {
            this._errors.Add(ex.Message);
        }
    }

    private async Task RestartAsync()
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        this._confirmRestart = false;
        this._errors.Clear();
        if (!this.RestartService.IsSupported)
        {
            this._errors.Add(Resources.HostSettingsRestartUnsupported);
            return;
        }

        this._statusMessage = Resources.HostSettingsRestarting;
        await this.RestartService.RequestRestartAsync().ConfigureAwait(true);
    }
}
