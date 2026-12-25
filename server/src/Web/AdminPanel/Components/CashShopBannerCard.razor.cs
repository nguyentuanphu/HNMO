// <copyright file="CashShopBannerCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.IO;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// The part of the cash shop page where the host uploads the shop's banner and sets its link. The preview is the converted
/// picture itself, so it also shows behind the website's admin path, where the public banner address is not available.
/// </summary>
public partial class CashShopBannerCard : ComponentBase
{
    private byte[]? _storedImage;
    private byte[]? _newImage;
    private string _link = string.Empty;
    private string? _error;
    private string? _info;
    private bool _isBusy;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<CashShopBannerCard> Logger { get; set; } = null!;

    private byte[]? PreviewImage => this._newImage ?? this._storedImage;

    private IHostSettingsService? HostSettings => this.Services.GetService<IHostSettingsService>();

    private string SettingsPath => this.HostSettings?.SettingsFilePath is { Length: > 0 } path ? path : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        var banner = CashShopBannerStore.Load(this.SettingsPath);
        this._storedImage = banner?.Image;
        this._link = banner?.LinkPath ?? string.Empty;
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string Describe(CashShopBannerRefusal refusal) => refusal switch
    {
        CashShopBannerRefusal.Empty => L("The file is empty.", "Tệp này trống."),
        CashShopBannerRefusal.FileTooLarge => L("The file is larger than 8 MB. Choose a smaller one.", "Tệp lớn hơn 8 MB. Hãy chọn tệp nhỏ hơn."),
        CashShopBannerRefusal.UnknownType => L("This isn't a PNG or JPG picture.", "Đây không phải hình PNG hoặc JPG."),
        CashShopBannerRefusal.TooManyPixels => L("The picture has too many pixels (at most 24 million, for example 6000 x 4000). Make it smaller first.", "Hình có quá nhiều điểm ảnh (tối đa 24 triệu, ví dụ 6000 x 4000). Hãy thu nhỏ trước."),
        CashShopBannerRefusal.Cmyk => L("This JPG has printing colours (CMYK). Save it as RGB, or as PNG, and choose it again.", "Tệp JPG này dùng màu in ấn (CMYK). Hãy lưu lại dạng RGB hoặc PNG rồi chọn lại."),
        _ => L("The picture is damaged or not complete. Save it again as PNG or JPG and choose that file.", "Hình bị hỏng hoặc không đầy đủ. Hãy lưu lại dạng PNG hoặc JPG rồi chọn tệp đó."),
    };

    private async Task OnFileSelectedAsync(InputFileChangeEventArgs args)
    {
        if (this._isBusy || args.FileCount == 0)
        {
            return;
        }

        this._error = null;
        this._info = null;
        if (args.File.Size > CashShopBannerConverter.MaximumUploadBytes)
        {
            this._error = Describe(CashShopBannerRefusal.FileTooLarge);
            return;
        }

        this._isBusy = true;
        try
        {
            using var content = new MemoryStream();
            await using (var stream = args.File.OpenReadStream(CashShopBannerConverter.MaximumUploadBytes))
            {
                await stream.CopyToAsync(content).ConfigureAwait(true);
            }

            var (image, refusal) = await CashShopBannerConverter.ConvertAsync(content.ToArray()).ConfigureAwait(true);
            if (image is null)
            {
                this._error = Describe(refusal);
                return;
            }

            this._newImage = image;
            this._info = L("The picture is ready. Press Save to show it in the game.", "Hình đã sẵn sàng. Bấm Lưu để hiện trong game.");
        }
        catch (Exception ex) when (ex is IOException or JSException or OperationCanceledException)
        {
            this.Logger.LogInformation(ex, "The cash shop banner could not be uploaded.");
            this._error = L("The file could not be read. Choose it again.", "Không đọc được tệp. Hãy chọn lại.");
        }
        catch (OutOfMemoryException ex)
        {
            this.Logger.LogWarning(ex, "There was not enough memory to convert the cash shop banner.");
            this._error = L("The server doesn't have enough free memory for this picture. Choose a smaller one.", "Máy chủ không đủ bộ nhớ trống cho hình này. Hãy chọn hình nhỏ hơn.");
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._isBusy || this.PreviewImage is null)
        {
            return;
        }

        this._error = null;
        this._info = null;
        if (!CashShopBannerLink.TryParse(this._link, this.LoadHostSettings(), out var link))
        {
            this._error = L(
                "The link can only open a page of your own website. Type its path, for example /topup.html, or leave it empty.",
                "Liên kết chỉ được mở trang trên website của chính bạn. Hãy nhập đường dẫn, ví dụ /topup.html, hoặc để trống.");
            return;
        }

        // Only the link changes: the picture comes from the file, not from this page, which may have been open for a long time.
        var image = this._newImage;
        if (!await this.TryChangeFileAsync(path =>
        {
            image ??= CashShopBannerStore.Load(path)?.Image;
            if (image is not null)
            {
                CashShopBannerStore.Save(path, new CashShopBanner(image, link));
            }
        }).ConfigureAwait(true))
        {
            return;
        }

        if (image is null)
        {
            this._storedImage = null;
            this._error = L(
                "The banner was removed in another window. Choose a picture again.",
                "Banner đã bị xóa ở một cửa sổ khác. Hãy chọn lại hình.");
        }
        else
        {
            this._storedImage = image;
            this._newImage = null;
            this._link = link;
            this._info = L("The cash shop banner is saved.", "Đã lưu banner cash shop.");
            this.ToastService.ShowSuccess(this._info);
        }
    }

    private async Task RemoveAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._error = null;
        this._info = null;
        if (this._storedImage is null || await this.TryChangeFileAsync(CashShopBannerStore.Delete).ConfigureAwait(true))
        {
            this._storedImage = null;
            this._newImage = null;
            this._link = string.Empty;
            this._info = L("The banner is removed. The game's own picture is shown again.", "Đã xóa banner. Game hiện lại hình gốc.");
            this.ToastService.ShowSuccess(this._info);
        }
    }

    private HostSettings? LoadHostSettings()
    {
        try
        {
            return this.HostSettings?.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            this.Logger.LogWarning(ex, "The host settings could not be read; only a path is accepted as the banner's link.");
            return null;
        }
    }

    private async Task<bool> TryChangeFileAsync(Action<string> change)
    {
        this._isBusy = true;
        try
        {
            var path = this.SettingsPath;
            await Task.Run(() => change(path)).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Logger.LogError(ex, "The cash shop banner could not be changed.");
            this._error = L(
                "The banner could not be changed: the server can't write to its save folder. Check the free disk space and try again. Nothing was changed.",
                "Không thay đổi được banner: máy chủ không ghi được vào thư mục save. Hãy kiểm tra dung lượng đĩa trống rồi thử lại. Chưa có gì thay đổi.");
            return false;
        }
        finally
        {
            this._isBusy = false;
        }
    }
}
