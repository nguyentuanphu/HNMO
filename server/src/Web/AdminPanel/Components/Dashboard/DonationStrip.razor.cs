// <copyright file="DonationStrip.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Dashboard;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using QRCoder;

/// <summary>
/// Non-dismissible host donation strip at the top of the Admin Dashboard (<c>i308</c>).
/// Shown whenever the HNMO hub enables it with at least one method, across all 4 realms.
/// </summary>
public partial class DonationStrip : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    private bool _disposed;
    private HubDonateSettings? _donate;
    private bool _screenOpen;
    private bool _busy;
    private bool _customSelected;
    private long _selectedAmount = 50_000;
    private long _activeAmount;
    private string _customAmountText = "50000";
    private string? _activeProvider;
    private HubCheckout? _checkout;
    private string? _qrSvg;
    private string? _safeCheckoutUrl;
    private string? _errorMessage;
    private string? _manualCopyText;
    private string? _pendingIdempotencyKey;
    private string? _pendingIdempotencyProvider;
    private long _pendingIdempotencyAmount;

    private enum AmountValidationStatus
    {
        Valid,
        BlankOrInvalid,
        BelowMinimum,
        AboveMaximum,
    }

    /// <summary>Gets or sets the optional catalogue loader used by tests.</summary>
    [Parameter]
    public Func<Task<HubLicenceCatalogue>>? LoadCatalogueAsync { get; set; }

    /// <summary>Gets or sets the optional checkout starter used by tests.</summary>
    [Parameter]
    public Func<long, string, string, string, Task<HubCheckout>>? StartCheckoutAsync { get; set; }

    private static bool IsVi
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private long MinCardVnd => this._donate?.EffectiveMinCardVnd ?? DeveloperHub.DefaultMinimumCardDonateVnd;

    private bool IsStripeBelowMinimum
    {
        get
        {
            var status = this.ValidateSelectedAmount(out var amount);
            return status is AmountValidationStatus.BelowMinimum or AmountValidationStatus.BlankOrInvalid
                || (status == AmountValidationStatus.Valid && amount < this.MinCardVnd);
        }
    }

    private bool HasRenderableCheckout => this._activeProvider switch
    {
        "payos" => !string.IsNullOrEmpty(this._qrSvg) || !string.IsNullOrEmpty(this._safeCheckoutUrl),
        "bank" => this._checkout?.Bank is not null,
        "stripe" => !string.IsNullOrEmpty(this._safeCheckoutUrl),
        _ => false,
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._closing.Cancel();
        this._closing.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || this._disposed || this._closing.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var loader = this.LoadCatalogueAsync ?? (() => DeveloperHub.GetPackagesAsync());
            var catalogue = await loader().ConfigureAwait(true);
            if (this._disposed || this._closing.IsCancellationRequested)
            {
                return;
            }

            if (!catalogue.Ok || catalogue.Donate is not { ShowStrip: true } donate)
            {
                this._donate = null;
                return;
            }

            this._donate = donate;
            if (donate.Amounts.Count > 0)
            {
                this._selectedAmount = donate.Amounts[0];
                this._customSelected = false;
            }
            else
            {
                this._customSelected = true;
                this._customAmountText = "50000";
            }

            this.StateHasChanged();
        }
        catch (Exception)
        {
            // Hide the strip whenever the hub cannot be reached.
            if (!this._disposed)
            {
                this._donate = null;
            }
        }
    }

    private static string L(string en, string vi)
        => IsVi ? vi : en;

    private static string FormatVndEn(long amount)
        => string.Format(CultureInfo.InvariantCulture, "{0:N0} VND", amount);

    private static string FormatVndVi(long amount)
        => FormatVndEn(amount).Replace(',', '.');

    private static string FormatVnd(long amount)
        => IsVi ? FormatVndVi(amount) : FormatVndEn(amount);

    private static string FormatOtherAmountTooltip()
        => L(
            $"Enter another amount (minimum {FormatVndEn(DeveloperHub.MinimumDonateVnd)})",
            $"Nhập số tiền khác (tối thiểu {FormatVndVi(DeveloperHub.MinimumDonateVnd)})");

    private static string FormatOtherAmountLabel()
        => L(
            $"Other amount (minimum {FormatVndEn(DeveloperHub.MinimumDonateVnd)})",
            $"Số tiền khác (tối thiểu {FormatVndVi(DeveloperHub.MinimumDonateVnd)})");

    private static string FormatMinAmountError(long minVnd)
        => L($"Enter an amount of at least {FormatVndEn(minVnd)}.", $"Hãy nhập số tiền từ {FormatVndVi(minVnd)} trở lên.");

    private static string FormatMaxAmountError(long maxVnd)
        => L($"Enter an amount of at most {FormatVndEn(maxVnd)}.", $"Hãy nhập số tiền tối đa {FormatVndVi(maxVnd)}.");

    private static string FormatInvalidAmountError(long minVnd, long maxVnd)
        => L(
            $"Enter a whole VND amount between {FormatVndEn(minVnd)} and {FormatVndEn(maxVnd)}.",
            $"Hãy nhập số tiền nguyên từ {FormatVndVi(minVnd)} đến {FormatVndVi(maxVnd)}.");

    private static string FormatCardMinimumNote(long minCardVnd)
        => L(
            $"Card, Apple Pay, and Google Pay require at least {FormatVndEn(minCardVnd)}.",
            $"Thẻ, Apple Pay và Google Pay yêu cầu tối thiểu {FormatVndVi(minCardVnd)}.");

    private static string? TryRenderQrSvg(string? rawQrPayload)
    {
        if (!DeveloperHub.TryNormalizeDonationQrPayload(rawQrPayload, out var payload))
        {
            return null;
        }

        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
            return new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
        }
        catch (Exception ex) when (ex is QRCoder.Exceptions.DataTooLongException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private void ClearCheckoutState()
    {
        this._checkout = null;
        this._qrSvg = null;
        this._safeCheckoutUrl = null;
        this._activeProvider = null;
        this._activeAmount = 0;
        this._errorMessage = null;
        this._manualCopyText = null;
        this._pendingIdempotencyKey = null;
        this._pendingIdempotencyProvider = null;
        this._pendingIdempotencyAmount = 0;
    }

    private void OpenScreen()
    {
        this._screenOpen = true;
        this._errorMessage = null;
        this._manualCopyText = null;
    }

    private void CloseScreen()
    {
        // Only closes the modal; the top strip stays visible and never hides by itself.
        this._screenOpen = false;
        this._manualCopyText = null;
        this._pendingIdempotencyKey = null;
        this._pendingIdempotencyProvider = null;
        this._pendingIdempotencyAmount = 0;
    }

    private void SelectAmount(long amount)
    {
        this._customSelected = false;
        this._selectedAmount = amount;
        this.ClearCheckoutState();
    }

    private void SelectCustom()
    {
        this._customSelected = true;
        this.ClearCheckoutState();
    }

    private void OnCustomAmountChanged(ChangeEventArgs e)
    {
        var next = e.Value?.ToString() ?? string.Empty;
        if (!string.Equals(this._customAmountText, next, StringComparison.Ordinal))
        {
            this._customAmountText = next;
            this.ClearCheckoutState();
        }
    }

    private AmountValidationStatus ValidateSelectedAmount(out long amount)
    {
        if (!this._customSelected)
        {
            amount = this._selectedAmount;
            if (amount < DeveloperHub.MinimumDonateVnd)
            {
                return AmountValidationStatus.BelowMinimum;
            }

            if (amount > DeveloperHub.MaximumDonateVnd)
            {
                return AmountValidationStatus.AboveMaximum;
            }

            return AmountValidationStatus.Valid;
        }

        var raw = this._customAmountText?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            amount = 0;
            return AmountValidationStatus.BlankOrInvalid;
        }

        if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
        {
            amount = 0;
            var withoutPlus = raw.TrimStart('+');
            if (withoutPlus.Length > 0 && withoutPlus.All(char.IsAsciiDigit))
            {
                return AmountValidationStatus.AboveMaximum;
            }

            if (raw.StartsWith('-') && raw.Length > 1 && raw[1..].All(char.IsAsciiDigit))
            {
                return AmountValidationStatus.BelowMinimum;
            }

            return AmountValidationStatus.BlankOrInvalid;
        }

        amount = parsed;
        if (parsed < DeveloperHub.MinimumDonateVnd)
        {
            return AmountValidationStatus.BelowMinimum;
        }

        if (parsed > DeveloperHub.MaximumDonateVnd)
        {
            return AmountValidationStatus.AboveMaximum;
        }

        return AmountValidationStatus.Valid;
    }

    private string GetOrCreateIdempotencyKey(string provider, long amount)
    {
        if (this._pendingIdempotencyKey is { Length: > 0 } existing
            && string.Equals(this._pendingIdempotencyProvider, provider, StringComparison.Ordinal)
            && this._pendingIdempotencyAmount == amount)
        {
            return existing;
        }

        var created = Guid.NewGuid().ToString("N");
        this._pendingIdempotencyKey = created;
        this._pendingIdempotencyProvider = provider;
        this._pendingIdempotencyAmount = amount;
        return created;
    }

    private async Task StartProviderAsync(string provider)
    {
        if (this._disposed || this._busy || this._donate is not { ShowStrip: true })
        {
            return;
        }

        var cancellationToken = this._closing.Token;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (provider is not ("payos" or "bank" or "stripe"))
        {
            this.ClearCheckoutState();
            this._errorMessage = L("Unsupported donation method.", "Phương thức ủng hộ không hợp lệ.");
            return;
        }

        var amountStatus = this.ValidateSelectedAmount(out var selectedAmount);
        if (amountStatus != AmountValidationStatus.Valid)
        {
            this.ClearCheckoutState();
            this._errorMessage = amountStatus switch
            {
                AmountValidationStatus.BelowMinimum => FormatMinAmountError(provider == "stripe" ? this.MinCardVnd : DeveloperHub.MinimumDonateVnd),
                AmountValidationStatus.AboveMaximum => FormatMaxAmountError(DeveloperHub.MaximumDonateVnd),
                _ => FormatInvalidAmountError(DeveloperHub.MinimumDonateVnd, DeveloperHub.MaximumDonateVnd),
            };
            return;
        }

        if (provider == "stripe" && selectedAmount < this.MinCardVnd)
        {
            this.ClearCheckoutState();
            this._errorMessage = FormatMinAmountError(this.MinCardVnd);
            return;
        }

        var idempotencyKey = this.GetOrCreateIdempotencyKey(provider, selectedAmount);
        this._busy = true;
        this._errorMessage = null;
        this._manualCopyText = null;
        this._checkout = null;
        this._qrSvg = null;
        this._safeCheckoutUrl = null;
        this._activeProvider = null;
        this._activeAmount = 0;

        try
        {
            var hubState = DeveloperHub.ReadState();
            var result = this.StartCheckoutAsync is { } customStarter
                ? await customStarter(selectedAmount, provider, hubState.HostName, hubState.HostContact).ConfigureAwait(true)
                : await DeveloperHub.StartDonationCheckoutAsync(selectedAmount, provider, hubState.HostName, hubState.HostContact, idempotencyKey: idempotencyKey).ConfigureAwait(true);
            if (this._disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (!result.Started)
            {
                this._errorMessage = L(result.En, result.Vi);
                return;
            }

            if (provider == "payos")
            {
                var qrSvg = TryRenderQrSvg(result.QrCode);
                var hasSafeUrl = DeveloperHub.TryValidateDonationCheckoutUrl(result.Url, "payos", out var safePayosUrl);
                if (string.IsNullOrEmpty(qrSvg) && !hasSafeUrl)
                {
                    this._errorMessage = L("The hub gave no valid payment page.", "Hub không trả trang thanh toán hợp lệ.");
                    return;
                }

                this._qrSvg = qrSvg;
                this._safeCheckoutUrl = hasSafeUrl ? safePayosUrl : null;
                this._checkout = result;
                this._activeProvider = "payos";
                this._activeAmount = selectedAmount;
                this._pendingIdempotencyKey = null;
            }
            else if (provider == "bank")
            {
                if (result.Bank is not { } bank
                    || bank.Amount != selectedAmount
                    || bank.Amount < DeveloperHub.MinimumDonateVnd
                    || bank.Amount > DeveloperHub.MaximumDonateVnd
                    || string.IsNullOrWhiteSpace(bank.Account)
                    || string.IsNullOrWhiteSpace(bank.Note))
                {
                    this._errorMessage = L("The hub returned invalid bank transfer details.", "Hub trả thông tin chuyển khoản không hợp lệ.");
                    return;
                }

                this._checkout = result;
                this._activeProvider = "bank";
                this._activeAmount = selectedAmount;
                this._pendingIdempotencyKey = null;
            }
            else
            {
                if (!DeveloperHub.TryValidateDonationCheckoutUrl(result.Url, "stripe", out var safeStripeUrl))
                {
                    this._errorMessage = L("The hub gave no valid payment page.", "Hub không trả trang thanh toán hợp lệ.");
                    return;
                }

                this._safeCheckoutUrl = safeStripeUrl;
                this._checkout = result;
                this._activeProvider = "stripe";
                this._activeAmount = selectedAmount;
                this._pendingIdempotencyKey = null;

                if (!this._disposed && !cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await this.JsRuntime.InvokeVoidAsync("open", cancellationToken, safeStripeUrl, "_blank", "noopener").ConfigureAwait(true);
                    }
                    catch (Exception ex) when (ex is JSException or OperationCanceledException or ObjectDisposedException)
                    {
                        // Fallback link inside the screen still opens the Stripe page.
                    }
                }
            }
        }
        catch (OperationCanceledException) when (this._disposed || cancellationToken.IsCancellationRequested)
        {
            // Component disposed while checkout was in flight.
        }
        catch (ObjectDisposedException) when (this._disposed)
        {
            // Component disposed while checkout was in flight.
        }
        catch (Exception)
        {
            this._checkout = null;
            this._qrSvg = null;
            this._safeCheckoutUrl = null;
            this._activeProvider = null;
            this._activeAmount = 0;
            this._errorMessage = L(
                "Could not start the donation right now; please try again in a moment.",
                "Chưa thể tạo giao dịch ủng hộ lúc này; vui lòng thử lại sau giây lát.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task CopyAsync(string text)
    {
        if (this._disposed || string.IsNullOrEmpty(text))
        {
            return;
        }

        var cancellationToken = this._closing.Token;
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", cancellationToken, text).ConfigureAwait(true);
            if (this._disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            this._manualCopyText = null;
            this.ServiceProvider.GetService<IToastService>()?.ShowSuccess(L("Copied.", "Đã copy."));
        }
        catch (OperationCanceledException) when (this._disposed || cancellationToken.IsCancellationRequested)
        {
            // Component disposed while clipboard call was in flight.
        }
        catch (ObjectDisposedException) when (this._disposed)
        {
            // Component disposed while clipboard call was in flight.
        }
        catch (Exception ex) when (ex is JSException or OperationCanceledException or InvalidOperationException)
        {
            if (!this._disposed)
            {
                this._manualCopyText = text;
            }
        }
    }
}
