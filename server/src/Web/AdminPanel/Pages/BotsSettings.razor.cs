// <copyright file="BotsSettings.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Resets;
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
    private int _maxLevel = 400;
    private int _maxResets;
    private int _maxPlayers = 1000;
    private bool _isActive;
    private bool _savedActive;
    private PlugInSettingsEdit? _edit;
    private int _savedAccounts;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _botMonitorAvailable;
    private bool _resetsEnabled;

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

    private static bool IsVietnamese =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private static string L(string en, string vi) => IsVietnamese ? vi : en;

    private static long TotalRamMb => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024L * 1024L);

    private BotCapacityAdvisorResult EvaluateCapacity(BotConfiguration cfg)
    {
        var charsPerAccount = cfg.GetEffectiveCharactersPerAccount(this._mostCharactersPerAccount);
        return BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            Math.Clamp(cfg.NumberOfAccounts, 0, 1000),
            charsPerAccount,
            this._maxPlayers,
            cfg.GetEffectiveBotCapacityPercent(),
            BotLimit.Maximum,
            cfg.MapsForbiddenForBots.Select(m => m.Number),
            this._availableMaps.Select(m => m.Number),
            Environment.ProcessorCount,
            TotalRamMb));
    }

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
            this._maxLevel = gameConfiguration?.MaximumLevel is > 0 ? gameConfiguration.MaximumLevel : 400;
            this._resetsEnabled = false;
            this._maxResets = 0;
            var resetRow = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(ResetFeaturePlugIn).GUID);
            if (resetRow is { IsActive: true })
            {
                this._resetsEnabled = true;
                var resetCfg = resetRow.GetConfiguration<ResetConfiguration>(new ByDataSourceReferenceHandler(this.GameConfigurationSource));
                this._maxResets = resetCfg?.ResetLimit is > 0 ? resetCfg.ResetLimit.Value : 0;
            }
            using (var gsContext = this.PersistenceContextProvider.CreateNewTypedContext(typeof(GameServerDefinition), false, gameConfiguration))
            {
                var serverDefs = await gsContext.GetAsync<GameServerDefinition>().ConfigureAwait(true);
                var totalMaxPlayers = serverDefs.Sum(d => d.ServerConfiguration?.MaximumPlayers ?? 0);
                this._maxPlayers = totalMaxPlayers > 0 ? totalMaxPlayers : 1000;
            }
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

        if (cfg.CrowdPatternEnabled)
        {
            var peakStart = Math.Clamp(cfg.CrowdPeakStartHour, 0, 23);
            var peakEnd = Math.Clamp(cfg.CrowdPeakEndHour, 0, 23);
            var peak = BotCrowdPolicy.GetTarget(cfg, most, this._maxPlayers, peakStart, 0);
            return peakStart == peakEnd
                ? string.Format(L("Up to {0:N0} bots all day, fewer when many real players are online, and never more than {1}% of a server's places.", "Cả ngày tối đa {0:N0} bot, ít hơn khi có nhiều người chơi thật, và không quá {1}% số chỗ của server."), peak, share)
                : string.Format(L("Up to {0:N0} bots from {1}:00 to {2}:00 and about {3:N0} in the other hours, fewer when many real players are online, and never more than {4}% of a server's places.", "Từ {1}:00 đến {2}:00 tối đa {0:N0} bot, giờ khác khoảng {3:N0} bot, ít hơn khi có nhiều người chơi thật, và không quá {4}% số chỗ của server."), peak, peakStart, peakEnd, BotCrowdPolicy.GetTarget(cfg, most, this._maxPlayers, peakEnd, 0), share);
        }

        var fewest = (int)Math.Round(most * Math.Clamp(cfg.MinOnlineSharePercent, 0, 100) / 100.0);
        return cfg.PresenceRotation && fewest < most
            ? string.Format(L("Up to {0:N0} bots in the evening and about {1:N0} at the quietest hour, but never more than {2}% of a server's places.", "Buổi tối tối đa {0:N0} bot, lúc vắng nhất khoảng {1:N0} bot, nhưng không quá {2}% số chỗ của server."), most, fewest, share)
            : string.Format(L("Up to {0:N0} bots, day and night, but never more than {1}% of a server's places.", "Tối đa {0:N0} bot cả ngày đêm, nhưng không quá {1}% số chỗ của server."), most, share);
    }

    /// <summary>Gets what the chosen gear means, together with the other limits of the host.</summary>
    private string GearSummary(BotConfiguration cfg)
    {
        var ceiling = cfg.GetGearCeiling();
        if (ceiling.Preset.Id == BotGearTierPresetId.Natural)
        {
            return L("Bots wear what they find and upgrade it themselves, within the limits below.", "Bot mặc đồ tự nhặt và tự nâng cấp, trong các giới hạn bên dưới.");
        }

        return string.Format(
            L("New bots start with items of +{0} to +{1}. Bots you already have change one worn item at a time while they play; items above +{1} are lowered for good. An item only goes as high as the bot's stats allow. Wings up to tier {2}. {3}", "Bot mới có đồ từ +{0} đến +{1}. Bot đã có đổi dần từng món đang mặc trong lúc chơi; đồ trên +{1} bị hạ cấp luôn. Mỗi món chỉ lên tới mức chỉ số của bot cho phép. Cánh tối đa cấp {2}. {3}"),
            ceiling.EffectiveMinItemLevel,
            ceiling.EffectiveMaxItemLevel,
            ceiling.EffectiveMaxWingTier,
            ceiling.EffectiveExcellentAllowed
                ? L("Excellent items are allowed.", "Được mặc đồ Hoàn Hảo.")
                : L("No Excellent items: a worn one stays until the bot finds another item for its place.", "Không mặc đồ Hoàn Hảo: món đang mặc còn giữ cho tới khi bot nhặt được món khác thay vào."));
    }

    private void FillInPattern(BotConfiguration cfg) => cfg.ApplyPopulationPreset(BotCrowdPolicy.GetPattern(cfg), this._maxPlayers, BotLimit.Maximum);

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
        cfg.CrowdPeakStartHour = Math.Clamp(cfg.CrowdPeakStartHour, 0, 23);
        cfg.CrowdPeakEndHour = Math.Clamp(cfg.CrowdPeakEndHour, 0, 23);
        cfg.JewelStockPerKind = cfg.GetEffectiveJewelStockPerKind();
        cfg.PotionStockCharges = cfg.GetEffectivePotionStockCharges();
        cfg.MaximumPurchasesPerDay = Math.Clamp(cfg.MaximumPurchasesPerDay, 0, 100);
        cfg.MaxWearItemLevel = cfg.GetEffectiveMaxWearItemLevel();
        if (cfg.MinLevel is { } minLevel)
        {
            cfg.MinLevel = Math.Clamp(minLevel, 1, this._maxLevel);
        }

        if (cfg.MaxLevel is { } maxLevel)
        {
            cfg.MaxLevel = Math.Clamp(maxLevel, 1, this._maxLevel);
        }

        if (cfg.MinLevel is { } effMinLevel && cfg.MaxLevel is { } effMaxLevel && effMinLevel > effMaxLevel)
        {
            (cfg.MinLevel, cfg.MaxLevel) = (effMaxLevel, effMinLevel);
        }

        if (cfg.MinResets is { } minResets)
        {
            cfg.MinResets = this._maxResets > 0 ? Math.Clamp(minResets, 0, this._maxResets) : Math.Max(0, minResets);
        }

        if (cfg.MaxResets is { } maxResets)
        {
            cfg.MaxResets = this._maxResets > 0 ? Math.Clamp(maxResets, 0, this._maxResets) : Math.Max(0, maxResets);
        }

        if (cfg.MinResets is { } effMinResets && cfg.MaxResets is { } effMaxResets && effMinResets > effMaxResets)
        {
            (cfg.MinResets, cfg.MaxResets) = (effMaxResets, effMinResets);
        }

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
