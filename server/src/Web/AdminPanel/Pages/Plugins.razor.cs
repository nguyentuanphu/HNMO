// <copyright file="Plugins.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Code-behind for the <see cref="Plugins"/> page.
/// </summary>
public partial class Plugins
{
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

        if (Guid.TryParse(this.PlugInId, out var id))
        {
            var plugin = await this.PlugInController.GetByIdAsync(id).ConfigureAwait(true);

            if (plugin is { })
            {
                this.PlugInController.NameFilter = plugin.PlugInName ?? string.Empty;
                this.PlugInController.TypeFilter = string.Empty;
                this.PlugInController.PointFilter = Guid.Empty;
                this.PlugInController.ActiveFilter = PlugInActiveFilter.All;

                if (plugin.ConfigurationType is { })
                {
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(100).ConfigureAwait(false);
                        await this.InvokeAsync(() => this.PlugInController.ShowPlugInConfigAsync(plugin)).ConfigureAwait(false);
                    });
                }
            }

            this.PlugInId = null;
        }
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
