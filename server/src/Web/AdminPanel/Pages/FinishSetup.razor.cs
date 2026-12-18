// <copyright file="FinishSetup.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

/// <summary>
/// Post-login 5-step Finish Setup Wizard (<c>/finish-setup</c>) covering Brand &amp; Identity,
/// Public Address &amp; Outbound Email, Hub Account Link &amp; 4-Season Picker, Payments/VietQR/VIP,
/// and Checklist Synchronization.
/// </summary>
public partial class FinishSetup : ComponentBase, IDisposable
{
    private readonly List<string> _errors = [];
    private SetupWizardSnapshot _snapshot = new();
    private ISetupWizardService? _wizardService;
    private CancellationTokenSource? _hubPollCts;
    private int _currentStep = 1;
    private bool _loading = true;
    private bool _busy;
    private bool _hubBusy;
    private string? _hubSessionId;
    private string? _hubStartUrl;
    private string? _hubMessage;
    private string? _statusMessage;
    private SetupWizardSmtpTestResult? _smtpTestResult;
    private SetupWizardPlayerGoogleTestResult? _playerGoogleTestResult;
    private string? _playerGoogleCopyMessage;
    private bool _disposed;

    /// <summary>Gets or sets an optional 1-based step override from the query string.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "step")]
    public int? StepQuery { get; set; }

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

    private SetupWizardPlayerGoogleOAuthEndpoints PlayerGoogleEndpoints =>
        this.WizardService.ComputePlayerGoogleOAuthEndpoints(
            this._snapshot.NetworkAndMail.PublicAddress,
            this._snapshot.NetworkAndMail.WebPort);

    private string PageHelpText => L(
        "Finish setting up your HNMO server step by step after database initialization. Configure your server brand, public web address and outbound SMTP email, choose who can play (link your Google / HNMO Hub account to unlock all 4 seasons on the Free plan and optionally add your own Google OAuth Client ID for player sign-up), set up VietQR bank top-ups and VIP tiers, and sync everything with your Dashboard checklist. You can skip and resume from the Dashboard at any time.",
        "Hoàn tất thiết lập máy chủ HNMO từng bước sau khi khởi tạo cơ sở dữ liệu. Cấu hình thương hiệu máy chủ, địa chỉ web công khai và email SMTP, chọn ai có thể chơi (liên kết tài khoản Google / HNMO Hub để mở khóa cả 4 mùa giải ở gói Miễn phí và tùy chọn thêm Google OAuth Client ID riêng cho người chơi), bật nạp ngân hàng VietQR và gói VIP, đồng bộ với danh sách kiểm tra trên Bảng điều khiển. Bạn có thể bỏ qua và tiếp tục bất cứ lúc nào.");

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
            var isHostComputer = accessor is null || HostComputerRequest.IsFromHostComputer(accessor.HttpContext);
            this._snapshot = await this.WizardService.LoadAsync(isHostComputer).ConfigureAwait(true);

            var initialStep = this.StepQuery is >= 1 and <= 5
                ? this.StepQuery.Value
                : Math.Clamp(this._snapshot.Checklist.CurrentStep, 1, 5);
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
        1 => L("1. Brand & Identity", "1. Thương hiệu & Nhận diện"),
        2 => L("2. Web Address & Email", "2. Địa chỉ Web & Email"),
        3 => L("3. Who can play", "3. Ai có thể chơi"),
        4 => L("4. Payments, Bank QR & VIP", "4. Thanh toán, VietQR & VIP"),
        _ => L("5. Finish & Sync", "5. Hoàn tất & Đồng bộ"),
    };

    private void GoToStep(int step)
    {
        this._errors.Clear();
        this._statusMessage = null;
        this._currentStep = Math.Clamp(step, 1, 5);
        this._snapshot.Checklist = this.WizardService.SetCurrentStep(this._currentStep);
    }

    private async Task SaveStep1Async(bool advance)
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
            var errors = await this.WizardService.SaveStep1BrandAsync(this._snapshot.Brand, IsVi).ConfigureAwait(true);
            if (errors.Count > 0)
            {
                this._errors.AddRange(errors);
                return;
            }

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = L("Brand & Identity saved.", "Đã lưu Thương hiệu & Nhận diện.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this._currentStep = 2;
                this._snapshot.Checklist = this.WizardService.SetCurrentStep(2);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SaveStep2Async(bool advance)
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
            var errors = await this.WizardService.SaveStep2NetworkAndMailAsync(
                this._snapshot.NetworkAndMail,
                this._snapshot.IsHostComputer,
                IsVi).ConfigureAwait(true);
            if (errors.Count > 0)
            {
                this._errors.AddRange(errors);
                return;
            }

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = L("Public address & outbound email saved.", "Đã lưu địa chỉ công khai & email gửi đi.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this._currentStep = 3;
                this._snapshot.Checklist = this.WizardService.SetCurrentStep(3);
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
        finally
        {
            this._hubBusy = false;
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
            if (!start.Started || string.IsNullOrWhiteSpace(start.SessionId) || string.IsNullOrWhiteSpace(start.StartUrl))
            {
                this._hubMessage = IsVi
                    ? (start.ErrorVi ?? "Chưa thể bắt đầu liên kết tài khoản Hub.")
                    : (start.ErrorEn ?? "Could not start Hub account linking.");
                return;
            }

            this._hubSessionId = start.SessionId;
            this._hubStartUrl = start.StartUrl;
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

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = L(
                "Player Google sign-up skipped. Players register with account name and password.",
                "Đã bỏ qua đăng ký Google cho người chơi. Người chơi sẽ đăng ký bằng tên tài khoản và mật khẩu.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SavePlayerGoogleAsync()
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

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = L("Player Google sign-up Client ID saved.", "Đã lưu Google Client ID cho người chơi.");
            this.ToastService?.ShowSuccess(this._statusMessage);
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

    private async Task SaveStep3Async(bool advance)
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

            var googleErrors = await this.WizardService.SaveStep3PlayerGoogleAsync(
                this._snapshot.PlayerGoogle,
                IsVi).ConfigureAwait(true);
            if (googleErrors.Count > 0)
            {
                this._errors.AddRange(googleErrors);
                return;
            }

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = this._snapshot.IsHostComputer
                ? L("Who can play & season selections saved.", "Đã lưu tùy chọn Ai có thể chơi & các mùa giải.")
                : L("Player Google sign-up settings saved.", "Đã lưu cài đặt đăng ký Google cho người chơi.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this._currentStep = 4;
                this._snapshot.Checklist = this.WizardService.SetCurrentStep(4);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private void RefreshQrPreview()
    {
        this.WizardService.RefreshVietQrPreview(this._snapshot.Payments);
    }

    private async Task SaveStep4Async(bool advance)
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
            var errors = await this.WizardService.SaveStep4PaymentsAsync(this._snapshot.Payments, IsVi).ConfigureAwait(true);
            if (errors.Count > 0)
            {
                this._errors.AddRange(errors);
                return;
            }

            this._snapshot.Checklist = this.WizardService.LoadChecklist();
            this._statusMessage = L("Payments, VietQR & VIP settings saved.", "Đã lưu cài đặt Thanh toán, VietQR & VIP.");
            this.ToastService?.ShowSuccess(this._statusMessage);
            if (advance)
            {
                this._currentStep = 5;
                this._snapshot.Checklist = this.WizardService.SetCurrentStep(5);
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private void CompleteAndGoDashboard()
    {
        this._snapshot.Checklist = this.WizardService.CompleteWizard(syncAllCompletedSteps: true);
        this.ToastService?.ShowSuccess(L("Setup completed and synced with Dashboard.", "Đã hoàn tất thiết lập và đồng bộ với Bảng điều khiển."));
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
            if (poll is null || poll.Status is "linked" or "expired" or "error")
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
                    this._hubMessage = L("Hub account linked! All 4 seasons are now unlocked.", "Đã liên kết tài khoản Hub! Cả 4 mùa giải đã được mở khóa.");
                    this.CancelHubPolling();
                }
                else if (poll.Status is "expired" or "error")
                {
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
