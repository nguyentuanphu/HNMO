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
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using QRCoder;

/// <summary>
/// The licence shop (owner, 2026-11-28): the licence in use, the hub's packages, a 14-day trial, and paying by card,
/// PayOS or a bank transfer (VietQR drawn here); the licence arrives and is used without a restart.
/// Shown as "Server plan" (owner, 2026-12-06): a host without a licence is on the Free plan and sees its limits and a
/// small Upgrade button, never "licence", "trial", "renewal" or "expired". The old address /licence opens /server-plan.
/// </summary>
public partial class Licence : ComponentBase, IDisposable
{
    private const string FeatureGateOverrideSection = "hostFeatureGateOverrides";

    private readonly CancellationTokenSource _closing = new();
    private HostSettings? _settings;
    private LicenseStatusInfo? _status;
    private DeveloperHubState _hub = new();
    private HubLicenceCatalogue? _catalogue;
    private HostFeatureGateOverrides _featureGateOverrides = new();
    private bool _hubEnforceFeatureGates;
    private HashSet<string> _featureLinkedAddOnIds = new(StringComparer.OrdinalIgnoreCase);
    private string _overrideAllowText = string.Empty;
    private string _overridePauseText = string.Empty;
    private string _currency = "vnd";
    private string _billing = "year";
    private string? _payUrl;
    private HubBankTransfer? _bank;
    private string? _bankQrSvg;
    private string? _message;
    private bool _messageIsError;
    private bool _busy;
    private string _upgradeTo = string.Empty;
    private string _toMachine = string.Empty;
    private bool _showPlans;
    private string _licenseText = string.Empty;
    private string _requestName = string.Empty;
    private string _requestContact = string.Empty;
    private int? _requestPlayers;
    private string _requestMessage = string.Empty;
    private bool _requestSending;
    private bool _copied;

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

    /// <summary>Gets or sets the host feature-gate override state file path (tests only).</summary>
    internal static Func<string>? FeatureGateStatePathForTests { get; set; }

    /// <summary>Gets a value indicating whether hub feature gates are actively enforced on this host.</summary>
    private bool EffectiveFeatureGatesEnforced => this._hubEnforceFeatureGates && !this._featureGateOverrides.EmergencyKillSwitchAll;

    /// <summary>Gets a value indicating whether the hub is off on this server (tests and offline hosts).</summary>
    private static bool HubOff => DeveloperHub.Url.Length == 0;

    private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private bool Waiting => this._hub.Purchase is not null;

    /// <summary>Gets a value indicating whether the server is on the Free plan (no usable plan file).</summary>
    private bool IsFree => this._status is not { IsValid: true };

    /// <summary>Gets a value indicating whether the paid plans are shown: on a paid plan, while a payment waits, or after "Upgrade".</summary>
    private bool ShowPlans => !this.IsFree || this.Waiting || this._showPlans;

    /// <summary>Gets a value indicating whether the HNMO developer keeps folders to the plan's count on this computer.</summary>
    private bool FolderLimitOn => DeveloperHub.FolderLimitEnforced(DateTime.UtcNow);

    /// <inheritdoc />
    public void Dispose()
    {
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

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string Localized(string en, string vi) => L(en, vi.Length > 0 ? vi : en);

    private static string SeasonText(string season) => season switch
    {
        "s9" => "Season 9",
        "arena" => "Arena",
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
            && (this.EffectiveFeatureGatesEnforced || !this.IsFeatureLinkedAddon(p)));

    private bool IsFeatureLinkedAddon(HubLicencePackage package)
    {
        if (this._featureLinkedAddOnIds.Contains(package.Id))
        {
            return true;
        }

        return string.Equals(package.Addon, "feature", StringComparison.OrdinalIgnoreCase)
            || package.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase);
    }

    private void LoadFeatureGateState()
    {
        this._hubEnforceFeatureGates = false;
        this._featureLinkedAddOnIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(this._hub.PackagesJson))
        {
            try
            {
                if (JsonNode.Parse(this._hub.PackagesJson) is JsonObject root)
                {
                    if (root["enforceFeatureGates"] is JsonValue val && val.TryGetValue<bool>(out var enforced))
                    {
                        this._hubEnforceFeatureGates = enforced;
                    }

                    if (root["packages"] is JsonArray arr)
                    {
                        foreach (var item in arr.OfType<JsonObject>())
                        {
                            var id = item["id"]?.GetValue<string>();
                            var addon = item["addon"]?.GetValue<string>();
                            var hasFeatureKey = item.ContainsKey("featureKey") || item.ContainsKey("featureGate")
                                || string.Equals(addon, "feature", StringComparison.OrdinalIgnoreCase)
                                || (addon?.StartsWith("feature:", StringComparison.OrdinalIgnoreCase) ?? false);
                            if (!string.IsNullOrWhiteSpace(id) && hasFeatureKey)
                            {
                                this._featureLinkedAddOnIds.Add(id);
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Treat malformed/legacy catalogue JSON as enforceFeatureGates = false.
            }
        }

        try
        {
            var path = FeatureGateStatePathForTests?.Invoke() ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            this._featureGateOverrides = HnmoStateStore.Open(path)?.ReadSection<HostFeatureGateOverrides>(FeatureGateOverrideSection, JsonSerializerOptions.Default)
                ?? new HostFeatureGateOverrides();
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            this._featureGateOverrides = new HostFeatureGateOverrides();
        }

        this._overrideAllowText = string.Join(", ", this._featureGateOverrides.AllowFeatures ?? []);
        this._overridePauseText = string.Join(", ", this._featureGateOverrides.PauseFeatures ?? []);
    }

    private async Task SaveFeatureGateOverridesAsync()
    {
        if (this._busy || !await this.AllowedAsync().ConfigureAwait(true))
        {
            return;
        }

        this._featureGateOverrides.AllowFeatures = this._overrideAllowText
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        this._featureGateOverrides.PauseFeatures = this._overridePauseText
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var path = FeatureGateStatePathForTests?.Invoke() ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
        HnmoStateStore.Open(path)?.WriteSection(FeatureGateOverrideSection, this._featureGateOverrides, JsonSerializerOptions.Default);
        this.ToastService.ShowSuccess(L("Saved feature gate overrides.", "Đã lưu cấu hình ghi đè tính năng."));
        this.Say(L("Saved host feature override and pause settings.", "Đã lưu cài đặt ghi đè và tạm ngưng tính năng trên máy này."), error: false);
    }

    internal sealed class HostFeatureGateOverrides
    {
        public bool EmergencyKillSwitchAll { get; set; }

        public List<string> AllowFeatures { get; set; } = [];

        public List<string> PauseFeatures { get; set; } = [];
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

        this.Say(L("Only an administrator can change the server plan.", "Chỉ quản trị viên mới đổi được gói máy chủ."), error: true);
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
                    : L("Enter the other computer's id (on its Server plan page, \"Copy\").", "Hãy nhập mã máy kia (ở trang Gói máy chủ của máy đó, nút \"Copy\")."), error: true);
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

        await this.SettingsService.SaveLicenseFileAsync(this._settings?.LicenseFilePath, content).ConfigureAwait(true);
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

    private void Say(string message, bool error) => (this._message, this._messageIsError) = (message, error);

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
            await this.UseLicenseBytesAsync(ms.ToArray()).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Say(ex.Message, error: true);
        }
    }

    private async Task SaveLicenseTextAsync()
    {
        if (this._settings is null || string.IsNullOrWhiteSpace(this._licenseText))
        {
            return;
        }

        await this.UseLicenseBytesAsync(System.Text.Encoding.UTF8.GetBytes(this._licenseText.Trim())).ConfigureAwait(true);
        if (!this._messageIsError)
        {
            this._licenseText = string.Empty;
        }
    }

    private async Task UseLicenseBytesAsync(byte[] content)
    {
        this.Say(string.Empty, error: false);
        var check = this.SettingsService.CheckLicense(content);
        if (!check.IsValid)
        {
            var (problemEn, problemVi) = ServerPlanText.Problem(check, freeLimitsNow: false);
            this.Say(L($"This plan file can't be used: {problemEn} Nothing was changed.", $"Không dùng được tệp gói này: {problemVi} Chưa thay đổi gì."), error: true);
            return;
        }

        try
        {
            await this.SettingsService.SaveLicenseFileAsync(this._settings!.LicenseFilePath, content).ConfigureAwait(true);
            this._status = this.SettingsService.ApplyLicense(this._settings.LicenseFilePath);
            this.Say(L($"Plan saved and in use: up to {this._status.MaximumPlayers} players at once.", $"Đã lưu và đang dùng gói: tối đa {this._status.MaximumPlayers} người chơi cùng lúc."), error: false);
        }
        catch (Exception ex)
        {
            this.Say(ex.Message, error: true);
        }
    }

    private async Task SaveLicensePathAsync()
    {
        if (this._settings is null)
        {
            return;
        }

        try
        {
            await this.SettingsService.SaveAsync(this._settings, newDatabasePassword: null).ConfigureAwait(true);
            this._status = this.SettingsService.GetLicenseStatus(this._settings.LicenseFilePath);
            this.Say(L("Plan file path saved.", "Đã lưu đường dẫn tệp gói."), error: false);
        }
        catch (Exception ex)
        {
            this.Say(ex.Message, error: true);
        }
    }

    private async Task RequestLicenseAsync()
    {
        if (this._requestSending)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(this._requestName))
        {
            this.Say(L("Write your name or your server's name.", "Hãy ghi tên bạn hoặc tên server."), error: true);
            return;
        }

        this._requestSending = true;
        try
        {
            var (ok, en, vi) = await DeveloperHub.RequestLicenceAsync(this._requestName.Trim(), this._requestContact.Trim(), this._requestPlayers ?? 0, this._requestMessage.Trim()).ConfigureAwait(true);
            this.Say(L(en, vi), error: !ok);
            if (ok)
            {
                this._requestMessage = string.Empty;
            }

            this._hub = DeveloperHub.ReadState();
        }
        finally
        {
            this._requestSending = false;
        }
    }

    private async Task CheckRequestAsync()
    {
        if (this._requestSending)
        {
            return;
        }

        this._requestSending = true;
        try
        {
            var (status, licence) = await DeveloperHub.FetchLicenceAsync().ConfigureAwait(true);
            if (status == "issued" && licence is not null)
            {
                await this.UseLicenseBytesAsync(System.Text.Encoding.UTF8.GetBytes(licence)).ConfigureAwait(true);
            }
            else
            {
                var msg = status switch
                {
                    "declined" => L("The HNMO developer declined the request.", "Nhà phát triển HNMO đã từ chối yêu cầu."),
                    "open" => L("Not issued yet; it comes here by itself once it is.", "Chưa được cấp; khi cấp xong gói sẽ tự về đây."),
                    _ => L("The hub couldn't be asked now; try later.", "Chưa hỏi được hub lúc này; hãy thử lại sau."),
                };
                this.Say(msg, error: false);
            }

            this._hub = DeveloperHub.ReadState();
        }
        finally
        {
            this._requestSending = false;
        }
    }

    private async Task CopyMachineIdAsync()
    {
        if (this._status is null)
        {
            return;
        }

        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._closing.Token, this._status.MachineId).ConfigureAwait(true);
            this._copied = true;
        }
        catch (JSException)
        {
            // no clipboard (an insecure page): the id is on the page to copy by hand
        }
    }
}
