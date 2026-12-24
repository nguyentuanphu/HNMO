// <copyright file="WebsiteAppearance.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The website appearance (#506 Phase 2, i117): the theme of the public website, picked from previews of the six
/// themes. It is the <see cref="WebsiteConfiguration.Theme"/> of the Website plug-in, which the website already reads;
/// the other website settings are kept as they are.
/// </summary>
public partial class WebsiteAppearance : ComponentBase
{
    private WebsiteConfiguration _configuration = new();
    private WebsiteTheme _saved;
    private WebsiteTheme _selected;
    private string _serverName = "HNMO";
    private HostBrandSettings _brand = new();
    private string _logoUrl = string.Empty;
    private bool _isLoading = true;
    private bool _saving;

    [Inject]
    private IPersistenceContextProvider ContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<WebsiteAppearance> Logger { get; set; } = null!;

    [Inject]
    private WebsiteThemePictures Pictures { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var (_, _, saved) = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(this.ContextProvider, typeof(WebsitePlugIn), default).ConfigureAwait(true);
            this._configuration = saved ?? new WebsiteConfiguration();
            this._saved = this._selected = Enum.IsDefined(this._configuration.Theme) ? this._configuration.Theme : WebsiteTheme.Classic;
            var snapshot = await HostBrandResolver.LoadAsync(
                this.Services.GetService<IHostSettingsService>(),
                this.ContextProvider,
                this.Services.GetService<HostBrandState>(),
                this.Services.GetService<IHubFeatureGate>()).ConfigureAwait(true);
            this._serverName = snapshot.EffectiveName;
            this._brand = snapshot.Brand.Clone();
            this._brand.Name = snapshot.EffectiveName;
            this._logoUrl = string.IsNullOrWhiteSpace(snapshot.Brand.LogoFileName) ? string.Empty : snapshot.AdminLogoUrl;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            this.Logger.LogError(ex, "The website appearance could not be loaded.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task SaveAsync()
    {
        if (this._saving || this._selected == this._saved)
        {
            return;
        }

        this._saving = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        var previous = this._configuration.Theme;
        try
        {
            this._configuration.Theme = this._selected;
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(this._configuration, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(WebsitePlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, this._configuration, json, true, token, default).ConfigureAwait(true);
            }

            this._saved = this._selected;
            this.ToastService.ShowSuccess(L("Saved. Players see the new theme when they open or reload the website.", "Đã lưu. Người chơi thấy giao diện mới khi mở hoặc tải lại website."));
        }
        catch (AdminOperationException ex)
        {
            this._configuration.Theme = previous;
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._saving = false;
        }
    }
}
