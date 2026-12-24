// <copyright file="FixedOptionsChangeNotice.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Shows the host once which fixed option rules the update converted, until the host confirms it.
/// </summary>
public partial class FixedOptionsChangeNotice
{
    private IReadOnlyList<FixedItemOptionRule> _rules = [];
    private bool _isBusy;
    private string? _error;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            this._rules = (await this.ReadAsync().ConfigureAwait(true))?.Rules.Where(rule => rule.ExcellentBitsBeforeUpdate is not null).ToList() ?? [];
        }
        catch (Exception ex)
        {
            // The page itself must open also when these settings can't be read.
            this.ServiceProvider.GetService<ILogger<FixedOptionsChangeNotice>>()?.LogWarning(ex, "The fixed option rules couldn't be checked for the notice.");
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string NameOf(FixedItemOptionRule rule) => string.IsNullOrWhiteSpace(rule.Label) ? rule.Id : rule.Label;

    private static string OptionsOf(FixedItemOptionRule rule) => rule.ForcedExcellentBits == 0
        ? L("no fixed excellent option, as before", "không có dòng hoàn hảo cố định, như trước")
        : string.Join(", ", ExcellentOptionNames.OfAll(rule.ForcedExcellentBits, rule.ItemGroup));

    private async Task<FixedItemOptionsConfiguration?> ReadAsync()
    {
        if (this.ServiceProvider.GetService<IPersistenceContextProvider>() is not { } persistence)
        {
            return null;
        }

        var (_, _, saved) = await PlugInSettings.ReadStoredAsync<FixedItemOptionsConfiguration>(persistence, typeof(FixedItemOptionsPlugIn), default).ConfigureAwait(true);
        return saved;
    }

    private async Task ConfirmAsync()
    {
        this._isBusy = true;
        this._error = null;
        try
        {
            if (await this.ReadAsync().ConfigureAwait(true) is { } settings)
            {
                settings.Rules.ForEach(rule => rule.ExcellentBitsBeforeUpdate = null);
                var serialized = new PlugInConfiguration();
                serialized.SetConfiguration(settings, null);
                var json = serialized.CustomConfiguration ?? "{}";
                var id = typeof(FixedItemOptionsPlugIn).GUID;
                var operations = this.ServiceProvider.GetRequiredService<PluginWriteOperations>();
                var preview = await operations.ReplaceFromPanelAsync(id, settings, json, false, null, default).ConfigureAwait(true);
                if (preview["confirmationToken"]?.GetValue<string>() is { } token)
                {
                    await operations.ReplaceFromPanelAsync(id, settings, json, true, token, default).ConfigureAwait(true);
                }
            }

            this._rules = [];
        }
        catch (AdminOperationException ex)
        {
            this._error = ex.Message;
        }
        catch (Exception ex)
        {
            this.ServiceProvider.GetService<ILogger<FixedOptionsChangeNotice>>()?.LogError(ex, "The notice about the fixed option rules couldn't be confirmed.");
            this._error = L("It couldn't be saved. Try again.", "Chưa lưu được. Hãy thử lại.");
        }
        finally
        {
            this._isBusy = false;
        }
    }
}
