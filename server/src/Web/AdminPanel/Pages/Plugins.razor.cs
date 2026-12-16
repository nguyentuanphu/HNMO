// <copyright file="Plugins.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Code-behind for the <see cref="Plugins"/> page.
/// </summary>
public partial class Plugins
{
    private PlugInConfigurationViewItem? _pendingModalPlugin;
    private bool _featureGateEnforced;
    private bool _emergencyKillSwitch;
    private int _overrideAllowCount;
    private int _overridePauseCount;

    /// <summary>
    /// Gets or sets the plug-in identifier.
    /// </summary>
    [SupplyParameterFromQuery(Name = "id")]
    public string? PlugInId { get; set; }

    [Inject]
    private PlugInController PlugInController { get; set; } = null!;

    private static string OwnPageText => L("Own page", "Trang riêng");

    private static string OwnPageHint => L("This feature also has its own page with its settings", "Tính năng này còn có trang riêng với cài đặt của nó");

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync().ConfigureAwait(true);
        this.LoadFeatureGateBanner();

        if (Guid.TryParse(this.PlugInId, out var id))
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
        var hubEnforced = false;
        try
        {
            var hubJson = DeveloperHub.ReadState().PackagesJson;
            if (!string.IsNullOrWhiteSpace(hubJson) && JsonNode.Parse(hubJson) is JsonObject root
                && root["enforceFeatureGates"] is JsonValue val && val.TryGetValue<bool>(out var enforced))
            {
                hubEnforced = enforced;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            hubEnforced = false;
        }

        try
        {
            var path = Licence.FeatureGateStatePathForTests?.Invoke() ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            var overrides = HnmoStateStore.Open(path)?.ReadSection<Licence.HostFeatureGateOverrides>("hostFeatureGateOverrides", JsonSerializerOptions.Default);
            this._emergencyKillSwitch = overrides?.EmergencyKillSwitchAll ?? false;
            this._overrideAllowCount = overrides?.AllowFeatures.Count ?? 0;
            this._overridePauseCount = overrides?.PauseFeatures.Count ?? 0;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            this._emergencyKillSwitch = false;
            this._overrideAllowCount = 0;
            this._overridePauseCount = 0;
        }

        this._featureGateEnforced = hubEnforced && !this._emergencyKillSwitch;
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
