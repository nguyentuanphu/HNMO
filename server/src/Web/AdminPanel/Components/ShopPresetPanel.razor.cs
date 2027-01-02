// <copyright file="ShopPresetPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>Previews and saves a ready-made item level for all NPC shops, and puts the old levels back.</summary>
public partial class ShopPresetPanel
{
    private ShopPresetPreview? _preview;
    private bool _busy;
    private string _error = string.Empty;
    private string _notice = string.Empty;

    /// <summary>Gets or sets the callback after the shops were saved.</summary>
    [Parameter]
    public EventCallback Saved { get; set; }

    /// <summary>Gets or sets the operations.</summary>
    [Inject]
    public ShopPresetOperations Operations { get; set; } = null!;

    /// <summary>Gets or sets the service provider.</summary>
    [Inject]
    public IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>Gets or sets the logger.</summary>
    [Inject]
    public ILogger<ShopPresetPanel> Logger { get; set; } = null!;

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private Task PreviewAsync(ShopPreset? preset) => this.RunAsync(async () => this._preview = await this.Operations.PreviewAsync(preset).ConfigureAwait(true));

    private Task ApplyAsync() => this.RunAsync(async () =>
    {
        if (this._preview is not { } preview)
        {
            return;
        }

        var count = await this.Operations.ApplyAsync(preview).ConfigureAwait(true);
        if (count > 0)
        {
            this.ServiceProvider.GetService<IPendingRestartCoordinator>()?.MarkRestartRequired("default", RestartRequiredDomain.Settings);
        }

        this._preview = null;
        this._notice = string.Format(CultureInfo.CurrentCulture, L("Saved: {0} items changed.", "Đã lưu: {0} món đã đổi."), count);
        await this.Saved.InvokeAsync().ConfigureAwait(true);
    });

    private async Task RunAsync(Func<Task> work)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._error = string.Empty;
        this._notice = string.Empty;
        try
        {
            await work().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this._preview = null;
            this._error = ex.Message;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The shop preset failed.");
            this._preview = null;
            this._error = L("That didn't work. Look at the shops before you try again.", "Chưa làm được. Hãy xem lại các cửa hàng trước khi thử lại.");
        }
        finally
        {
            this._busy = false;
        }
    }
}
