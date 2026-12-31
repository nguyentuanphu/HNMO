// <copyright file="Licence.razor.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using QRCoder;

/// <summary>
/// The licence shop (owner, 2026-11-28): the licence in use, the hub's packages, a 14-day trial, and paying by card,
/// PayOS or a bank transfer (VietQR drawn here); the licence arrives and is used without a restart.
/// Shown as "Server plan" (owner, 2026-12-06): a host without a licence is on the Community plan and sees its limits,
/// never "licence", "trial", "renewal", "expired", prices, or upgrade wording. The old address /licence opens /server-plan.
/// </summary>
public partial class Licence : ComponentBase, IDisposable
{
    // Each press of "Check my plan" runs functions of the hub.
    private static readonly TimeSpan PlanCheckPause = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _closing = new();
    private HostSettings? _settings;
    private LicenseStatusInfo? _status;
    private DeveloperHubState _hub = new();
    private HubLicenceCatalogue? _catalogue;
    private HubFeaturePolicySnapshot _featurePolicy = new();
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");
    private string _currency = "vnd";
    private string _billing = "year";
    private string? _payUrl;
    private HubBankTransfer? _bank;
    private string? _bankQrSvg;
    private string? _message;
    private string? _messageDetail;
    private bool _messageIsError;
    private bool _busy;
    private string _upgradeTo = string.Empty;
    private string _toMachine = string.Empty;
    private bool _requestSending;
    private DateTime _planAskedUtc;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = null!;

    [Inject]
    private AdminPolicyGuard PolicyGuard { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private ILogger<Licence> Logger { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>Gets a value indicating whether this request came directly from the host computer (fails closed when unknown).</summary>
    private bool IsHostComputer =>
        this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext is { } http
        && HostComputerRequest.IsFromHostComputer(http);

    /// <summary>Gets or sets the host local pause state file path (tests only).</summary>
    internal static Func<string>? FeatureGateStatePathForTests { get; set; }

    /// <summary>Gets a value indicating whether the hub is off on this server (tests and offline hosts).</summary>
    private static bool HubOff => DeveloperHub.Url.Length == 0;

    private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private bool Waiting => this._hub.Purchase is not null;

    /// <summary>Gets a value indicating whether the server is on the Community plan (no usable plan file).</summary>
    private bool IsFree => this._status is not { IsValid: true };

    /// <summary>Gets a value indicating whether the paid plans are shown: on a paid plan or while a payment waits.</summary>
    private bool ShowPlans => !this.IsFree || this.Waiting;

    /// <summary>Gets a value indicating whether this computer holds a verified developer-machine exemption from the folder limit.</summary>
    private bool DeveloperMachineExempt => DeveloperHub.IsDeveloperMachineExempt();

    /// <summary>Gets a value indicating whether the HNMO developer keeps folders to the plan's count on this computer.</summary>
    private bool FolderLimitOn => DeveloperHub.FolderLimitEnforced();

    /// <inheritdoc />
    public void Dispose()
    {
        HubFeatureGate.Default.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
        this._closing.Cancel();
        this._closing.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The price as the host reads it: whole đồng, or cents shown as dollars.</summary>
    /// <param name="currency">vnd, aud or usd.</param>
    /// <param name="amount">The amount (đồng, or cents).</param>
    /// <returns>The text.</returns>
    internal static string PriceText(string currency, long amount) => currency switch
    {
        "vnd" => string.Format(CultureInfo.GetCultureInfo("vi-VN"), "{0:N0} ₫", amount),
        "aud" => string.Format(CultureInfo.InvariantCulture, "A${0:0.00}", amount / 100m),
        _ => string.Format(CultureInfo.InvariantCulture, "US${0:0.00}", amount / 100m),
    };

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // The old address (/licence) keeps working and opens the page under its new name.
        if (AdminNavigationPreferences.NormalizeRoute(this.Navigation.ToBaseRelativePath(this.Navigation.Uri)) == "licence")
        {
            this.Navigation.NavigateTo(ServerPlanText.Route, replace: true);
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        HubFeatureGate.Default.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        this.Reload();
        if (HubOff)
        {
            return;
        }

        this._catalogue = await DeveloperHub.GetPackagesAsync().ConfigureAwait(true);
        if (this._catalogue.Packages.Any(p => p.Prices.ContainsKey(this._currency)) is false)
        {
            this._currency = this._catalogue.Packages.SelectMany(p => p.Prices.Keys).FirstOrDefault() ?? "vnd";
        }

        // Opening the page while a licence is awaited asks once (at most every 30 seconds).
        if (this.Waiting)
        {
            await this.CheckNowAsync(fromButton: false).ConfigureAwait(true);
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
        => _ = this.InvokeAsync(() =>
        {
            this.Reload();
            this.StateHasChanged();
        });

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string Localized(string en, string vi) => L(en, vi.Length > 0 ? vi : en);

    private static string SeasonText(string season) => season switch
    {
        "s9" => "Season 9",
        "arena" => "Arena",
        "classic" => "Classic 0.97d",
        _ => "Season 6.3",
    };

    private static string BillingText(HubLicencePackage p) => p.Billing switch
    {
        "month" => L("a month", "một tháng"),
        "year" => L("a year", "một năm"),
        "lifetime" => L("for good", "vĩnh viễn"),
        _ => p.DurationDays is { } days ? L($"{days} days", $"{days} ngày") : L("once", "một lần"),
    };

    private void Reload()
    {
        this._settings = this.SettingsService.Load();
        this._status = this.SettingsService.GetLicenseStatus(this._settings.LicenseFilePath);
        this._hub = DeveloperHub.ReadState();
        this._hubLinkStatus = this.ServiceProvider.GetService<ISeasonAdmissionService>()?.GetLinkStatus()
            ?? this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
            ?? (this.SettingsService.IsHubAccountLinked()
                ? new HostHubLinkStatus(true, null, null, [], null, "Linked")
                : new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
        this.LoadFeatureGateState();
        if (this._hub.Purchase?.Bank is { } bank && this._bank is null)
        {
            this.ShowBank(bank);
        }
    }

    private IEnumerable<HubLicencePackage> Plans() =>
        (this._catalogue?.Packages ?? []).Where(p => p.Kind == "plan" && p.Billing == this._billing && p.Prices.ContainsKey(this._currency));

    private IEnumerable<HubLicencePackage> AddOns() =>
        (this._catalogue?.Packages ?? []).Where(p =>
            p.Kind == "addon"
            && p.Prices.ContainsKey(this._currency)
            && this._featurePolicy.ShouldShowAddon(p));

    private void LoadFeatureGateState()
    {
        this._featurePolicy = HubFeaturePolicyAdapter.Read(this._hub.PackagesJson, FeatureGateStatePathForTests?.Invoke());
    }

    private IReadOnlyList<string> GrandfatheredSeasonNames()
    {
        if (this._settings is not { GrandfatheredMultiSeason: true, VerifiedGrandfatheredSeasons.Count: >= 2 } settings)
        {
            return [];
        }

        var ordered = HnmoSeasonInstance.AllSeasons
            .Select(s => s.Key)
            .Where(settings.VerifiedGrandfatheredSeasons.Contains)
            .Select(SeasonText)
            .ToArray();
        return ordered.Length >= 2
            ? ordered
            : settings.VerifiedGrandfatheredSeasons
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .Select(SeasonText)
                .ToArray();
    }

    /// <summary>The folders this licence can still add (the limit is 50 including the first).</summary>
    private int RemainingFolders => Math.Max(0, DeveloperHub.MaximumFolders - (this._status?.Folders ?? 1));

    /// <summary>Whether a folders package would pass the limit: it is shown but cannot be bought.</summary>
    /// <param name="package">The package.</param>
    /// <returns>True when it adds more folders than can still be added (or adds none that can be read).</returns>
    private bool ExceedsFolders(HubLicencePackage package) => package.Addon == "folders" && (package.AddFolders < 1 || package.AddFolders > this.RemainingFolders);

    /// <summary>What the host reads about the awaited purchase: neutral until the hub confirms, and the review notice.</summary>
    private string? PurchaseStatusText() => this._hub.Purchase?.HubStatus switch
    {
        "needs-review" => L(
            "Your payment was received, but the plan could not be changed automatically (for example the plan changed meanwhile). The HNMO developer will review this order; by default it is refunded by hand. Nothing was added to your plan.",
            "Đã nhận thanh toán nhưng gói chưa tự đổi được (ví dụ gói đã thay đổi trong lúc đó). Nhà phát triển HNMO sẽ xem lại đơn này; mặc định là hoàn tiền thủ công. Gói của bạn chưa được thêm gì."),
        "paid" => L("The hub is confirming your payment.", "Hub đang xác nhận thanh toán của bạn."),
        "awaiting-transfer" => L("Waiting for your transfer to be confirmed by the HNMO developer.", "Đang chờ nhà phát triển HNMO xác nhận chuyển khoản."),
        _ => L("Waiting for the hub to confirm the payment. The plan arrives here by itself.", "Đang chờ hub xác nhận thanh toán. Gói sẽ tự về đây."),
    };

    private IEnumerable<HubLicencePackage> UpgradeTargets() =>
        (this._catalogue?.Packages ?? []).Where(p => p.Kind == "plan" && p.MaxPlayers > (this._status?.MaximumPlayers ?? 0)).GroupBy(p => p.Id).Select(g => g.First());

    private HubLicencePackage? Trial() =>
        this._hub.TrialUsed || this._status?.IsValid == true ? null : this._catalogue?.Packages.FirstOrDefault(p => p.Kind == "trial");

    private IEnumerable<string> Currencies() =>
        (this._catalogue?.Packages ?? []).SelectMany(p => p.Prices.Keys).Distinct().OrderBy(c => c == "vnd" ? 0 : c == "aud" ? 1 : 2);

    private async Task<bool> AllowedAsync()
    {
        if (await this.PolicyGuard.IsAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true))
        {
            return true;
        }

        this.Say(L("Only an administrator can change the server plan.", "Chỉ quản trị viên mới đổi được gói server."), error: true);
        return false;
    }

    private async Task BuyAsync(HubLicencePackage package, string provider)
    {
        if (this._busy || !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        this._busy = true;
        try
        {
            var currency = provider == "bank" ? "vnd" : this._currency;
            var upgradeTo = package.Addon == "upgrade" ? this._upgradeTo : null;
            var toMachine = package.Addon is "move" or "second-machine" ? this._toMachine.Trim() : null;
            if ((package.Addon == "upgrade" && string.IsNullOrEmpty(upgradeTo))
                || (package.Addon is "move" or "second-machine" && (toMachine is not { Length: >= 8 and <= 64 } || !toMachine.All(char.IsAsciiLetterOrDigit))))
            {
                this.Say(package.Addon == "upgrade"
                    ? L("Pick the package to move up to.", "Hãy chọn gói muốn nâng lên.")
                    : L("Enter the other computer's id (shown on its Server plan page).", "Hãy nhập mã máy kia (ghi ở trang Gói server của máy đó)."), error: true);
                return;
            }

            if (this.ExceedsFolders(package))
            {
                this.Say(L($"This plan can add {this.RemainingFolders} more folder(s) at most (the limit is {DeveloperHub.MaximumFolders}); this package adds {package.AddFolders}.", $"Gói này chỉ thêm được tối đa {this.RemainingFolders} folder nữa (giới hạn {DeveloperHub.MaximumFolders}); gói này thêm {package.AddFolders}."), error: true);
                return;
            }

            var checkout = await DeveloperHub.StartCheckoutAsync(package.Id, currency, provider, this._hub.HostName, this._hub.HostContact, upgradeTo, toMachine).ConfigureAwait(true);
            this.Say(L(checkout.En, checkout.Vi), error: !checkout.Started);
            this._payUrl = checkout.Url;
            if (checkout.Bank is { } bank)
            {
                this.ShowBank(bank);
            }

            if (checkout.Url is { } url)
            {
                await this.JsRuntime.InvokeVoidAsync("open", this._closing.Token, url, "_blank", "noopener").ConfigureAwait(true);
            }
        }
        catch (JSException ex)
        {
            // A blocked pop-up: the link on the page still opens it.
            this.Logger.LogDebug(ex, "The payment page couldn't be opened in a new tab.");
        }
        finally
        {
            this._busy = false;
            this._hub = DeveloperHub.ReadState();
        }
    }

    private async Task StartTrialAsync()
    {
        if (this._busy || !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        this._busy = true;
        try
        {
            var (licence, en, vi) = await DeveloperHub.StartTrialAsync(this._hub.HostName, this._hub.HostContact).ConfigureAwait(true);
            if (licence is null)
            {
                this.Say(L(en, vi), error: true);
            }
            else if (!DeveloperHub.MayReplace(DeveloperHub.LicenceFile, licence))
            {
                this.Say(L("This server already has an active plan that covers this trial.", "Server này đã có gói đang hoạt động bao gồm gói dùng thử này."), error: false);
            }
            else
            {
                await this.UseAsync(licence).ConfigureAwait(true);
            }
        }
        finally
        {
            this._busy = false;
            this.Reload();
        }
    }

    private async Task CheckNowAsync(bool fromButton)
    {
        if (fromButton && !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        var licence = await DeveloperHub.CheckPurchaseNowAsync(DateTime.UtcNow).ConfigureAwait(true);
        if (licence is not null)
        {
            // The waiting ends only after the licence is installed; an older or repeated one is not installed over the one in use.
            if (!DeveloperHub.MayReplace(DeveloperHub.LicenceFile, licence) || await this.UseAsync(licence).ConfigureAwait(true))
            {
                DeveloperHub.CompletePurchase();
            }
        }
        else if (fromButton)
        {
            this.Say(L("Not here yet. HNMO keeps checking by itself; you can close this page.", "Chưa về. HNMO vẫn tự kiểm tra; anh/chị có thể đóng trang này."), error: false);
        }

        this.Reload();
    }

    private void CancelWait()
    {
        DeveloperHub.StopWaiting();
        (this._payUrl, this._bank, this._bankQrSvg) = (null, null, null);
        this.Reload();
    }

    private async Task RefreshPackagesAsync()
    {
        this._catalogue = await DeveloperHub.GetPackagesAsync(force: true).ConfigureAwait(true);
    }

    private async Task<bool> UseAsync(string licence)
    {
        var content = System.Text.Encoding.UTF8.GetBytes(licence);
        var check = this.SettingsService.CheckLicense(content);
        if (!check.IsValid)
        {
            var (problemEn, problemVi) = ServerPlanText.Problem(check, freeLimitsNow: false);
            this.Say(L(problemEn, problemVi), error: true);
            return false;
        }

        await this.SettingsService.SaveLicenseAsync(content).ConfigureAwait(true);
        this._status = this.SettingsService.ApplyLicense(this._settings?.LicenseFilePath);
        (this._payUrl, this._bank, this._bankQrSvg) = (null, null, null);
        this.ToastService.ShowSuccess(L($"The plan is in use: up to {this._status.MaximumPlayers} players at once.", $"Gói đang được dùng: tối đa {this._status.MaximumPlayers} người chơi cùng lúc."));
        this.Say(L("The plan arrived and is in use. No restart is needed.", "Gói đã về và đang được dùng. Không cần khởi động lại."), error: false);
        return true;
    }

    private void ShowBank(HubBankTransfer bank)
    {
        this._bank = bank;
        var payload = VietQr.BuildPayload(bank.Bin, bank.Account, bank.AccountName, bank.Amount, bank.Note);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        this._bankQrSvg = new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
    }

    private async Task CopyAsync(string text)
    {
        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._closing.Token, text).ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Copied.", "Đã copy."));
        }
        catch (JSException)
        {
            this.Say(text, error: false);
        }
    }

    private void Say(string message, bool error, string? detail = null) =>
        (this._message, this._messageIsError, this._messageDetail) = (message, error, detail);

    private void SayError(Exception ex)
    {
        this.Logger.LogError(ex, "Licence operation failed.");
        var scrubbed = this.SafeErrorMessage(ex);
        var detail = this.IsHostComputer && !string.Equals(ex.Message, scrubbed, StringComparison.Ordinal)
            ? ex.Message
            : null;
        this.Say(scrubbed, error: true, detail);
    }

    private string SafeErrorMessage(Exception ex)
    {
        var serverDir = AppContext.BaseDirectory;
        var installFolder = Path.GetFullPath(Path.Combine(serverDir, ".."));
        return FolderSeatStatus.ScrubPaths(
            ex.Message,
            this._settings?.LicenseFilePath,
            this._status?.ResolvedPath,
            this.SettingsService.SettingsFilePath,
            Path.Combine(serverDir, HNMO.Integrity.PlayerLicense.FileName),
            Path.Combine(installFolder, HNMO.Integrity.PlayerLicense.FileName));
    }

    private async Task UseLicenseBytesAsync(byte[] content)
    {
        this.Say(string.Empty, error: false);
        var check = this.SettingsService.CheckLicense(content);
        if (!check.IsValid)
        {
            var (problemEn, problemVi) = ServerPlanText.Problem(check, freeLimitsNow: false);
            this.Say(L($"This plan can't be used: {problemEn} Nothing was changed.", $"Không dùng được gói này: {problemVi} Chưa thay đổi gì."), error: true);
            return;
        }

        try
        {
            await this.SettingsService.SaveLicenseAsync(content).ConfigureAwait(true);
            this._status = this.SettingsService.ApplyLicense(this._settings?.LicenseFilePath);
            this.Say(L($"Plan saved and in use: up to {this._status.MaximumPlayers} players at once.", $"Đã lưu và đang dùng gói: tối đa {this._status.MaximumPlayers} người chơi cùng lúc."), error: false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed saving or applying plan file.");
            this.SayError(ex);
        }
    }

    /// <summary>Gets a value indicating whether the server is linked, but the hub gave it no sign-in of its own.</summary>
    private bool SignInMissing => this._hubLinkStatus.IsLinked && DeveloperHub.IsAccountSignInMissing(this._hub);

    private static string RequestText(DeveloperHubRequest request)
    {
        var sent = HostSettings.ConvertFromUtc(request.SentUtc).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        return request.Status switch
        {
            "open" => L($"Asked on {sent}. Waiting for the HNMO developer; the plan arrives here by itself.", $"Đã xin lúc {sent}. Đang chờ nhà phát triển HNMO; gói sẽ tự về đây."),
            "issued" => L($"The plan asked for on {sent} was given.", $"Gói xin lúc {sent} đã được cấp."),
            "declined" => L($"The request of {sent} was declined.", $"Yêu cầu lúc {sent} đã bị từ chối."),
            _ => L($"Asked on {sent}.", $"Đã xin lúc {sent}."),
        };
    }

    private async Task RequestLicenseAsync()
    {
        if (this._requestSending || !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        this._requestSending = true;
        try
        {
            var (ok, en, vi) = await DeveloperHub.RequestLicenceForAccountAsync().ConfigureAwait(true);
            this.Say(L(en, vi), error: !ok);
        }
        finally
        {
            this._requestSending = false;
            this.Reload();
        }
    }

    /// <summary>Whether the button which asks the hub now can bring anything: not with the hub off or an ended sign-in.</summary>
    private bool CanCheckPlan => !HubOff && (!this._hubLinkStatus.IsLinked || !DeveloperHub.IsAccountSignInNeeded(this._hub) || this.SignInMissing);

    /// <summary>Asks for the answer to an open request, for a plan given to this server without a request, and for its switches.</summary>
    private async Task CheckRequestAsync()
    {
        if (this._requestSending || !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        // Also while a purchase waits (a transfer: for days) the developer may have given a plan meanwhile.
        var isPurchaseAsked = this.Waiting;
        if (isPurchaseAsked)
        {
            await this.CheckNowAsync(fromButton: true).ConfigureAwait(true);
            if (!this.Waiting)
            {
                return;
            }
        }

        if (DateTime.UtcNow - this._planAskedUtc < PlanCheckPause)
        {
            this.Say(L("The HNMO Hub was asked just now. Wait a few seconds before you press again.", "Vừa hỏi HNMO Hub xong. Đợi vài giây rồi hãy bấm lại."), error: false);
            return;
        }

        this._planAskedUtc = DateTime.UtcNow;
        this._requestSending = true;
        try
        {
            var (status, licence) = isPurchaseAsked ? (string.Empty, null) : await DeveloperHub.FetchLicenceAsync().ConfigureAwait(true);
            if (status == "issued" && licence is not null)
            {
                await this.UseLicenseBytesAsync(System.Text.Encoding.UTF8.GetBytes(licence)).ConfigureAwait(true);
                return;
            }

            // Without a sign-in only the answer to a request can be fetched; the page says so.
            var answer = this.SignInMissing || !this._hubLinkStatus.IsLinked ? null : await DeveloperHub.FetchGivenLicenceAsync(DateTime.UtcNow).ConfigureAwait(true);
            if (answer?.Licence is { } given)
            {
                var content = System.Text.Encoding.UTF8.GetBytes(given);
                if (this._status is { } current && DeveloperHub.KeepsLicenceInUse(current, this.SettingsService.CheckLicense(content), given))
                {
                    this.Say(L("The plan in use gives more than the one on the HNMO Hub, so it stays.", "Gói đang dùng nhiều hơn gói trên HNMO Hub, nên được giữ nguyên."), error: false);
                    return;
                }

                await this.UseLicenseBytesAsync(content).ConfigureAwait(true);
                return;
            }

            if (answer?.Outcome == GivenLicenceOutcome.SignInEnded)
            {
                this.Say(L("The sign-in with the HNMO Hub has ended. Sign in with Google or e-mail again; after that plans arrive by themselves as before.", "Phiên đăng nhập HNMO Hub đã hết. Hãy đăng nhập lại bằng Google hoặc email; sau đó gói lại tự về như trước."), error: true);
                return;
            }

            if (answer?.Outcome == GivenLicenceOutcome.NotAnswered && status is not "declined")
            {
                this.Say(L("The HNMO Hub couldn't be asked now. The server tries again by itself; a plan in use goes on.", "Hiện chưa hỏi được HNMO Hub. Server sẽ tự thử lại; gói đang dùng vẫn chạy tiếp."), error: true);
                return;
            }

            if (isPurchaseAsked)
            {
                // What the page said about the purchase stays.
                return;
            }

            this.Say(
                status switch
                {
                    "declined" => L("The HNMO developer declined the request.", "Nhà phát triển HNMO đã từ chối yêu cầu."),
                    "open" => L("Not given yet; the plan arrives here by itself once it is.", "Chưa được cấp; khi cấp xong gói sẽ tự về đây."),
                    _ when !this._hubLinkStatus.IsLinked => L("Asked the HNMO Hub. This server has no Google or e-mail account yet, so a plan can only arrive after you sign in below.", "Đã hỏi HNMO Hub. Server này chưa có tài khoản Google hoặc email, nên gói chỉ về được sau khi bạn đăng nhập ở bên dưới."),
                    _ => L("There is no new plan for this server right now.", "Hiện chưa có gói mới cho server này."),
                },
                error: false);
        }
        finally
        {
            // The functions the developer switched on or off for this server come with the same press.
            await DeveloperHub.FetchHostPolicyAsync(DateTime.UtcNow).ConfigureAwait(true);
            this._requestSending = false;
            this.Reload();
        }
    }
}
