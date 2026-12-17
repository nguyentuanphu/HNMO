// <copyright file="HostSettingsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

/// <summary>
/// Admin panel page for editing unified host settings (<c>save/hnmo-settings.json</c>).
/// </summary>
public partial class HostSettingsPage
{
    private HostSettings? _settings;
    private LicenseStatusInfo? _licenseStatus;
    private List<string> _errors = [];
    private string _relayAllowedHostsText = string.Empty;
    private string _newDatabasePassword = string.Empty;
    private string? _statusMessage;
    private string? _timeZoneNotice;
    private string? _gameAddressNotice;
    private string _initialTimeZoneId = string.Empty;
    private string _initialGameAddress = string.Empty;
    private int _initialGameAddressRefreshSeconds = 300;
    private IReadOnlyCollection<TimeZoneInfo> _timeZones = [];
    private bool _confirmRestart;
    private HashSet<int> _initialPorts = [];
    private string _licenseText = string.Empty;
    private string _requestName = string.Empty;
    private string _requestContact = string.Empty;
    private int? _requestPlayers;
    private string _requestMessage = string.Empty;
    private bool _requestSending;
    private HNMO.GameLogic.DeveloperHubState _hubState = new();
    private bool _copied;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = default!;

    [Inject]
    private IServerRestartService RestartService { get; set; } = default!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = default!;

    [Inject]
    private Microsoft.AspNetCore.Http.IHttpContextAccessor HttpContextAccessor { get; set; } = default!;

    /// <summary>Gets a value indicating whether this page was opened on the host computer itself (audit 2.5).</summary>
    private bool IsHostComputer { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        // Ports, paths and the database password: only from the host computer, never through the website's admin path or
        // another proxy. The licence also from afar, signed in as an admin (owner, 2026-11-21).
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this._timeZones = TimeZoneInfo.GetSystemTimeZones();
        this._settings = this.SettingsService.Load();
        this._initialTimeZoneId = this._settings.TimeZoneId?.Trim() ?? string.Empty;
        this._initialGameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        this._initialGameAddressRefreshSeconds = this._settings.GameAddressRefreshSeconds;
        this._relayAllowedHostsText = string.Join(", ", this._settings.RelayAllowedHosts);
        this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
        this._licenseStatus = this.SettingsService.GetLicenseStatus(this._settings.LicenseFilePath);
        this._hubState = HNMO.GameLogic.DeveloperHub.ReadState();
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
            this._newDatabasePassword = string.Empty;
            this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
            this._licenseStatus = this.SettingsService.GetLicenseStatus(this._settings.LicenseFilePath);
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

    private async Task OnLicenseUploadAsync(InputFileChangeEventArgs e)
    {
        if (this._settings is null)
        {
            return;
        }

        try
        {
            using var ms = new MemoryStream();
            await e.File.OpenReadStream(maxAllowedSize: 64 * 1024).CopyToAsync(ms).ConfigureAwait(true);
            await this.UseLicenseAsync(ms.ToArray()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._errors.Add(ex.Message);
        }
    }

    private async Task SaveLicenseTextAsync()
    {
        if (this._settings is null || string.IsNullOrWhiteSpace(this._licenseText))
        {
            return;
        }

        await this.UseLicenseAsync(System.Text.Encoding.UTF8.GetBytes(this._licenseText.Trim())).ConfigureAwait(true);
        if (this._errors.Count == 0)
        {
            this._licenseText = string.Empty;
        }
    }

    /// <summary>Checks a license first; a good one is saved as license.hnmo and used at once.</summary>
    private async Task UseLicenseAsync(byte[] content)
    {
        this._errors.Clear();
        this._statusMessage = null;
        var check = this.SettingsService.CheckLicense(content);
        if (!check.IsValid)
        {
            var (problemEn, problemVi) = ServerPlanText.Problem(check, freeLimitsNow: false);
            this._errors.Add(L($"This plan file can't be used: {problemEn} Nothing was changed.", $"Không dùng được tệp gói này: {problemVi} Chưa thay đổi gì."));
            return;
        }

        try
        {
            await this.SettingsService.SaveLicenseFileAsync(this._settings!.LicenseFilePath, content).ConfigureAwait(true);
            this._licenseStatus = this.SettingsService.ApplyLicense(this._settings.LicenseFilePath);
            this._statusMessage = L($"Plan saved and in use: up to {this._licenseStatus.MaximumPlayers} players at once.", $"Đã lưu và đang dùng gói: tối đa {this._licenseStatus.MaximumPlayers} người chơi cùng lúc.");
        }
        catch (Exception ex)
        {
            this._errors.Add(ex.Message);
        }
    }

    private async Task RequestLicenseAsync()
    {
        if (this._requestSending)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        if (string.IsNullOrWhiteSpace(this._requestName))
        {
            this._errors.Add(L("Write your name or your server's name.", "Hãy ghi tên bạn hoặc tên server."));
            return;
        }

        this._requestSending = true;
        try
        {
            var (ok, en, vi) = await HNMO.GameLogic.DeveloperHub.RequestLicenceAsync(this._requestName.Trim(), this._requestContact.Trim(), this._requestPlayers ?? 0, this._requestMessage.Trim()).ConfigureAwait(true);
            if (ok)
            {
                this._statusMessage = L(en, vi);
                this._requestMessage = string.Empty;
            }
            else
            {
                this._errors.Add(L(en, vi));
            }

            this._hubState = HNMO.GameLogic.DeveloperHub.ReadState();
        }
        finally
        {
            this._requestSending = false;
        }
    }

    /// <summary>Asks the hub whether the developer issued the requested licence; a licence that came is used at once.</summary>
    private async Task CheckRequestAsync()
    {
        if (this._requestSending)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;
        this._requestSending = true;
        try
        {
            var (status, licence) = await HNMO.GameLogic.DeveloperHub.FetchLicenceAsync().ConfigureAwait(true);
            if (status == "issued" && licence is not null)
            {
                await this.UseLicenseAsync(System.Text.Encoding.UTF8.GetBytes(licence)).ConfigureAwait(true);
            }
            else
            {
                this._statusMessage = status switch
                {
                    "declined" => L("The HNMO developer declined the request.", "Nhà phát triển HNMO đã từ chối yêu cầu."),
                    "open" => L("Not issued yet; it comes here by itself once it is.", "Chưa được cấp; khi cấp xong gói sẽ tự về đây."),
                    _ => L("The hub couldn't be asked now; try later.", "Chưa hỏi được hub lúc này; hãy thử lại sau."),
                };
            }

            this._hubState = HNMO.GameLogic.DeveloperHub.ReadState();
        }
        finally
        {
            this._requestSending = false;
        }
    }

    private async Task CopyMachineIdAsync()
    {
        if (this._licenseStatus is null)
        {
            return;
        }

        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._licenseStatus.MachineId).ConfigureAwait(true);
            this._copied = true;
        }
        catch (JSException)
        {
            // no clipboard (an insecure page): the id is on the page to copy by hand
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
