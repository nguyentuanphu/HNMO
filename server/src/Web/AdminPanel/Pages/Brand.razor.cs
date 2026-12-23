// <copyright file="Brand.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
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
    private readonly List<string> _errors = [];
    private HostBrandSettings _brand = new();
    private string _existingAdminLogoUrl = string.Empty;
    private (string FileName, byte[] Bytes)? _pendingUpload;
    private string _pendingLogoPreviewUrl = string.Empty;
    private bool _removeStoredLogo;
    private bool _migratedBanner;
    private string? _logoError;
    private string? _logoInfoNote;
    private bool _isLoading = true;
    private bool _saving;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    private bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IHubFeatureGate FeatureGate => this.Services.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private bool IsWhiteLabelAllowed => this.FeatureGate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId);

    private bool IsWhiteLabelHostPaused =>
        !this.IsWhiteLabelAllowed && HubFeaturePolicySnapshot.FromGate(this.FeatureGate).IsHostPaused(HostBrandResolver.WhiteLabelFeatureId);

    private string WhiteLabelDisabledMessage => this.IsWhiteLabelHostPaused
        ? L("Paused by you (Server settings).", "Bạn đã tạm dừng (Cài đặt máy chủ).")
        : L("Turned off by HNMO for safety.", "Đã tạm tắt bởi HNMO vì lý do an toàn.");

    private string PreviewDisplayName => string.IsNullOrWhiteSpace(this._brand.Name) ? HostBrandSettings.DefaultName : this._brand.Name.Trim();

    private string PreviewDescription => string.IsNullOrWhiteSpace(this._brand.ShortDescription)
        ? L("Classic 0.97d, Season 6.3, Season 9, and Arena realms.", "Các cụm Classic 0.97d, Season 6.3, Season 9 và Arena.")
        : this._brand.ShortDescription.Trim();

    private string PreviewMonogram => this._brand.Monogram;

    private string PreviewAccent => ValidHexOrFallback(this._brand.AccentColor, "#d9a441");

    private string PreviewBackground => ValidHexOrFallback(this._brand.BackgroundColor, "#10141f");

    private string PreviewPanel => ValidHexOrFallback(this._brand.PanelColor, "#192033");

    private string PreviewText => ValidHexOrFallback(this._brand.TextColor, "#eef2ff");

    private bool HasStoredOrPendingUpload =>
        !this._removeStoredLogo
        && (this._pendingUpload is not null || !string.IsNullOrWhiteSpace(this._brand.LogoFileName));

    private bool HasAnyLogo => this.HasStoredOrPendingUpload;

    private bool IsRemoveLogoDisabled => !this.HasAnyLogo || this._saving;

    private string RemoveLogoTitle => L("Remove uploaded logo and use monogram initial", "Xóa logo đã tải lên để dùng chữ viết tắt");

    private string ResetColorsTitle => L("Clear custom hex colors to use selected Website theme defaults", "Xóa mã màu tùy chỉnh để dùng màu mặc định của giao diện website");

    private string AccentPickerTitle => L("Pick accent color", "Chọn màu nhấn");

    private string BgPickerTitle => L("Pick background color", "Chọn màu nền");

    private string PanelPickerTitle => L("Pick panel color", "Chọn màu khung");

    private string TextPickerTitle => L("Pick text color", "Chọn màu chữ");

    private string SaveBrandTitle => L("Save unified host brand across Admin, Website, Web Game, Launcher, and Host Window", "Lưu thương hiệu thống nhất cho Quản trị, Website, Web Game, Launcher và Cửa sổ máy chủ");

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
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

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
        this._removeStoredLogo = false;
        this._brand.LogoFileName = processed.FileName;
        this._pendingLogoPreviewUrl = $"data:{processed.ContentType};base64,{Convert.ToBase64String(processed.Data)}";
        this._logoInfoNote = L(
            $"Ready: {processed.Width}×{processed.Height}, metadata stripped ({Math.Max(1, processed.Data.Length / 1024)} KB) — saved and included in backups once applied.",
            $"Sẵn sàng: {processed.Width}×{processed.Height}, đã xóa siêu dữ liệu ({Math.Max(1, processed.Data.Length / 1024)} KB) — sẽ được gộp vào bản sao lưu khi lưu.");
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

            this._brand = snapshot.Brand.Clone();
            this._existingAdminLogoUrl = !string.IsNullOrWhiteSpace(snapshot.Brand.LogoFileName) ? snapshot.AdminLogoUrl : string.Empty;
            this._pendingUpload = null;
            this._pendingLogoPreviewUrl = string.Empty;
            this._removeStoredLogo = false;
            this._migratedBanner = false;

            this.ToastService.ShowSuccess(L(
                "Unified brand saved and included in backups across all surfaces and realms.",
                "Đã lưu thương hiệu thống nhất và gộp vào bản sao lưu cho mọi giao diện và cụm máy chủ."));
        }
        catch (HostSettingsUnreadableException ex)
        {
            this._errors.Add(ex.Message);
        }
        finally
        {
            this._saving = false;
        }
    }
}
