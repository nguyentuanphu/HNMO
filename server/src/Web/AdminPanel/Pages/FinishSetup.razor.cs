// <copyright file="FinishSetup.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

/// <summary>
/// 5-step Finish Setup Wizard (<c>/finish-setup</c>) covering:
/// (1) Seasons &amp; Hub account link,
/// (2) Brand,
/// (3) Public address, reachability check &amp; optional email,
/// (4) Optional player Google sign-in, and
/// (5) Safety &amp; done.
/// Every step is skippable and the wizard can be skipped anytime to return to the Dashboard.
/// </summary>
public partial class FinishSetup : ComponentBase, IDisposable
{
    private readonly List<string> _errors = [];
    private SetupWizardSnapshot _snapshot = new();
    private ISetupWizardService? _wizardService;
    private CancellationTokenSource? _hubPollCts;
    private bool _needsCustomServerNameOnFinish;
    private int _currentStep = 1;
    private bool _loading = true;
    private bool _busy;
    private bool _hubBusy;
    private bool _emailExpanded;
    private string? _hubSessionId;
    private string? _hubStartUrl;
    private string? _hubMessage;
    private string? _statusMessage;
    private SetupWizardAddressCheckResult? _addressCheckResult;
    private SetupWizardSmtpTestResult? _smtpTestResult;
    private SetupWizardPlayerGoogleTestResult? _playerGoogleTestResult;

    private string _difficultyPreset = string.Empty;
    private string _shopPreset = string.Empty;
    private string _defaultSeason = string.Empty;

    private string? _playerGoogleCopyMessage;
    private string _savedBrandName = string.Empty;
    private bool _isFullMode;
    private bool _pendingPlayerRateConfirm;
    private bool _pendingPlayerRateAdvance;
    private bool _confirmPlayerRateOverwrite;
    private bool _disposed;

    /// <summary>Gets or sets an optional 1-based step override from the query string (1–5).</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "step")]
    public int? StepQuery { get; set; }

    /// <summary>Gets or sets whether all 5 steps (including online-only Address/Email and Player Google) should be shown (<c>1</c> or <c>true</c>).</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "full")]
    public string? FullQuery { get; set; }

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    private ISetupWizardService WizardService =>
        this._wizardService ??= this.Services.GetService<ISetupWizardService>() ?? new SetupWizardService(this.Services);

    private IToastService? ToastService => this.Services.GetService<IToastService>();

    private IHubFeatureGate FeatureGate => this.Services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private WhiteLabelLockReason CurrentWhiteLabelLockReason => HostBrandResolver.GetWhiteLabelLockReason(this.FeatureGate);

    private bool IsWhiteLabelAllowed => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.None;

    private bool IsWhiteLabelHostPaused => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.HostPaused;

    private bool IsWhiteLabelNeedsGoogle => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.NeedsGoogle;

    private bool IsWhiteLabelInfoAlert => this.CurrentWhiteLabelLockReason is WhiteLabelLockReason.NeedsGoogle or WhiteLabelLockReason.HostDisabled;

    private string WhiteLabelDisabledMessage => HostBrandResolver.DescribeWhiteLabelLock(this.FeatureGate, IsVi).Message;

    private SetupWizardPlayerGoogleOAuthEndpoints PlayerGoogleEndpoints =>
        this.WizardService.ComputePlayerGoogleOAuthEndpoints(
            this._snapshot.NetworkAndMail.PublicAddress,
            this._snapshot.NetworkAndMail.WebPort);

    private bool IsCustomSmtpProvider =>
        string.Equals(this._snapshot.NetworkAndMail.SmtpProvider, SetupWizardSmtpProviders.Other, StringComparison.Ordinal);

    private bool ShowArenaDependencyWarning =>
        this._snapshot.Seasons.ArenaEnabled
        && !HnmoSeasonInstance.HasArenaDependencies(
            this._snapshot.Seasons.SeasonSixEnabled,
            this._snapshot.Seasons.SeasonNineEnabled && this._snapshot.Seasons.SeasonNineDataAvailable,
            this._snapshot.Seasons.ClassicEnabled);

    private static bool IsSafeHttpUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    private string InfoTipWhatItChangesEn => this._isFullMode
        ? "Walks through the 5-step host setup wizard (seasons, server name, rates, online access, security)."
        : "Walks through the 3-step first setup (seasons, server name & presets, safety & done).";

    private string InfoTipWhatItChangesVi => this._isFullMode
        ? "Hướng dẫn 5 bước thiết lập ban đầu (season, tên server, tỷ lệ, mở online, bảo mật)."
        : "Hướng dẫn 3 bước thiết lập ban đầu (season, tên server & gói cài đặt, an toàn & hoàn tất).";

    private string PageHelpText => this._isFullMode
        ? L(
            "Guided 5-step setup wizard. Every step is skippable: (1) choose active seasons and link your Google / HNMO Hub account, (2) set your server brand name and description, (3) verify your public address and optional outbound email, (4) optionally configure your own Google OAuth Client ID for players, and (5) review safety & backups and finish.",
            "Trình hướng dẫn thiết lập 5 bước. Mọi bước đều có thể bỏ qua: (1) chọn các season và liên kết tài khoản Google / HNMO Hub, (2) đặt tên thương hiệu và mô tả server, (3) kiểm tra địa chỉ công khai và email tùy chọn, (4) tùy chọn Google OAuth riêng cho người chơi, và (5) kiểm tra an toàn & sao lưu rồi hoàn tất.")
        : L(
            "Quick 3-step first setup: (1) choose active seasons and link your Google / HNMO Hub account, (2) name your server and pick presets, and (3) review safety & backups and finish. Address, email, and player Google sign-in are only needed later if you open your server online.",
            "Thiết lập nhanh 3 bước: (1) chọn các season và liên kết tài khoản Google / HNMO Hub, (2) đặt tên server và chọn độ khó, và (3) kiểm tra an toàn & sao lưu rồi hoàn tất. Địa chỉ, email và đăng nhập Google cho người chơi chỉ cần sau này nếu bạn mở server online.");

    private bool HasSavedCustomServerName => !HostBrandSettings.IsDefaultServerName(this._savedBrandName);

    private IReadOnlyList<(int DisplayStep, int InternalStep)> VisibleSteps => this._isFullMode
        ? [(1, 1), (2, 2), (3, 3), (4, 4), (5, 5)]
        : [(1, 1), (2, 2), (3, 5)];

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this.CancelHubPolling();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var accessor = this.Services.GetService<IHttpContextAccessor>();
            var httpContext = accessor?.HttpContext;
            var isHostComputer = accessor is null || HostComputerRequest.IsFromHostComputer(httpContext);
            this._snapshot = await this.WizardService.LoadAsync(isHostComputer).ConfigureAwait(true);

            this._savedBrandName = this._snapshot.Brand.Name ?? string.Empty;
            if (IsDefaultServerName(this._snapshot.Brand.Name))
            {
                this._snapshot.Brand.Name = string.Empty;
            }

            if (this._snapshot.Checklist.PendingFirstRunAutoOpen)
            {
                _ = this.WizardService.ConsumeFirstRunAutoOpen();
                this._snapshot.Checklist = this.LoadChecklistWithHints();
            }

            // Auto-detect public address from the current request host only when settings still hold the default localhost value.
            var currentAddr = (this._snapshot.NetworkAndMail.PublicAddress ?? string.Empty).Trim();
            var requestHost = httpContext?.Request.Host.Host;
            if ((string.IsNullOrWhiteSpace(currentAddr) || currentAddr.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(requestHost)
                && !requestHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                && !requestHost.Equals("127.0.0.1", StringComparison.Ordinal)
                && !requestHost.Equals("::1", StringComparison.Ordinal))
            {
                this._snapshot.NetworkAndMail.PublicAddress = requestHost.Trim();
            }

            // Email starts OFF and collapsed by default unless already enabled in saved settings.
            this._emailExpanded = this._snapshot.NetworkAndMail.SmtpEnabled;

            (this._difficultyPreset, this._shopPreset, this._defaultSeason) = this.WizardService.LoadInitialChoices();

            var fullRequested = string.Equals(this.FullQuery, "1", StringComparison.Ordinal)
                || string.Equals(this.FullQuery, "true", StringComparison.OrdinalIgnoreCase);
            this._isFullMode = fullRequested
                || this._snapshot.Checklist.WizardCompleted
                || this.StepQuery is 3 or 4;

            var initialStep = this.StepQuery is >= 1 and <= 5
                ? this.StepQuery.Value
                : Math.Clamp(this._snapshot.Checklist.CurrentStep, 1, 5);
            if (!this._isFullMode && initialStep is 3 or 4)
            {
                initialStep = 5;
            }

            this._currentStep = initialStep;
        }
        finally
        {
            this._loading = false;
        }
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    private string StepTitle(int step) => step switch
    {
        1 => L("Seasons & Hub", "Season & Hub"),
        2 => L("Brand", "Thương hiệu"),
        3 => L("Address & Email", "Địa chỉ & Email"),
        4 => "Google",
        _ => L("Safety & Done", "An toàn & Xong"),
    };

    private bool IsStepDone(int step) => step switch
    {
        1 => this._snapshot.Checklist.Seasons,
        2 => this._snapshot.Checklist.GameName,
        3 => this._snapshot.Checklist.WebAddress,
        4 => this._snapshot.Checklist.PlayerGoogleConfigured || this._snapshot.Checklist.WizardCompleted,
        _ => this._snapshot.Checklist.WizardCompleted || this._snapshot.Checklist.Safety,
    };

    private void EnableFullModeAtStep(int step)
    {
        this._errors.Clear();
        this._statusMessage = null;
        this._isFullMode = true;
        this.MoveToStep(Math.Clamp(step, 1, 5));
    }

    private void GoToStep(int step)
    {
        this._errors.Clear();
        this._statusMessage = null;
        var target = Math.Clamp(step, 1, 5);
        if (!this._isFullMode && target is 3 or 4)
        {
            target = 5;
        }

        this.MoveToStep(target);
    }

    private void SkipStep2()
    {
        this._errors.Clear();
        this._statusMessage = null;
        if (!this.HasSavedCustomServerName)
        {
            this._errors.Add(L(
                "Save your own server name first before skipping this step.",
                "Hãy lưu tên server riêng của bạn trước khi bỏ qua bước này."));
            return;
        }

        this.MoveToStep(this._isFullMode ? 3 : 5);
    }

    private string WebClientPlayUrl
    {
        get
        {
            var publicAddress = this._snapshot.NetworkAndMail.PublicAddress?.Trim();
            if (!string.IsNullOrEmpty(publicAddress)
                && Uri.TryCreate(publicAddress, UriKind.Absolute, out var publicUri)
                && (publicUri.Scheme == Uri.UriSchemeHttp || publicUri.Scheme == Uri.UriSchemeHttps))
            {
                return publicUri.ToString();
            }

            var webPort = this._snapshot.NetworkAndMail.WebPort is >= 1 and <= 65535
                ? this._snapshot.NetworkAndMail.WebPort
                : 8080;
            if (Uri.TryCreate(this.Navigation.BaseUri, UriKind.Absolute, out var baseUri))
            {
                return new UriBuilder(Uri.UriSchemeHttp, baseUri.Host, webPort).Uri.ToString();
            }

            return $"http://127.0.0.1:{webPort}/";
        }
    }

    private void MoveToStep(int step)
    {
        this._currentStep = step;
        _ = this.WizardService.SetCurrentStep(step);
        this._snapshot.Checklist = this.LoadChecklistWithHints();
    }

    private void OnSmtpEnabledChanged()
    {
        if (this._snapshot.NetworkAndMail.SmtpEnabled)
        {
            this._emailExpanded = true;
            SetupWizardSmtpProviders.ApplyPreset(this._snapshot.NetworkAndMail);
        }
        else
        {
            this._emailExpanded = false;
        }
    }

    private void OnSmtpProviderChanged()
    {
        if (this._snapshot.NetworkAndMail.SmtpProvider is SetupWizardSmtpProviders.Gmail or SetupWizardSmtpProviders.Outlook)
        {
            SetupWizardSmtpProviders.ApplyPreset(this._snapshot.NetworkAndMail);
        }
    }

    private async Task SaveStep1SeasonsAsync(bool advance)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._errors.Clear();
        this._statusMessage = null;
        try
        {
            if (this._snapshot.IsHostComputer)
            {
                var seasonErrors = await this.WizardService.SaveStep3SeasonsAsync(
                    this._snapshot.Seasons,
                    this._snapshot.HubLink,
                    this._snapshot.IsHostComputer,
                    IsVi).ConfigureAwait(true);
                if (seasonErrors.Count > 0)
                {
                    this._errors.AddRange(seasonErrors);
                    return;
                }
            }
            else
            {
                await this.RefreshHubLinkStatusInternalAsync().ConfigureAwait(true);
            }

            this._snapshot.Checklist = this.LoadChecklistWithHints();
            this._statusMessage = this._snapshot.IsHostComputer
                ? L("Season selections saved.", "Đã lưu lựa chọn các season.")
                : L("Hub link status refreshed.", "Đã cập nhật trạng thái liên kết Hub.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this.MoveToStep(2);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SaveStep2BrandAsync(bool advance)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._errors.Clear();
        this._statusMessage = null;
        try
        {
            if (IsDefaultServerName(this._snapshot.Brand.Name))
            {
                this._errors.Add(L(
                    "Choose a unique name for your server.",
                    "Hãy đặt tên riêng cho server của bạn."));
                return;
            }

            var brandErrors = await this.WizardService.SaveStep1BrandAsync(this._snapshot.Brand, IsVi).ConfigureAwait(true);
            if (brandErrors.Count > 0)
            {
                this._errors.AddRange(brandErrors);
                return;
            }

            if (this._isFullMode
                && !string.IsNullOrWhiteSpace(this._difficultyPreset)
                && !this._confirmPlayerRateOverwrite
                && await this.WizardService.HasRealPlayersInCurrentSeasonAsync().ConfigureAwait(true))
            {
                this._pendingPlayerRateConfirm = true;
                this._pendingPlayerRateAdvance = advance;
                return;
            }

            this._pendingPlayerRateConfirm = false;
            this._confirmPlayerRateOverwrite = false;

            var choiceErrors = await this.WizardService.ApplyInitialChoicesAsync(
                this._difficultyPreset,
                this._isFullMode ? this._shopPreset : string.Empty,
                this._isFullMode ? this._defaultSeason : string.Empty,
                IsVi,
                explicitFullModeChoice: this._isFullMode).ConfigureAwait(true);
            if (choiceErrors.Count > 0)
            {
                this._errors.AddRange(choiceErrors);
                return;
            }

            // Reset back to "Keep as it is" so subsequent saves never re-apply presets.
            this._difficultyPreset = string.Empty;
            this._shopPreset = string.Empty;
            this._defaultSeason = string.Empty;

            this._savedBrandName = this._snapshot.Brand.Name ?? string.Empty;
            this._snapshot.Checklist = this.LoadChecklistWithHints();
            this._statusMessage = L("Brand settings saved.", "Đã lưu cài đặt thương hiệu.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this.MoveToStep(this._isFullMode ? 3 : 5);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private Task ConfirmPlayerRateOverwriteAsync()
    {
        this._confirmPlayerRateOverwrite = true;
        return this.SaveStep2BrandAsync(this._pendingPlayerRateAdvance);
    }

    private async Task CheckAddressAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._addressCheckResult = null;
        try
        {
            this._addressCheckResult = await this.WizardService.CheckAddressReachabilityAsync(
                this._snapshot.NetworkAndMail,
                this._snapshot.Seasons,
                IsVi).ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    private Task DeferDomainAndContinueAsync()
    {
        if (string.IsNullOrWhiteSpace(this._snapshot.NetworkAndMail.PublicAddress))
        {
            this._snapshot.NetworkAndMail.PublicAddress = "localhost";
        }

        return this.SaveStep3AddressAndMailAsync(advance: true);
    }

    private async Task SaveStep3AddressAndMailAsync(bool advance)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._errors.Clear();
        this._statusMessage = null;
        try
        {
            var networkErrors = await this.WizardService.SaveStep2NetworkAndMailAsync(
                this._snapshot.NetworkAndMail,
                this._snapshot.IsHostComputer,
                IsVi).ConfigureAwait(true);
            if (networkErrors.Count > 0)
            {
                this._errors.AddRange(networkErrors);
                return;
            }

            // Ensure password field is never retained in memory after saving.
            this._snapshot.NetworkAndMail.SmtpPassword = string.Empty;
            this._snapshot.Checklist = this.LoadChecklistWithHints();
            this._statusMessage = L("Public address and email settings saved.", "Đã lưu địa chỉ công khai và cài đặt email.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this.MoveToStep(4);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task TestSmtpAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._smtpTestResult = null;
        try
        {
            this._smtpTestResult = await this.WizardService
                .TestStep2SmtpAsync(this._snapshot.NetworkAndMail.TestRecipientEmail, IsVi)
                .ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    private static bool IsDefaultServerName(string? name) =>
        HostBrandSettings.IsDefaultServerName(name);

    private async Task RefreshHubLinkAsync()
    {
        if (this._hubBusy)
        {
            return;
        }

        this._hubBusy = true;
        this._hubMessage = null;
        try
        {
            await this.RefreshHubLinkStatusInternalAsync().ConfigureAwait(true);
        }
        finally
        {
            this._hubBusy = false;
        }
    }

    private async Task RefreshHubLinkStatusInternalAsync()
    {
        var status = await this.WizardService.RefreshHubLinkStatusAsync().ConfigureAwait(true);
        this._snapshot.HubLink = status;
        this._snapshot.Seasons.HubLinked = status.IsLinked;
        if (status.IsLinked)
        {
            this.CancelHubPolling();
            this._hubSessionId = null;
            this._hubStartUrl = null;
        }
    }

    private async Task StartHubLinkAsync()
    {
        if (this._hubBusy || !this._snapshot.IsHostComputer)
        {
            return;
        }

        this._hubBusy = true;
        this._hubMessage = null;
        try
        {
            var start = await this.WizardService.StartHubLinkAsync().ConfigureAwait(true);
            if (!start.Started || string.IsNullOrWhiteSpace(start.SessionId) || !IsSafeHttpUrl(start.StartUrl))
            {
                this._hubSessionId = null;
                this._hubStartUrl = null;
                this._hubMessage = IsVi
                    ? (start.ErrorVi ?? "Chưa thể bắt đầu liên kết tài khoản Hub.")
                    : (start.ErrorEn ?? "Could not start Hub account linking.");
                return;
            }

            this._hubSessionId = start.SessionId;
            this._hubStartUrl = start.StartUrl!.Trim();
            this.StartHubPolling(start.SessionId, start.RetryAfterSeconds);
        }
        finally
        {
            this._hubBusy = false;
        }
    }

    private async Task PollHubLinkOnceAsync()
    {
        if (this._hubBusy || string.IsNullOrWhiteSpace(this._hubSessionId))
        {
            return;
        }

        this._hubBusy = true;
        try
        {
            await this.PollAndApplyAsync(this._hubSessionId, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            this._hubBusy = false;
        }
    }

    private async Task UnlinkHubAsync()
    {
        if (this._hubBusy || !this._snapshot.IsHostComputer)
        {
            return;
        }

        this._hubBusy = true;
        this._hubMessage = null;
        try
        {
            var result = await this.WizardService.UnlinkHubLinkAsync().ConfigureAwait(true);
            if (!result.Ok)
            {
                this._hubMessage = IsVi
                    ? (result.ErrorVi ?? "Không thể hủy liên kết lúc này.")
                    : (result.ErrorEn ?? "Could not unlink right now.");
                return;
            }

            this.CancelHubPolling();
            this._hubSessionId = null;
            this._hubStartUrl = null;
            this._snapshot.HubLink = await this.WizardService.RefreshHubLinkStatusAsync().ConfigureAwait(true);
            this._snapshot.Seasons.HubLinked = this._snapshot.HubLink.IsLinked;
        }
        finally
        {
            this._hubBusy = false;
        }
    }

    private void EnablePlayerGoogle()
    {
        this._errors.Clear();
        this._statusMessage = null;
        this._playerGoogleTestResult = null;
        this._snapshot.PlayerGoogle.Enabled = true;
    }

    private async Task SkipPlayerGoogleAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._errors.Clear();
        this._statusMessage = null;
        this._playerGoogleTestResult = null;
        this._snapshot.PlayerGoogle.Enabled = false;
        this._snapshot.PlayerGoogle.ClientId = string.Empty;
        try
        {
            var errors = await this.WizardService
                .SaveStep3PlayerGoogleAsync(this._snapshot.PlayerGoogle, IsVi)
                .ConfigureAwait(true);
            if (errors.Count > 0)
            {
                this._errors.AddRange(errors);
                return;
            }

            this._snapshot.Checklist = this.LoadChecklistWithHints();
            this._statusMessage = L(
                "Player Google sign-in skipped. Players register with account name and password.",
                "Đã bỏ qua đăng nhập Google cho người chơi. Người chơi sẽ đăng ký bằng tên tài khoản và mật khẩu.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SavePlayerGoogleAsync()
    {
        await this.SaveStep4PlayerGoogleAsync(advance: false).ConfigureAwait(true);
    }

    private async Task SaveStep4PlayerGoogleAsync(bool advance)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._errors.Clear();
        this._statusMessage = null;
        try
        {
            var errors = await this.WizardService
                .SaveStep3PlayerGoogleAsync(this._snapshot.PlayerGoogle, IsVi)
                .ConfigureAwait(true);
            if (errors.Count > 0)
            {
                this._errors.AddRange(errors);
                return;
            }

            this._snapshot.Checklist = this.LoadChecklistWithHints();
            this._statusMessage = this._snapshot.PlayerGoogle.Enabled
                ? L("Player Google sign-in Client ID saved.", "Đã lưu Google Client ID cho người chơi.")
                : L("Player Google sign-in preference saved (skipped).", "Đã lưu tùy chọn Google cho người chơi (bỏ qua).");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this.MoveToStep(5);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task TestPlayerGoogleAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._playerGoogleTestResult = null;
        try
        {
            this._playerGoogleTestResult = await this.WizardService.TestStep3PlayerGoogleAsync(
                this._snapshot.PlayerGoogle,
                this._snapshot.NetworkAndMail,
                IsVi).ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task CopyPlayerGoogleTextAsync(string value)
    {
        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", value).ConfigureAwait(true);
            this._playerGoogleCopyMessage = L($"Copied to clipboard: {value}", $"Đã sao chép: {value}");
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException)
        {
            this._playerGoogleCopyMessage = L("Clipboard unavailable here; select and copy the address above.", "Trình duyệt không hỗ trợ bộ nhớ tạm; hãy bôi đen và sao chép địa chỉ ở trên.");
        }
    }

    private SetupWizardChecklistState LoadChecklistWithHints()
    {
        var checklist = this.WizardService.LoadChecklist();
        SetupWizardService.ApplyConfiguredChecklistHints(checklist, this._snapshot.Brand, this._snapshot.NetworkAndMail);
        return checklist;
    }

    private void SaveStep5Safety()
    {
        this._errors.Clear();
        _ = this.WizardService.SaveStep5Safety(reviewed: true);
        this._snapshot.Checklist = this.LoadChecklistWithHints();
        this._statusMessage = L("Safety & backup readiness marked reviewed.", "Đã đánh dấu hoàn tất kiểm tra an toàn & sao lưu.");
        this.ToastService?.ShowSuccess(this._statusMessage);
    }

    private void CompleteAndGoDashboard()
    {
        if (!this.HasSavedCustomServerName)
        {
            this._errors.Clear();
            this._needsCustomServerNameOnFinish = true;
            this._errors.Add(L(
                "Save your own server name in Step 2 before finishing setup (the default 'HenryN Mu Online' cannot be kept).",
                "Hãy lưu tên server riêng ở Bước 2 trước khi hoàn tất thiết lập (không thể giữ tên mặc định 'HenryN Mu Online')."));
            return;
        }

        this._needsCustomServerNameOnFinish = false;

        this._snapshot.Checklist = this.WizardService.CompleteWizard(syncAllCompletedSteps: false);
        this.ToastService?.ShowSuccess(L("Setup is done. Items without a tick are optional; you find them on the Dashboard.", "Đã thiết lập xong. Các mục chưa đánh dấu là tùy chọn, có trên Bảng điều khiển."));
        this.Navigation.NavigateTo(string.Empty);
    }

    private void SkipWizard()
    {
        this._snapshot.Checklist = this.WizardService.SetCurrentStep(this._currentStep);
        this._snapshot.Checklist = this.WizardService.DismissWizard();
        this.Navigation.NavigateTo(string.Empty);
    }

    private void StartHubPolling(string sessionId, int initialRetrySeconds)
    {
        this.CancelHubPolling();
        var cts = new CancellationTokenSource();
        this._hubPollCts = cts;
        _ = this.PollLoopAsync(sessionId, initialRetrySeconds, cts.Token);
    }

    private async Task PollLoopAsync(string sessionId, int retryAfterSeconds, CancellationToken token)
    {
        var waitSeconds = Math.Clamp(retryAfterSeconds, 0, 30);
        for (var attempt = 0; attempt < 40 && !token.IsCancellationRequested; attempt++)
        {
            var delayMs = waitSeconds <= 1 ? 50 : waitSeconds * 1000;
            try
            {
                await Task.Delay(delayMs, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (this._disposed || token.IsCancellationRequested)
            {
                return;
            }

            var poll = await this.PollAndApplyAsync(sessionId, token).ConfigureAwait(false);
            if (poll is null || poll.Status is "linked" or "expired" or "refused" or "invalid" or "replay" or "not_found" or "error")
            {
                return;
            }

            waitSeconds = Math.Clamp(poll.RetryAfterSeconds, 1, 30);
        }
    }

    private async Task<SetupWizardHubLinkPollResult?> PollAndApplyAsync(string sessionId, CancellationToken token)
    {
        try
        {
            var poll = await this.WizardService.PollHubLinkAsync(sessionId, token).ConfigureAwait(false);
            if (this._disposed)
            {
                return poll;
            }

            await this.InvokeAsync(() =>
            {
                if (poll.Status == "linked" && poll.LinkStatus is not null)
                {
                    this._snapshot.HubLink = poll.LinkStatus;
                    this._snapshot.Seasons.HubLinked = poll.LinkStatus.IsLinked;
                    this._hubSessionId = null;
                    this._hubStartUrl = null;
                    this._hubMessage = L("Hub account linked! All 4 seasons are now unlocked.", "Đã liên kết tài khoản Hub! Cả 4 season đã được mở khóa.");
                    this.CancelHubPolling();
                }
                else if (poll.Status == "refused")
                {
                    this._hubSessionId = null;
                    this._hubStartUrl = null;
                    this._hubMessage = IsVi
                        ? (poll.ErrorVi ?? "Yêu cầu liên kết HNMO Hub đã bị từ chối. Hãy thử lại.")
                        : (poll.ErrorEn ?? "The HNMO Hub link request was refused. Please try again.");
                    this.CancelHubPolling();
                }
                else if (poll.Status is "expired" or "invalid" or "replay" or "not_found" or "error")
                {
                    this._hubSessionId = null;
                    this._hubStartUrl = null;
                    this._hubMessage = IsVi
                        ? (poll.ErrorVi ?? "Phiên liên kết đã hết hạn. Hãy thử lại.")
                        : (poll.ErrorEn ?? "The link session expired. Try again.");
                    this.CancelHubPolling();
                }

                this.StateHasChanged();
            }).ConfigureAwait(false);

            return poll;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private void CancelHubPolling()
    {
        var existing = this._hubPollCts;
        this._hubPollCts = null;
        if (existing is not null)
        {
            existing.Cancel();
            existing.Dispose();
        }
    }
}
