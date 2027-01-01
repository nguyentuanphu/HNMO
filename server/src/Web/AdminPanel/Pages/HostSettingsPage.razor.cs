// <copyright file="HostSettingsPage.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Admin panel page for editing unified host settings (<c>save/hnmo-settings.json</c>).
/// </summary>
public partial class HostSettingsPage
{
    [Inject]
    private ILogger<HostSettingsPage> Logger { get; set; } = null!;

    private HostSettings? _settings;
    private HostSettingsEdit _edit = null!;
    private List<string> _errors = [];
    private string _relayAllowedHostsText = string.Empty;
    private string _newDatabasePassword = string.Empty;
    private string _newAdminGoogleClientSecret = string.Empty;
    private string _clearSecretReauth = string.Empty;
    private string? _statusMessage;
    private string? _timeZoneNotice;
    private string? _gameAddressNotice;
    private string _initialTimeZoneId = string.Empty;
    private string _initialGameAddress = string.Empty;
    private int _initialGameAddressRefreshSeconds = 300;
    private IReadOnlyCollection<TimeZoneInfo> _timeZones = [];
    private bool _confirmRestart;
    private bool _needsRestart;
    private HostSettings? _restartBaseline;
    private HashSet<int> _initialPorts = [];
    private string _websiteAdminPath = WebsiteConfiguration.DefaultAdminPath;
    private bool _isHubLinked;
    private bool _severalSeasonsAllowed;
    private bool _arenaAutoDisabledNotice;
    private IReadOnlyList<string> _pausedFeatures = [];
    private string _pausedFeaturesText = string.Empty;
    private string? _pausedFeaturesMessage;
    private bool _pausedFeaturesIsWarning;

    /// <summary>Gets or sets the state file path override for paused features (tests only).</summary>
    internal static Func<string>? FeatureGateStatePathForTests { get; set; }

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

    private bool SeasonNineDataAvailable { get; set; } = true;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        // Ports, paths and the database password: only from the host computer, never through the website's admin path or
        // another proxy.
        this.IsHostComputer = HostComputerRequest.IsFromHostComputer(this.HttpContextAccessor.HttpContext);
        this.SeasonNineDataAvailable = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE") != "0";
        this._isHubLinked = this.ServiceProvider.GetService<ISeasonAdmissionService>()?.GetLinkStatus().IsLinked
            ?? this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus().IsLinked
            ?? this.SettingsService.IsHubAccountLinked();
        var saveDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(this.SettingsService.SettingsFilePath));
        this._severalSeasonsAllowed = !string.IsNullOrWhiteSpace(saveDir)
            ? HNMO.Integrity.SavedHostRules.IsSeveralSeasonsAllowed(saveDir, this._isHubLinked)
            : this._isHubLinked;
        this._timeZones = HnmoTime.GetSystemTimeZones();
        this._settings = this.SettingsService.Load();
        this._edit = new HostSettingsEdit(this._settings);
        var rawGoogleMode = this._settings.AdminGoogleSignInMode?.Trim().ToLowerInvariant() ?? string.Empty;
        this._settings.AdminGoogleSignInMode = rawGoogleMode switch
        {
            "hub_relay" or "hubrelay" or "hub" => "hub_relay",
            "direct" => "direct",
            "off" or "disabled" => "off",
            "" or "auto" => string.Empty,
            _ => "off",
        };

        this._initialTimeZoneId = this._settings.TimeZoneId?.Trim() ?? string.Empty;
        this._initialGameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        this._initialGameAddressRefreshSeconds = this._settings.GameAddressRefreshSeconds;
        this._relayAllowedHostsText = string.Join(", ", this._settings.RelayAllowedHosts);
        this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
        this._restartBaseline = CloneRestartBaseline(this._settings);
        HostSettingsService.AutoFillAddressesFromDomain(this._settings);
        this._arenaAutoDisabledNotice = this._settings.ArenaAutoDisabledOnLoad
            || HostSettingsStore.HasPendingArenaAutoDisableNotice(this.SettingsService.SettingsFilePath);
        this.LoadPausedFeatures();
    }

    private string? ResolvePauseStatePath() =>
        FeatureGateStatePathForTests?.Invoke()
        ?? Licence.FeatureGateStatePathForTests?.Invoke()
        ?? HubFeatureGate.ResolveDefaultPauseStatePath();

    private void LoadPausedFeatures()
    {
        var snapshot = HubFeaturePolicyAdapter.Read(packagesJson: null, hostPauseStatePath: this.ResolvePauseStatePath());
        this._pausedFeatures = snapshot.HostPausedFeatures;
        this._pausedFeaturesText = string.Join(", ", this._pausedFeatures);
    }

    private void SavePausedFeatures()
    {
        if (!this.IsHostComputer)
        {
            return;
        }

        var keys = this._pausedFeaturesText
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            HubFeaturePolicyAdapter.SaveHostPauses(this.ResolvePauseStatePath(), keys);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._pausedFeaturesIsWarning = true;
            this._pausedFeaturesMessage = L("The paused features couldn't be saved because the save file is in use. Please try again.", "Không lưu được danh sách tính năng tạm dừng vì tệp lưu đang được dùng. Vui lòng thử lại.");
            return;
        }

        this.LoadPausedFeatures();
        if (keys.Length > 0 && this._pausedFeatures.Count == 0)
        {
            this._pausedFeaturesIsWarning = true;
            this._pausedFeaturesMessage = L("No matching feature names were paused.", "Không có tên tính năng phù hợp để tạm dừng.");
            return;
        }

        this._pausedFeaturesIsWarning = false;
        this._pausedFeaturesMessage = this._pausedFeatures.Count > 0
            ? L("Paused features saved.", "Đã lưu danh sách tính năng tạm dừng.")
            : L("All features enabled.", "Đã bật lại mọi tính năng.");
        this.ServiceProvider.GetService<IToastService>()?.ShowSuccess(this._pausedFeaturesMessage);
    }

    private void ClearPausedFeatures()
    {
        this._pausedFeaturesText = string.Empty;
        this.SavePausedFeatures();
    }

    private bool IsSeasonSwitchDisabledByHubLimit(string season) =>
        SeasonAdmissionRules.IsSeasonSwitchDisabled(
            this._settings,
            season,
            this._isHubLinked,
            this._severalSeasonsAllowed);

    private string SeasonSwitchTitle(string season) =>
        season == HnmoSeasonInstance.SeasonNine && !this.SeasonNineDataAvailable
            ? L(
                "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.",
                "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9.")
            : !this.IsSeasonSwitchDisabledByHubLimit(season)
                ? Resources.SeasonsEnableLabel
                : this._isHubLinked && !this._severalSeasonsAllowed
                    ? L(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn, SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi)
                    : season == HnmoSeasonInstance.Arena
                        ? Resources.SeasonsHubLimitArenaHint
                        : Resources.SeasonsHubLimitToggleHint;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        if (!this.IsHostComputer
            || this.ServiceProvider.GetService<IPersistenceContextProvider>() is not { } contextProvider)
        {
            return;
        }

        try
        {
            var website = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(
                contextProvider,
                typeof(WebsitePlugIn),
                default).ConfigureAwait(true);
            if (website is not null)
            {
                this._websiteAdminPath = website.AdminPath?.Trim() ?? string.Empty;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // Keep default path when persistence isn't initialized in isolated tests.
        }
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
        if (this._settings.SeasonNineEnabled && !this.SeasonNineDataAvailable)
        {
            this._errors.Add(L(
                "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.",
                "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9."));
            return;
        }
        this._settings.TimeZoneId = this._settings.TimeZoneId?.Trim() ?? string.Empty;
        this._settings.RelayAllowedHosts = this._relayAllowedHostsText
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        this._settings.PostgresPath = this._settings.PostgresPath?.Trim() ?? string.Empty;
        this._settings.SavePath = this._settings.SavePath?.Trim() ?? string.Empty;
        this._settings.ServerPath = this._settings.ServerPath?.Trim() ?? string.Empty;
        this._settings.ServerProgram = this._settings.ServerProgram?.Trim() ?? string.Empty;
        this._settings.GameAddress = this._settings.GameAddress?.Trim() ?? string.Empty;
        this._settings.AdminGoogleSignInMode = this._settings.AdminGoogleSignInMode?.Trim() ?? string.Empty;
        this._settings.AdminGoogleClientId = this._settings.AdminGoogleClientId?.Trim() ?? string.Empty;
        this._settings.AdminGoogleAllowedOrigin = this._settings.AdminGoogleAllowedOrigin?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(this._newAdminGoogleClientSecret))
        {
            var protector = this.ServiceProvider.GetService<AdminUserSecretProtector>();
            if (protector is null)
            {
                this._errors.Add(Resources.HostSettingsGoogleSecretProtectorUnavailable);
                return;
            }

            this._settings.AdminGoogleProtectedClientSecret = protector.Protect(this._newAdminGoogleClientSecret.Trim());
        }

        // What was changed in other cards, on other pages or by somebody else while this page was open stays.
        var toSave = this._edit.WriteInto(this._settings, this.SettingsService.Load());
        var gameAddressErrors = ValidateGameAddress(toSave);
        if (gameAddressErrors.Count > 0)
        {
            this._errors.AddRange(gameAddressErrors);
            return;
        }

        var validationErrors = this.SettingsService.Validate(toSave, this._initialPorts);
        if (validationErrors.Count > 0)
        {
            this._errors.AddRange(validationErrors);
            return;
        }

        var admissionService = this.ServiceProvider.GetService<ISeasonAdmissionService>()
            ?? new HNMO.Integrity.SeasonAdmissionService(
                System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(this.SettingsService.SettingsFilePath)) ?? ".",
                linkStatusReader: () => this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
                    ?? new HostHubLinkStatus(this._isHubLinked, null, null, [], null, this._isHubLinked ? "ok" : "not_linked"));
        var currentSaved = this.SettingsService.Load();
        var admission = admissionService.EvaluateSave(toSave, currentSaved);
        if (!admission.Allowed)
        {
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            this._errors.Add(isVi ? admission.ReasonVi : admission.ReasonEn);
            return;
        }

        try
        {
            var savedTimeZoneId = toSave.TimeZoneId;
            var savedGameAddress = toSave.GameAddress;
            var savedGameAddressRefreshSeconds = toSave.GameAddressRefreshSeconds;
            var hadNewDbPassword = !string.IsNullOrEmpty(this._newDatabasePassword);
            await this.SettingsService.SaveAsync(toSave, this._newDatabasePassword).ConfigureAwait(true);
            if (RequiresRestartChange(this._restartBaseline, toSave, hadNewDbPassword))
            {
                this._needsRestart = true;
            }

            this._restartBaseline = CloneRestartBaseline(toSave);
            this._settings = toSave;
            this._edit = new HostSettingsEdit(toSave);
            this._relayAllowedHostsText = string.Join(", ", toSave.RelayAllowedHosts);
            AdminHostBranding.Invalidate();
            this._settings.ArenaAutoDisabledOnLoad = false;
            this._arenaAutoDisabledNotice = false;
            this._newDatabasePassword = string.Empty;
            this._newAdminGoogleClientSecret = string.Empty;
            this._initialPorts = [this._settings.WebPort, this._settings.AdminPort, this._settings.ConnectServerPort, this._settings.DatabasePort];
        this._restartBaseline = CloneRestartBaseline(this._settings);
            this._statusMessage = Resources.HostSettingsSaved;
            if (!string.Equals(this._initialTimeZoneId, savedTimeZoneId, StringComparison.Ordinal))
            {
                this._initialTimeZoneId = savedTimeZoneId;
                this._timeZoneNotice = L(
                    "Timezone saved. Restart the game servers for schedule changes to take effect.",
                    "Đã lưu múi giờ. Hãy khởi động lại các server game để áp dụng lịch mới.");
            }

            if (!string.Equals(this._initialGameAddress, savedGameAddress, StringComparison.OrdinalIgnoreCase)
                || this._initialGameAddressRefreshSeconds != savedGameAddressRefreshSeconds)
            {
                this._initialGameAddress = savedGameAddress;
                this._initialGameAddressRefreshSeconds = savedGameAddressRefreshSeconds;
                this._gameAddressNotice = L(
                    "Game address saved. Restart Season 6.3 and any enabled secondary seasons (Season 9, Arena) for the new advertised IP or refresh interval to take effect.",
                    "Đã lưu địa chỉ game. Hãy khởi động lại Season 6.3 và các season phụ đang bật (Season 9, Arena) để áp dụng IP quảng bá hoặc chu kỳ làm mới mới.");
            }
        }
        catch (Exception ex)
        {
            this._errors.Add(AdminHostError.ForHost(ex, this.Logger, "HostSettingsPage.SaveAsync failed"));
        }
    }

    private static HostSettings CloneRestartBaseline(HostSettings s) => new()
    {
        WebPort = s.WebPort,
        AdminPort = s.AdminPort,
        ConnectServerPort = s.ConnectServerPort,
        DatabasePort = s.DatabasePort,
        DatabaseHost = s.DatabaseHost,
        DatabaseName = s.DatabaseName,
        DatabaseUser = s.DatabaseUser,
        PostgresPath = s.PostgresPath,
        SavePath = s.SavePath,
        ServerPath = s.ServerPath,
        ServerProgram = s.ServerProgram,
        TimeZoneId = s.TimeZoneId,
        GameAddress = s.GameAddress,
        GameAddressRefreshSeconds = s.GameAddressRefreshSeconds,
    };

    private static bool RequiresRestartChange(HostSettings? baseline, HostSettings saved, bool hasNewDbPassword)
    {
        if (hasNewDbPassword)
        {
            return true;
        }

        if (baseline is null)
        {
            return false;
        }

        return baseline.WebPort != saved.WebPort
            || baseline.AdminPort != saved.AdminPort
            || baseline.ConnectServerPort != saved.ConnectServerPort
            || baseline.DatabasePort != saved.DatabasePort
            || !string.Equals(baseline.DatabaseHost, saved.DatabaseHost, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseline.DatabaseName, saved.DatabaseName, StringComparison.Ordinal)
            || !string.Equals(baseline.DatabaseUser, saved.DatabaseUser, StringComparison.Ordinal)
            || !string.Equals(baseline.PostgresPath, saved.PostgresPath, StringComparison.Ordinal)
            || !string.Equals(baseline.SavePath, saved.SavePath, StringComparison.Ordinal)
            || !string.Equals(baseline.ServerPath, saved.ServerPath, StringComparison.Ordinal)
            || !string.Equals(baseline.ServerProgram, saved.ServerProgram, StringComparison.Ordinal)
            || !string.Equals(baseline.TimeZoneId, saved.TimeZoneId, StringComparison.Ordinal)
            || !string.Equals(baseline.GameAddress, saved.GameAddress, StringComparison.OrdinalIgnoreCase)
            || baseline.GameAddressRefreshSeconds != saved.GameAddressRefreshSeconds;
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

    private async Task ClearGoogleSecretAsync()
    {
        if (!this.IsHostComputer || this._settings is null)
        {
            return;
        }

        this._errors.Clear();
        this._statusMessage = null;

        var actor = await this.ResolveCurrentAdminUserAsync().ConfigureAwait(true);
        var loginService = this.ServiceProvider.GetService<AdminLoginService>();
        if (actor is null
            || loginService is null
            || !await loginService.VerifyUserSecretAsync(actor, this._clearSecretReauth).ConfigureAwait(true))
        {
            this._errors.Add(Resources.AdminUsersReauthRequired);
            return;
        }

        var stored = this.SettingsService.Load();
        if (string.IsNullOrEmpty(stored.AdminGoogleProtectedClientSecret))
        {
            this._clearSecretReauth = string.Empty;
            this._statusMessage = Resources.HostSettingsGoogleNoSecretStored;
            return;
        }

        stored.AdminGoogleProtectedClientSecret = string.Empty;
        this._newAdminGoogleClientSecret = string.Empty;
        this._clearSecretReauth = string.Empty;

        try
        {
            // Only the secret: what is typed on the page is saved with the save button, which checks it first.
            await this.SettingsService.SaveAsync(stored, null).ConfigureAwait(true);
            this._settings.AdminGoogleProtectedClientSecret = string.Empty;
            this._edit.Accept(nameof(HostSettings.AdminGoogleProtectedClientSecret), stored);
            if (this.ServiceProvider.GetService<IAdminAuditRepository>() is { } audit)
            {
                var auditId = Guid.NewGuid();
                await audit.AddAsync(new AdminAuditEntry
                {
                    Id = auditId,
                    StartedAt = DateTime.UtcNow,
                    PrincipalId = actor.Id.ToString(),
                    PrincipalName = actor.LoginName,
                    Frontend = "panel",
                    Operation = "admin_host_google_secret_cleared",
                    ArgumentsJson = "{}",
                    Outcome = "Pending",
                }).ConfigureAwait(true);
                await audit.CompleteAsync(auditId, "Succeeded", "{\"cleared\":true}").ConfigureAwait(true);
            }

            this._statusMessage = Resources.HostSettingsGoogleClearSecretDone;
        }
        catch (Exception ex)
        {
            this._errors.Add(AdminHostError.ForHost(ex, this.Logger, "HostSettingsPage.ClearGoogleSecretAsync failed"));
        }
    }

    private async ValueTask<AdminUser?> ResolveCurrentAdminUserAsync()
    {
        if (this.ServiceProvider.GetService<CurrentAdminUserService>() is { } currentUserService)
        {
            try
            {
                if (await currentUserService.GetCurrentUserAsync().ConfigureAwait(true) is { } resolved)
                {
                    return resolved;
                }
            }
            catch (InvalidOperationException)
            {
                // Fall back to HttpContextAccessor claims when AuthenticationStateProvider is absent in isolated component tests.
            }
        }

        var userIdText = this.HttpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(userIdText, out var userId)
            && this.ServiceProvider.GetService<IAdminUserRepository>() is { } repo)
        {
            return await repo.GetByIdAsync(userId).ConfigureAwait(true);
        }

        return null;
    }

    private IReadOnlyList<string> GetGoogleRedirectUris()
    {
        if (this._settings is null)
        {
            return [];
        }

        var origins = new List<string>();
        void AddIfValidHttpsOrigin(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (var token in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var candidate = token.Contains("://", StringComparison.Ordinal) ? token : $"https://{token}";
                if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                    && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(uri.Host))
                {
                    var normalized = uri.IsDefaultPort
                        ? $"https://{uri.Host.ToLowerInvariant()}"
                        : $"https://{uri.Host.ToLowerInvariant()}:{uri.Port}";
                    if (!origins.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    {
                        origins.Add(normalized);
                    }
                }
            }
        }

        AddIfValidHttpsOrigin(this._settings.AdminGoogleAllowedOrigin);
        AddIfValidHttpsOrigin(this._settings.PublicAddress);
        AddIfValidHttpsOrigin(this._settings.OpenBrowserUrl);

        var uris = new List<string>();
        var trimmedAdminPath = this._websiteAdminPath.Trim().Trim('/');
        if (!string.IsNullOrEmpty(trimmedAdminPath))
        {
            var adminSegment = "/" + trimmedAdminPath;
            foreach (var origin in origins)
            {
                uris.Add($"{origin}{adminSegment}/auth/google/callback");
                uris.Add($"{origin}{adminSegment}/classic/auth/google/callback");
                uris.Add($"{origin}{adminSegment}/s9/auth/google/callback");
                uris.Add($"{origin}{adminSegment}/arena/auth/google/callback");
            }
        }

        uris.Add($"http://127.0.0.1:{this._settings.AdminPort}/auth/google/callback");
        if (!string.IsNullOrEmpty(trimmedAdminPath))
        {
            uris.Add($"http://127.0.0.1:{this._settings.WebPort}/{trimmedAdminPath}/auth/google/callback");
        }

        return uris;
    }

    private IReadOnlyList<string> GetDatabaseEnvOverrides()
    {
        if (this._settings is null)
        {
            return [];
        }

        var overrides = new List<string>();
        var envHost = Environment.GetEnvironmentVariable("DB_HOST")?.Trim();
        if (!string.IsNullOrEmpty(envHost)
            && !string.Equals(envHost, this._settings.DatabaseHost?.Trim(), StringComparison.Ordinal))
        {
            overrides.Add($"DB_HOST = {envHost}");
        }

        var envUser = Environment.GetEnvironmentVariable("DB_ADMIN_USER")?.Trim();
        if (!string.IsNullOrEmpty(envUser)
            && !string.Equals(envUser, this._settings.DatabaseUser?.Trim(), StringComparison.Ordinal))
        {
            overrides.Add($"DB_ADMIN_USER = {envUser}");
        }

        if (this.HasExternalDatabasePasswordOverride())
        {
            overrides.Add(L(
                "DB_ADMIN_PW = in force (value hidden, overrides saved password)",
                "DB_ADMIN_PW = đang áp dụng (ẩn giá trị, ghi đè mật khẩu đã lưu)"));
        }

        return overrides;
    }

    private bool HasExternalDatabasePasswordOverride()
    {
        if (this._settings is null)
        {
            return false;
        }

        var envPassword = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        return !string.IsNullOrWhiteSpace(envPassword)
            && !string.Equals(envPassword, this._settings.DatabasePassword, StringComparison.Ordinal);
    }
}
