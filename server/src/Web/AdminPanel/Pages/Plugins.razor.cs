// <copyright file="Plugins.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Code-behind for the <see cref="Plugins"/> page.
/// </summary>
public partial class Plugins
{
    private PlugInConfigurationViewItem? _pendingModalPlugin;
    private HubFeaturePolicySnapshot _featurePolicy = new();
    private string? _loadError;

    /// <summary>
    /// Gets or sets the plug-in identifier.
    /// </summary>
    [SupplyParameterFromQuery(Name = "id")]
    public string? PlugInId { get; set; }

    [Inject]
    private PlugInController PlugInController { get; set; } = null!;

    [Inject]
    private ILogger<Plugins> Logger { get; set; } = null!;

    private static string OwnPageText => L("Own page", "Trang riêng");

    private static string OwnPageHint => L("This feature also has its own page with its settings", "Tính năng này còn có trang riêng với cài đặt của nó");

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync().ConfigureAwait(true);
        this.LoadFeatureGateBanner();

        if (Guid.TryParse(this.PlugInId, out var id))
        {
            this._loadError = null;
            try
            {
                var plugin = await this.PlugInController.GetByIdAsync(id).ConfigureAwait(true);

                if (plugin is { })
                {
                    this.PlugInController.ApplyFilters(plugin.PlugInName ?? string.Empty, string.Empty, Guid.Empty, PlugInActiveFilter.All);

                    if (plugin.ConfigurationType is { })
                    {
                        this._pendingModalPlugin = plugin;
                    }
                }
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to load plug-in {PlugInId}.", id);
                this._loadError = L(
                    "Could not open the requested plug-in settings. Check the server logs and try again.",
                    "Không thể mở cài đặt plugin được yêu cầu. Vui lòng kiểm tra nhật ký máy chủ và thử lại.");
            }

            this.PlugInId = null;
        }
    }

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (this._pendingModalPlugin is { } plugin)
        {
            this._pendingModalPlugin = null;
            return this.PlugInController.ShowPlugInConfigAsync(plugin);
        }

        return base.OnAfterRenderAsync(firstRender);
    }

    private void LoadFeatureGateBanner()
    {
        this._featurePolicy = HubFeaturePolicyAdapter.Read(
            DeveloperHub.ReadState().PackagesJson,
            Licence.FeatureGateStatePathForTests?.Invoke());
    }

    private static string L(string en, string vi) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private void OnPlugInPointSelected(ChangeEventArgs args)
    {
        if (args.Value is string guidString && Guid.TryParse(guidString, out var result))
        {
            this.PlugInController.PointFilter = result;
        }
    }

    private void OnActiveFilterChanged(ChangeEventArgs args)
    {
        if (args.Value is string value && Enum.TryParse<PlugInActiveFilter>(value, out var result))
        {
            this.PlugInController.ActiveFilter = result;
        }
    }
}
