// <copyright file="GameplayRules.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel configuration page for per-map rules (14.1), bonus events (14.2), and combat limits (14.3).
/// </summary>
public partial class GameplayRules : ComponentBase
{
    private MapRulesConfiguration _mapConfig = new();
    private BonusEventsConfiguration _bonusConfig = new();
    private CombatLimitsConfiguration _combatConfig = new();
    private MonsterAiConfiguration _monsterAiConfig = new();
    private bool _monsterAiActive = true;
    private GuildLimitsConfiguration _guildLimitsConfig = new();
    private bool _guildLimitsActive = true;
    private PlugInSettingsEdit? _mapEdit;
    private PlugInSettingsEdit? _bonusEdit;
    private PlugInSettingsEdit? _combatEdit;
    private PlugInSettingsEdit? _monsterAiEdit;
    private PlugInSettingsEdit? _guildLimitsEdit;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<GameplayRules> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string SydneyTime(DateTime utc) =>
        HNMO.Interfaces.HostSettings.ConvertFromUtc(utc)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static T CloneConfig<T>(T value)
        where T : new() =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value)) ?? new T();

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (mapExists, mapActive, mapSaved) = await PlugInSettings.ReadStoredAsync<MapRulesConfiguration>(this.PersistenceContextProvider, typeof(MapRulesPlugIn), default).ConfigureAwait(true);
            var (bonusExists, bonusActive, bonusSaved) = await PlugInSettings.ReadStoredAsync<BonusEventsConfiguration>(this.PersistenceContextProvider, typeof(BonusEventsPlugIn), default).ConfigureAwait(true);
            var (combatExists, combatActive, combatSaved) = await PlugInSettings.ReadStoredAsync<CombatLimitsConfiguration>(this.PersistenceContextProvider, typeof(CombatLimitsPlugIn), default).ConfigureAwait(true);
            var (monsterAiExists, monsterAiActive, monsterAiSaved) = await PlugInSettings.ReadStoredAsync<MonsterAiConfiguration>(this.PersistenceContextProvider, typeof(MonsterAiPlugIn), default).ConfigureAwait(true);
            var (guildExists, guildActive, guildSaved) = await PlugInSettings.ReadStoredAsync<GuildLimitsConfiguration>(this.PersistenceContextProvider, typeof(GuildLimitsPlugIn), default).ConfigureAwait(true);

            this._mapConfig = CloneConfig(mapSaved ?? new MapRulesConfiguration());
            if (mapExists && !mapActive)
            {
                this._mapConfig.Enabled = false;
            }

            this._mapEdit = PlugInSettingsEdit.Of(typeof(MapRulesPlugIn), mapSaved, this._mapConfig.Enabled, this._mapConfig);

            this._bonusConfig = CloneConfig(bonusSaved ?? new BonusEventsConfiguration());
            if (bonusExists && !bonusActive)
            {
                this._bonusConfig.Enabled = false;
            }

            this._bonusEdit = PlugInSettingsEdit.Of(typeof(BonusEventsPlugIn), bonusSaved, this._bonusConfig.Enabled, this._bonusConfig);

            this._combatConfig = CloneConfig(combatSaved ?? new CombatLimitsConfiguration());
            if (combatExists && !combatActive)
            {
                this._combatConfig.Enabled = false;
            }

            this._combatEdit = PlugInSettingsEdit.Of(typeof(CombatLimitsPlugIn), combatSaved, this._combatConfig.Enabled, this._combatConfig);

            this._monsterAiConfig = CloneConfig(monsterAiSaved ?? new MonsterAiConfiguration());
            this._monsterAiActive = !monsterAiExists || monsterAiActive;
            this._monsterAiEdit = PlugInSettingsEdit.Of(typeof(MonsterAiPlugIn), monsterAiSaved, this._monsterAiActive, this._monsterAiConfig);

            this._guildLimitsConfig = CloneConfig(guildSaved ?? new GuildLimitsConfiguration());
            this._guildLimitsActive = !guildExists || guildActive;
            this._guildLimitsEdit = PlugInSettingsEdit.Of(typeof(GuildLimitsPlugIn), guildSaved, this._guildLimitsActive, this._guildLimitsConfig);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading gameplay rules.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void AddMapRule() => this._mapConfig.Rules.Add(new MapRuleEntry { MapNumber = 0, MapName = "Lorencia" });

    private void AddBonusEvent() => this._bonusConfig.Events.Add(new BonusEventEntry { StartTimeSydney = "20:00", DurationMinutes = 60, ExpBonusPercent = 50 });

    private void ApplySeason6BonusWindows()
    {
        this._bonusConfig.Enabled = true;
        this._bonusConfig.AnnounceInChat = true;
        this._bonusConfig.Events.Clear();
        foreach (var start in new[] { "02:00", "08:00", "14:00", "20:00" })
        {
            this._bonusConfig.Events.Add(new BonusEventEntry
            {
                NameEn = "Season 6 Bonus Event",
                NameVi = "Giờ Vàng Season 6",
                StartTimeSydney = start,
                DurationMinutes = 120,
                ExpBonusPercent = 50,
                ItemDropBonusPercent = 15,
                ZenDropBonusPercent = 0,
                Enabled = true,
            });
        }
    }

    private Task SaveMapRulesAsync() =>
        this.SavePlugInAsync(this._mapEdit, this._mapConfig, this._mapConfig.Enabled, L("Saved per-map rules.", "Đã lưu luật bản đồ."));

    private Task SaveBonusEventsAsync() =>
        this.SavePlugInAsync(this._bonusEdit, this._bonusConfig, this._bonusConfig.Enabled, L("Saved bonus event schedule.", "Đã lưu lịch Giờ vàng."));

    private Task SaveCombatLimitsAsync() =>
        this.SavePlugInAsync(this._combatEdit, this._combatConfig, this._combatConfig.Enabled, L("Saved combat damage limits.", "Đã lưu giới hạn chiến đấu."));

    private Task SaveMonsterAiAsync() =>
        this.SavePlugInAsync(this._monsterAiEdit, this._monsterAiConfig, this._monsterAiActive, L("Saved monster AI rules.", "Đã lưu quy tắc AI quái vật."));

    private Task SaveGuildLimitsAsync() =>
        this.SavePlugInAsync(this._guildLimitsEdit, this._guildLimitsConfig, this._guildLimitsActive, L("Saved guild limits.", "Đã lưu giới hạn bang hội."));

    private async Task SavePlugInAsync(PlugInSettingsEdit? edit, object cfg, bool isActive, string successMessage)
    {
        this._isSaving = true;
        try
        {
            await edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, isActive).ConfigureAwait(true);
            this.ToastService.ShowSuccess(successMessage);
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed saving gameplay rules configuration.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
