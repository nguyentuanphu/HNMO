// <copyright file="RankingsSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="PlayerRankingPlugIn"/> (in-game Player Rankings and bulk Add Stats window).
/// </summary>
public partial class RankingsSettings : ComponentBase
{
    private PlayerRankingConfiguration? _configuration;
    private bool _isActive = true;
    private PlugInSettingsEdit? _edit;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<RankingsSettings> Logger { get; set; } = null!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private string L(string en, string vi) => IsVi ? vi : en;

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<PlayerRankingConfiguration>(
                this.PersistenceContextProvider,
                typeof(PlayerRankingPlugIn),
                default).ConfigureAwait(true);
            this._isActive = isActive;
            this._edit = PlugInSettingsEdit.Of(typeof(PlayerRankingPlugIn), saved, isActive);
            var cfg = saved ?? new PlayerRankingConfiguration();
            this._configuration = JsonSerializer.Deserialize<PlayerRankingConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new PlayerRankingConfiguration();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Player Ranking settings.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            cfg.TopCount = Math.Clamp(cfg.TopCount, 5, 100);
            cfg.CacheSeconds = Math.Clamp(cfg.CacheSeconds, 0, 300);

            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            this.ToastService.ShowSuccess(this.L("Saved Player Rankings & Add Stats settings.", "Đã lưu cài đặt Bảng xếp hạng & Cộng điểm."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Player Rankings settings.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
