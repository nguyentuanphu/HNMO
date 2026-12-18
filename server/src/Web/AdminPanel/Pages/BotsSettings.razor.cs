// <copyright file="BotsSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Consolidated AdminPanel page for <see cref="BotFeaturePlugIn"/> settings and live bot monitoring.
/// </summary>
public partial class BotsSettings : ComponentBase
{
    private BotConfiguration? _configuration;
    private IReadOnlyList<GameMapDefinition> _availableMaps = [];
    private bool _isActive;
    private bool _savedActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _botMonitorAvailable;
    private bool _forbidBossAndGoldenTargets = true;
    private int _maxWearItemLevel = 9;
    private bool _allowExcellentGear = true;
    private bool _allowAncientGear;
    private bool _autoEquipMilestoneWings = true;
    private bool _hideBotsFromPublicListings = true;
    private bool _includeBotsInLoadIndicators = true;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<BotsSettings> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var gameConfiguration = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            this._availableMaps = (gameConfiguration?.Maps ?? [])
                .OrderBy(m => m.Number)
                .ToList();

            var row = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(BotFeaturePlugIn).GUID);
            PlugInConfiguration? persisted = row;
            if (row is not null)
            {
                using var context = this.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
                if (await context.GetByIdAsync<PlugInConfiguration>(row.GetId()).ConfigureAwait(true) is { } stored)
                {
                    persisted = stored;
                }
            }

            if (persisted is not null)
            {
                this._isActive = this._savedActive = persisted.IsActive;
                this._configuration = persisted.GetConfiguration<BotConfiguration>(new ByDataSourceReferenceHandler(this.GameConfigurationSource))
                    ?? new BotConfiguration();
                this.LoadFairnessAndVisibilityOptions(persisted.CustomConfiguration);
            }
            else
            {
                this._isActive = this._savedActive = false;
                this._configuration = new BotConfiguration();
                this.LoadFairnessAndVisibilityOptions(null);
            }

            if (this.ServiceProvider.GetService(typeof(BotAccountService)) is BotAccountService botService)
            {
                this._botMonitorAvailable = botService.IsBotFeatureAvailable();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.Logger.LogError(ex, "Error loading Bots settings.");
            this._configuration = new BotConfiguration();
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void ToggleForbiddenMap(GameMapDefinition map, bool forbidden)
    {
        if (this._configuration is null)
        {
            return;
        }

        if (forbidden)
        {
            if (this._configuration.MapsForbiddenForBots.All(m => m.Number != map.Number))
            {
                this._configuration.MapsForbiddenForBots.Add(map);
            }
        }
        else
        {
            var existing = this._configuration.MapsForbiddenForBots.Where(m => m.Number == map.Number).ToList();
            foreach (var item in existing)
            {
                this._configuration.MapsForbiddenForBots.Remove(item);
            }
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        cfg.NumberOfAccounts = Math.Clamp(cfg.NumberOfAccounts, 0, 1000);
        cfg.MaxCharactersPerAccount = BotConfiguration.ClampCharactersPerAccount(cfg.MaxCharactersPerAccount);
        cfg.BotCapacityPercent = cfg.GetEffectiveBotCapacityPercent();
        cfg.MinOnlineSharePercent = Math.Clamp(cfg.MinOnlineSharePercent, 0, 100);
        cfg.JewelStockPerKind = cfg.GetEffectiveJewelStockPerKind();
        cfg.PotionStockCharges = cfg.GetEffectivePotionStockCharges();
        cfg.ProofOfConceptAccounts = cfg.ProofOfConceptAccounts?.Trim() ?? string.Empty;

        this._isSaving = true;
        try
        {
            this._maxWearItemLevel = Math.Clamp(this._maxWearItemLevel, 0, 15);
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, new ByDataSourceReferenceHandler(this.GameConfigurationSource));
            var json = this.MergeFairnessAndVisibilityOptions(serialized.CustomConfiguration ?? "{}");
            var id = typeof(BotFeaturePlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            if (this._isActive != this._savedActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            await this.LoadAsync().ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Saved Bots & AI Population settings.", "Đã lưu cài đặt Bot & Người chơi AI."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.Logger.LogError(ex, "Error saving Bots settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private void LoadFairnessAndVisibilityOptions(string? customConfigurationJson)
    {
        this._forbidBossAndGoldenTargets = true;
        this._maxWearItemLevel = 9;
        this._allowExcellentGear = true;
        this._allowAncientGear = false;
        this._autoEquipMilestoneWings = true;
        this._hideBotsFromPublicListings = true;
        this._includeBotsInLoadIndicators = true;

        if (string.IsNullOrWhiteSpace(customConfigurationJson))
        {
            return;
        }

        try
        {
            if (JsonNode.Parse(customConfigurationJson) is not JsonObject obj)
            {
                return;
            }

            this._forbidBossAndGoldenTargets = ReadBool(obj, "ForbidBossAndGoldenTargets", true);
            this._maxWearItemLevel = Math.Clamp(ReadInt(obj, "MaxWearItemLevel", 9), 0, 15);
            this._allowExcellentGear = ReadBool(obj, "AllowExcellentGear", true);
            this._allowAncientGear = ReadBool(obj, "AllowAncientGear", false);
            this._autoEquipMilestoneWings = ReadBool(obj, "AutoEquipMilestoneWings", true);
            this._hideBotsFromPublicListings = ReadBool(obj, "HideBotsFromPublicListings", true);
            this._includeBotsInLoadIndicators = ReadBool(obj, "IncludeBotsInLoadIndicators", true);
        }
        catch (JsonException)
        {
            // Keep safe defaults if legacy JSON could not be parsed for optional fields.
        }
    }

    private string MergeFairnessAndVisibilityOptions(string baseJson)
    {
        var obj = JsonNode.Parse(baseJson) as JsonObject ?? new JsonObject();
        obj["ForbidBossAndGoldenTargets"] = this._forbidBossAndGoldenTargets;
        obj["MaxWearItemLevel"] = Math.Clamp(this._maxWearItemLevel, 0, 15);
        obj["AllowExcellentGear"] = this._allowExcellentGear;
        obj["AllowAncientGear"] = this._allowAncientGear;
        obj["AutoEquipMilestoneWings"] = this._autoEquipMilestoneWings;
        obj["HideBotsFromPublicListings"] = this._hideBotsFromPublicListings;
        obj["IncludeBotsInLoadIndicators"] = this._includeBotsInLoadIndicators;
        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static bool ReadBool(JsonObject obj, string key, bool fallback)
    {
        foreach (var (prop, node) in obj)
        {
            if (string.Equals(prop, key, StringComparison.OrdinalIgnoreCase) && node is JsonValue v && v.TryGetValue<bool>(out var value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        foreach (var (prop, node) in obj)
        {
            if (string.Equals(prop, key, StringComparison.OrdinalIgnoreCase) && node is JsonValue v && v.TryGetValue<int>(out var value))
            {
                return value;
            }
        }

        return fallback;
    }
}
