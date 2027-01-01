// <copyright file="BotsSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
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
    private byte _mostCharactersPerAccount;
    private bool _isActive;
    private bool _savedActive;
    private PlugInSettingsEdit? _edit;
    private int _savedAccounts;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _botMonitorAvailable;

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

            this._mostCharactersPerAccount = gameConfiguration?.MaximumCharactersPerAccount ?? 0;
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
                this._configuration.MaxWearItemLevel = this._configuration.GetEffectiveMaxWearItemLevel();
            }
            else
            {
                this._isActive = this._savedActive = false;
                this._configuration = new BotConfiguration();
            }

            this._edit = new PlugInSettingsEdit(
                typeof(BotFeaturePlugIn),
                this._configuration,
                stored => stored.GetConfiguration<BotConfiguration>(new ByDataSourceReferenceHandler(this.GameConfigurationSource)),
                !string.IsNullOrWhiteSpace(persisted?.CustomConfiguration),
                this._isActive,
                new ByDataSourceReferenceHandler(this.GameConfigurationSource));

            this._savedAccounts = this._configuration.NumberOfAccounts;
            if (this.ServiceProvider.GetService(typeof(BotAccountService)) is BotAccountService botService)
            {
                this._botMonitorAvailable = botService.IsBotFeatureAvailable();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._configuration = new BotConfiguration();
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading Bots settings."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    /// <summary>Gets the result of the settings in one sentence; the places of the servers may allow fewer.</summary>
    private string Summary(BotConfiguration cfg)
    {
        if (!this._isActive || !cfg.Enabled)
        {
            return L("No bots come online.", "Không có bot nào online.");
        }

        var charactersPerAccount = cfg.GetEffectiveCharactersPerAccount(this._mostCharactersPerAccount);
        var most = BotLimit.GetAccounts(Math.Clamp(cfg.NumberOfAccounts, 0, 1000), charactersPerAccount) * charactersPerAccount;
        var share = cfg.GetEffectiveBotCapacityPercent();
        if (most == 0)
        {
            return L("No bot accounts are made.", "Không tạo tài khoản bot nào.");
        }

        var fewest = (int)Math.Round(most * Math.Clamp(cfg.MinOnlineSharePercent, 0, 100) / 100.0);
        return cfg.PresenceRotation && fewest < most
            ? string.Format(L("Up to {0:N0} bots in the evening and about {1:N0} at the quietest hour, but never more than {2}% of a server's places.", "Buổi tối tối đa {0:N0} bot, lúc vắng nhất khoảng {1:N0} bot, nhưng không quá {2}% số chỗ của server."), most, fewest, share)
            : string.Format(L("Up to {0:N0} bots, day and night, but never more than {1}% of a server's places.", "Tối đa {0:N0} bot cả ngày đêm, nhưng không quá {1}% số chỗ của server."), most, share);
    }

    private string HostCapacitySummary(BotConfiguration cfg)
    {
        var cores = Math.Max(1, Environment.ProcessorCount);
        var totalRamBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var ramGb = Math.Max(0.5, Math.Round(totalRamBytes / (1024.0 * 1024.0 * 1024.0), 1));
        var safeCeiling = GameplayBalanceConfigValidator.CalculateSafeBotCeiling(
            new HostHardwareProfile(cores, ramGb),
            BotLimit.Maximum);
        var charactersPerAccount = cfg.GetEffectiveCharactersPerAccount(this._mostCharactersPerAccount);
        var requested = this._isActive && cfg.Enabled
            ? BotLimit.GetAccounts(Math.Clamp(cfg.NumberOfAccounts, 0, 1000), charactersPerAccount) * charactersPerAccount
            : 0;
        var targetCount = Math.Max(requested, safeCeiling);
        var footprint = BotPopulationCapacityAdvisor.Evaluate(
            new BotCapacityAdvisorInput(targetCount, 1, Math.Max(targetCount, 1), 100.0, true, []));

        return string.Format(
            L("This computer ({0} CPU cores, {1:0.#} GB RAM) can safely carry up to {2:N0} bots (~{3:0.##} CPU cores, ~{4:0} MB RAM).",
              "Máy chủ này ({0} nhân CPU, {1:0.#} GB RAM) có thể gánh an toàn tối đa {2:N0} bot (~{3:0.##} nhân CPU, ~{4:0} MB RAM)."),
            cores,
            ramGb,
            safeCeiling,
            footprint.EstimatedCpuCores,
            footprint.EstimatedRamMb);
    }

    private string GetMapCheckboxId(int index, GameMapDefinition map)
    {
        var baseId = map.Discriminator == 0
            ? $"bots-map-{map.Number}"
            : $"bots-map-{map.Number}-{map.Discriminator}";
        return this._availableMaps.Count(m => m.Number == map.Number && m.Discriminator == map.Discriminator) > 1
            ? $"{baseId}-{index}"
            : baseId;
    }

    private void ToggleForbiddenMap(GameMapDefinition map, bool forbidden)
    {
        if (this._configuration is null)
        {
            return;
        }

        if (forbidden)
        {
            if (this._configuration.MapsForbiddenForBots.All(m => m.Number != map.Number || m.Discriminator != map.Discriminator))
            {
                this._configuration.MapsForbiddenForBots.Add(map);
            }
        }
        else
        {
            var existing = this._configuration.MapsForbiddenForBots
                .Where(m => m.Number == map.Number && m.Discriminator == map.Discriminator)
                .ToList();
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

        cfg.MaxCharactersPerAccount = BotConfiguration.ClampCharactersPerAccount(cfg.MaxCharactersPerAccount);
        cfg.NumberOfAccounts = Math.Clamp(cfg.NumberOfAccounts, 0, 1000);
        if (cfg.NumberOfAccounts != this._savedAccounts)
        {
            // A higher number which was saved before stays, it counts again when the host linked an account.
            cfg.NumberOfAccounts = BotLimit.GetAccounts(cfg.NumberOfAccounts, cfg.GetEffectiveCharactersPerAccount(this._mostCharactersPerAccount));
        }

        cfg.BotCapacityPercent = cfg.GetEffectiveBotCapacityPercent();
        cfg.MinOnlineSharePercent = Math.Clamp(cfg.MinOnlineSharePercent, 0, 100);
        cfg.JewelStockPerKind = cfg.GetEffectiveJewelStockPerKind();
        cfg.PotionStockCharges = cfg.GetEffectivePotionStockCharges();
        cfg.MaximumPurchasesPerDay = Math.Clamp(cfg.MaximumPurchasesPerDay, 0, 100);
        cfg.MaxWearItemLevel = cfg.GetEffectiveMaxWearItemLevel();
        cfg.ProofOfConceptAccounts = cfg.ProofOfConceptAccounts?.Trim() ?? string.Empty;

        this._isSaving = true;
        try
        {
            // The references are resolved by the loaded configuration; a save elsewhere may have unloaded it.
            await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            await this.LoadAsync().ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Saved Bots & AI Population settings.", "Đã lưu cài đặt Bot & Người chơi AI."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving Bots settings."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
