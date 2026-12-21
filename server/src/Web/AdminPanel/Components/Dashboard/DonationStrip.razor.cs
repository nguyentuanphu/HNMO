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
    private string? _errorMessage;
    private string? _manualCopyText;

    /// <summary>Gets or sets the optional catalogue loader used by tests.</summary>
    [Parameter]
    public Func<Task<HubLicenceCatalogue>>? LoadCatalogueAsync { get; set; }

    /// <summary>Gets or sets the optional checkout starter used by tests.</summary>
    [Parameter]
    public Func<long, string, string, string, Task<HubCheckout>>? StartCheckoutAsync { get; set; }

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private long MinCardVnd => this._donate?.EffectiveMinCardVnd ?? DeveloperHub.DefaultMinimumCardDonateVnd;

    private bool IsStripeBelowMinimum
    {
        get
        {
            var amount = this.ResolveAmount();
            return amount is not null && amount.Value < this.MinCardVnd;
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._closing.Cancel();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var loader = this.LoadCatalogueAsync ?? (() => DeveloperHub.GetPackagesAsync());
            var catalogue = await loader().ConfigureAwait(true);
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
        }
        catch (Exception)
        {
            // Hide the strip whenever the hub cannot be reached.
            this._donate = null;
        }
    }

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string FormatVnd(long amount)
        => string.Format(CultureInfo.InvariantCulture, "{0:N0} VND", amount);

    private static string FormatVndVi(long amount)
        => FormatVnd(amount).Replace(',', '.');

    private static string FormatMinAmountError(long minVnd)
        => L($"Enter an amount of at least {FormatVnd(minVnd)}.", $"Hãy nhập số tiền từ {FormatVndVi(minVnd)} trở lên.");

    private static string FormatCardMinimumNote(long minCardVnd)
        => L($"Card, Apple Pay, and Google Pay require at least {FormatVnd(minCardVnd)}.", $"Thẻ, Apple Pay và Google Pay yêu cầu tối thiểu {FormatVndVi(minCardVnd)}.");

    private static string RenderQrSvg(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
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
    }

    private void SelectAmount(long amount)
    {
        this._customSelected = false;
        this._selectedAmount = amount;
        this._errorMessage = null;
    }

    private void SelectCustom()
    {
        this._customSelected = true;
        this._errorMessage = null;
    }

    private long? ResolveAmount()
    {
        if (!this._customSelected)
        {
            return this._selectedAmount >= DeveloperHub.MinimumDonateVnd && this._selectedAmount <= DeveloperHub.MaximumDonateVnd
                ? this._selectedAmount
                : null;
        }

        if (!long.TryParse(this._customAmountText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return null;
        }

        return parsed >= DeveloperHub.MinimumDonateVnd && parsed <= DeveloperHub.MaximumDonateVnd ? parsed : null;
    }

    private async Task StartProviderAsync(string provider)
    {
        if (this._busy || this._donate is not { ShowStrip: true })
        {
            return;
        }

        var amount = this.ResolveAmount();
        if (amount is null)
        {
            this._errorMessage = FormatMinAmountError(DeveloperHub.MinimumDonateVnd);
            return;
        }

        if (provider == "stripe" && amount.Value < this.MinCardVnd)
        {
            this._errorMessage = FormatMinAmountError(this.MinCardVnd);
            return;
        }

        this._busy = true;
        this._errorMessage = null;
        this._manualCopyText = null;
        this._activeProvider = provider;
        this._activeAmount = amount.Value;
        this._checkout = null;
        this._qrSvg = null;

        try
        {
            var hubState = DeveloperHub.ReadState();
            var starter = this.StartCheckoutAsync ?? ((a, p, n, c) => DeveloperHub.StartDonationCheckoutAsync(a, p, n, c));
            var result = await starter(amount.Value, provider, hubState.HostName, hubState.HostContact).ConfigureAwait(true);
            this._checkout = result;
            if (!result.Started)
            {
                this._errorMessage = L(result.En, result.Vi);
                return;
            }

            if (provider == "payos")
            {
                var qrSource = !string.IsNullOrWhiteSpace(result.QrCode) ? result.QrCode : result.Url;
                if (!string.IsNullOrWhiteSpace(qrSource))
                {
                    this._qrSvg = RenderQrSvg(qrSource);
                }
            }
            else if (provider == "stripe" && result.Url is { } stripeUrl)
            {
                try
                {
                    await this.JsRuntime.InvokeVoidAsync("open", this._closing.Token, stripeUrl, "_blank", "noopener").ConfigureAwait(true);
                }
                catch (JSException)
                {
                    // Fallback link inside the screen still opens the Stripe page.
                }
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task CopyAsync(string text)
    {
        try
        {
            await this.JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", this._closing.Token, text).ConfigureAwait(true);
            this._manualCopyText = null;
            this.ServiceProvider.GetService<IToastService>()?.ShowSuccess(L("Copied.", "Đã copy."));
        }
        catch (JSException)
        {
            this._manualCopyText = text;
        }
    }
}
