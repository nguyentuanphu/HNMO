// <copyright file="RankingsSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration page for <see cref="PlayerRankingPlugIn"/> (in-game Player Rankings and bulk Add Stats window).
/// </summary>
public partial class RankingsSettings : ComponentBase, IDisposable
{
    private const string FirstDrawName = "rankings-settings";

    private PlayerRankingConfiguration? _configuration;
    private IDisposable? _firstDraw;
    private bool _isActive = true;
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

    [Inject]
    private IServiceProvider? ServiceProvider { get; set; }

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void Dispose() => this._firstDraw?.Dispose();

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        if (this.ServiceProvider is { } services)
        {
            this._firstDraw = FirstDraw.Keep(services, FirstDrawName, () => this._configuration is { } cfg ? new RankingsSettingsDraw(this._isActive, cfg) : null);
            if (FirstDraw.Take<RankingsSettingsDraw>(services, FirstDrawName) is { } restored)
            {
                this._isActive = restored.IsActive;
                this._configuration = restored.Configuration;
                this._isLoading = false;
                return Task.CompletedTask;
            }
        }

        return this.LoadAsync();
    }

    private sealed record RankingsSettingsDraw(bool IsActive, PlayerRankingConfiguration Configuration);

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
            var cfg = saved ?? new PlayerRankingConfiguration();
            this._configuration = JsonSerializer.Deserialize<PlayerRankingConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new PlayerRankingConfiguration();
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Player Ranking settings.");
            this.ToastService.ShowError(ex.Message);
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

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(PlayerRankingPlugIn).GUID;

            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<PlayerRankingConfiguration>(
                this.PersistenceContextProvider,
                typeof(PlayerRankingPlugIn),
                default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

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
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
