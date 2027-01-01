// <copyright file="Brand.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dedicated AdminPanel <c>/brand</c> page: unified server name, short description, uploaded logo
/// (magic-byte verified, SVG/animation blocked, metadata-stripped, PNG downscaled), hex color palette,
/// community links, and live 5-surface / 4-realm preview.
/// </summary>
public partial class Brand : ComponentBase
{
    [Inject]
    private ILogger<Brand> Logger { get; set; } = null!;

    private readonly List<string> _errors = [];
    private HostBrandSettings _brand = new();
    private string _existingAdminLogoUrl = string.Empty;
    private (string FileName, byte[] Bytes)? _pendingUpload;
    private byte[]? _pendingIconBytes;
    private string _pendingLogoPreviewUrl = string.Empty;
    private bool _removeStoredLogo;
    private bool _migratedBanner;
    private string? _logoError;
    private string? _logoInfoNote;
    private WebsiteThemePalette _palette = WebsiteThemePalette.All[0];
    private string? _pictureUrl;
    private bool _isLoading = true;
    private bool _saving;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    private bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IHubFeatureGate FeatureGate => this.Services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private WhiteLabelLockReason CurrentWhiteLabelLockReason => HostBrandResolver.GetWhiteLabelLockReason(this.FeatureGate);

    private bool IsWhiteLabelAllowed => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.None;

    private bool IsWhiteLabelHostPaused => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.HostPaused;

    private bool IsWhiteLabelNeedsGoogle => this.CurrentWhiteLabelLockReason == WhiteLabelLockReason.NeedsGoogle;

    private bool IsWhiteLabelInfoAlert => this.CurrentWhiteLabelLockReason is WhiteLabelLockReason.NeedsGoogle or WhiteLabelLockReason.HostDisabled;

    private string WhiteLabelDisabledMessage => HostBrandResolver.DescribeWhiteLabelLock(this.FeatureGate, this.IsVi).Message;

    private string PreviewDisplayName => string.IsNullOrWhiteSpace(this._brand.Name) ? HostBrandSettings.DefaultName : this._brand.Name.Trim();

    private string PreviewMonogram => this._brand.Monogram;

    private string PreviewAccent => ValidHexOrFallback(this._brand.AccentColor, "#d9a441");

    private string PreviewBackground => ValidHexOrFallback(this._brand.BackgroundColor, "#10141f");

    private string PreviewPanel => ValidHexOrFallback(this._brand.PanelColor, "#192033");

    private string PreviewText => ValidHexOrFallback(this._brand.TextColor, "#eef2ff");

    private bool HasLowTextContrast =>
        ContrastRatio(this.PreviewText, this.PreviewBackground) < 4.5
        || ContrastRatio(this.PreviewText, this.PreviewPanel) < 4.5;

    private static double ContrastRatio(string hexA, string hexB)
    {
        static double Channel(string hex, int offset)
        {
            var v = Convert.ToInt32(hex.Substring(offset, 2), 16) / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        static double Luminance(string hex) =>
            (0.2126 * Channel(hex, 1)) + (0.7152 * Channel(hex, 3)) + (0.0722 * Channel(hex, 5));

        var la = Luminance(hexA);
        var lb = Luminance(hexB);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    private bool HasStoredOrPendingUpload =>
        !this._removeStoredLogo
        && (this._pendingUpload is not null || !string.IsNullOrWhiteSpace(this._brand.LogoFileName));

    private bool HasAnyLogo => this.HasStoredOrPendingUpload;

    private bool IsRemoveLogoDisabled => !this.HasAnyLogo || this._saving;

    private string RemoveLogoTitle => L("Take the logo away and show the first letter of the name instead", "Bỏ logo và hiển thị chữ cái đầu của tên");

    private string ResetColorsTitle => L("Empty all four colors, so that the colors of the website theme are used", "Xóa cả bốn màu để dùng màu của giao diện website");

    private string ColorCodeTitle => L("The color as a code, for example #C89B3C", "Mã màu, ví dụ #C89B3C");

    private string AccentPickerTitle => L("Pick accent color", "Chọn màu nhấn");

    private string BgPickerTitle => L("Pick background color", "Chọn màu nền");

    private string PanelPickerTitle => L("Pick panel color", "Chọn màu khung");

    private string TextPickerTitle => L("Pick text color", "Chọn màu chữ");

    private string Summary
    {
        get
        {
            var logo = string.IsNullOrEmpty(this.EffectivePreviewLogoUrl)
                ? string.Format(L("the letter “{0}” instead of a logo", "chữ “{0}” thay cho logo"), this.PreviewMonogram)
                : L("your logo", "logo của bạn");
            string[] colors = [this._brand.AccentColor, this._brand.BackgroundColor, this._brand.PanelColor, this._brand.TextColor];
            var look = colors.All(string.IsNullOrWhiteSpace)
                ? L("the colors of the website theme", "màu của giao diện website")
                : L("your own colors", "màu riêng của bạn");
            (string Name, string Link)[] links =
            [
                (L("your website", "website của bạn"), this._brand.WebsiteLink),
                ("Discord", this._brand.DiscordLink),
                ("Zalo", this._brand.ZaloLink),
                ("Facebook", this._brand.FacebookLink),
            ];
            var pages = links.Where(link => !string.IsNullOrWhiteSpace(link.Link)).Select(link => link.Name).ToList();
            var where = pages.Count == 0
                ? L("There is no link to a page of yours yet.", "Chưa có liên kết nào tới trang của bạn.")
                : string.Format(L("There are links to {0}.", "Có liên kết tới {0}."), EventText.And(pages));
            return string.Format(
                L("Players see the name “{0}” with {1} and {2}. {3}", "Người chơi thấy tên “{0}” với {1} và {2}. {3}"),
                this.PreviewDisplayName,
                logo,
                look,
                where);
        }
    }

    private string EffectivePreviewLogoUrl
    {
        get
        {
            if (!string.IsNullOrEmpty(this._pendingLogoPreviewUrl))
            {
                return this._pendingLogoPreviewUrl;
            }

            if (!this._removeStoredLogo && !string.IsNullOrEmpty(this._existingAdminLogoUrl))
            {
                return this._existingAdminLogoUrl;
            }

            return string.Empty;
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var settingsService = this.Services.GetService<IHostSettingsService>();
            var persistence = this.Services.GetService<IPersistenceContextProvider>();
            var brandState = this.Services.GetService<HostBrandState>();
            var snapshot = await HostBrandResolver.LoadAsync(settingsService, persistence, brandState, this.FeatureGate).ConfigureAwait(true);
            this._brand = snapshot.Brand.Clone();
            if (string.IsNullOrWhiteSpace(this._brand.Name))
            {
                this._brand.Name = snapshot.EffectiveName;
            }

            this._existingAdminLogoUrl = !string.IsNullOrWhiteSpace(snapshot.Brand.LogoFileName) ? snapshot.AdminLogoUrl : string.Empty;
            this._migratedBanner = snapshot.MigratedFromSeasonSix;
            await this.LoadThemeAsync(persistence).ConfigureAwait(true);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    // The colours and the picture of the website's theme, for the preview. Without them the page works as well.
    private async Task LoadThemeAsync(IPersistenceContextProvider? persistence)
    {
        if (persistence is not null)
        {
            try
            {
                var (_, _, website) = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), default).ConfigureAwait(true);
                this._palette = WebsiteThemePalette.All.FirstOrDefault(palette => palette.Theme == website?.Theme) ?? this._palette;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
            {
                // The original theme stays.
            }
        }

        this._pictureUrl = this.Services.GetService<WebsiteThemePictures>()?.UrlFor(this._palette.Theme);
    }

    private static string ValidHexOrFallback(string? raw, string fallback)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        return trimmed.Length == 7 && trimmed[0] == '#' && trimmed.Skip(1).All(Uri.IsHexDigit) ? trimmed : fallback;
    }

    private void SetColor(Action<string> assign, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            assign(value.Trim());
        }
    }

    private void OnAccentPickerChanged(ChangeEventArgs e) => this.SetColor(v => this._brand.AccentColor = v, e.Value?.ToString());

    private void OnBackgroundPickerChanged(ChangeEventArgs e) => this.SetColor(v => this._brand.BackgroundColor = v, e.Value?.ToString());

    private void OnPanelPickerChanged(ChangeEventArgs e) => this.SetColor(v => this._brand.PanelColor = v, e.Value?.ToString());

    private void OnTextPickerChanged(ChangeEventArgs e) => this.SetColor(v => this._brand.TextColor = v, e.Value?.ToString());

    private void ResetColors()
    {
        this._brand.AccentColor = string.Empty;
        this._brand.BackgroundColor = string.Empty;
        this._brand.PanelColor = string.Empty;
        this._brand.TextColor = string.Empty;
    }

    private void ClearLogo()
    {
        this._pendingUpload = null;
        this._pendingLogoPreviewUrl = string.Empty;
        this._existingAdminLogoUrl = string.Empty;
        this._brand.LogoFileName = string.Empty;
        this._brand.LogoVersion = string.Empty;
        this._removeStoredLogo = true;
        this._logoError = null;
        this._logoInfoNote = null;
    }

    private async Task OnLogoSelectedAsync(InputFileChangeEventArgs args)
    {
        this._logoError = null;
        this._logoInfoNote = null;

        var file = args.File;
        if (file.Size > HostBrandLogoProcessor.MaxUploadBytes)
        {
            this._logoError = L(
                $"Logo image is too large ({file.Size / 1024} KB). Maximum upload size is {HostBrandLogoProcessor.MaxUploadBytes / 1024} KB.",
                $"Ảnh logo quá lớn ({file.Size / 1024} KB). Tối đa cho phép tải lên là {HostBrandLogoProcessor.MaxUploadBytes / 1024} KB.");
            return;
        }

        byte[] rawBytes;
        try
        {
            await using var stream = file.OpenReadStream(HostBrandLogoProcessor.MaxUploadBytes);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms).ConfigureAwait(true);
            rawBytes = ms.ToArray();
        }
        catch (IOException)
        {
            this._logoError = L("Could not read the selected image file.", "Không thể đọc tệp ảnh đã chọn.");
            return;
        }

        var processed = HostBrandLogoProcessor.ProcessUpload(rawBytes, file.Name, file.ContentType, this.IsVi);
        if (!processed.Ok)
        {
            this._logoError = processed.Error;
            return;
        }

        this._pendingUpload = (processed.FileName, processed.Data);
        this._pendingIconBytes = null;
        this._removeStoredLogo = false;
        this._brand.LogoFileName = processed.FileName;
        this._pendingLogoPreviewUrl = $"data:{processed.ContentType};base64,{Convert.ToBase64String(processed.Data)}";

        // Generate 16/32/48/256 px PNG-in-ICO frames via browser canvas (zero new server libs) and strictly validate.
        try
        {
            var js = this.Services.GetService<Microsoft.JSInterop.IJSRuntime>();
            if (js is not null)
            {
                var base64Ico = await js.InvokeAsync<string?>("hnmoBuildBrandIconIco", this._pendingLogoPreviewUrl).ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(base64Ico))
                {
                    var candidateIco = Convert.FromBase64String(base64Ico);
                    if (PeIconResourceWriter.ValidateMultiSizeIcoFrames(candidateIco, out _))
                    {
                        this._pendingIconBytes = candidateIco;
                    }
                }
            }
        }
        catch (Exception)
        {
            // JS interop unavailable (e.g. headless unit test) or browser could not draw canvas: keep logo upload intact.
        }

        this._logoInfoNote = L(
            $"The picture is fine ({processed.Width}×{processed.Height}, {Math.Max(1, processed.Data.Length / 1024)} KB). Save to use it.",
            $"Ảnh dùng được ({processed.Width}×{processed.Height}, {Math.Max(1, processed.Data.Length / 1024)} KB). Bấm Lưu để sử dụng.");
    }

    private async Task SaveAsync()
    {
        if (this._saving)
        {
            return;
        }

        if (!this.IsWhiteLabelAllowed)
        {
            var disabledMsg = this.WhiteLabelDisabledMessage;
            this._errors.Clear();
            this._errors.Add(disabledMsg);
            this.ToastService.ShowError(disabledMsg);
            return;
        }

        this._errors.Clear();
        this._errors.AddRange(HostSettingsValidator.ValidateBrand(this._brand, requireName: true, this.IsVi));
        if (this._errors.Count > 0)
        {
            // The list stands at the lower button; whoever saves at the top sees the message.
            this.ToastService.ShowError(string.Join(" ", this._errors));
            return;
        }

        this._saving = true;
        try
        {
            var settingsService = this.Services.GetService<IHostSettingsService>();
            var persistence = this.Services.GetService<IPersistenceContextProvider>();
            var pluginOps = this.Services.GetService<PluginWriteOperations>();
            var notifier = this.Services.GetService<HostBrandState>();

            var snapshot = await HostBrandResolver.SaveAsync(
                settingsService,
                persistence,
                pluginOps,
                this._brand,
                this._pendingUpload,
                this._removeStoredLogo,
                notifier).ConfigureAwait(true);

            var settingsPath = HostBrandResolver.ResolveSettingsPath(settingsService);
            if (this._removeStoredLogo)
            {
                HostBrandLogoProcessor.DeleteIcon(settingsPath);
            }
            else if (this._pendingIconBytes is not null)
            {
                HostBrandLogoProcessor.TrySaveIcon(settingsPath, this._pendingIconBytes);
            }

            this._brand = snapshot.Brand.Clone();
            this._existingAdminLogoUrl = !string.IsNullOrWhiteSpace(snapshot.Brand.LogoFileName) ? snapshot.AdminLogoUrl : string.Empty;
            this._pendingUpload = null;
            this._pendingIconBytes = null;
            this._pendingLogoPreviewUrl = string.Empty;
            this._removeStoredLogo = false;
            this._migratedBanner = false;

            this.ToastService.ShowSuccess(L(
                "Saved. The name, logo, colors and links count for all seasons and are part of the backups.",
                "Đã lưu. Tên, logo, màu và liên kết áp dụng cho mọi season và nằm trong bản sao lưu."));
        }
        catch (HostSettingsUnreadableException ex)
        {
            var errorMessage = AdminHostError.ForHost(ex, this.Logger, "Brand.SaveAsync failed");
            this._errors.Add(errorMessage);
            this.ToastService.ShowError(errorMessage);
        }
        finally
        {
            this._saving = false;
        }
    }
}
