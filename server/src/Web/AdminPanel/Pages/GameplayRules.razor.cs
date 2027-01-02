// <copyright file="GameplayRules.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel configuration page for per-map rules (14.1), bonus events (14.2), and combat limits (14.3).
/// </summary>
public partial class GameplayRules : ComponentBase
{
    private const int AllMaps = -1;
    internal const int DefaultMaxAttackSpeed = 200;
    internal const int MaxAttackSpeedLimit = ushort.MaxValue;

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
    private PlugInSettingsEdit? _playerRulesEdit;
    private int _respawnSeconds = PlayerRulesConfiguration.DefaultRespawnSeconds;
    private bool _dismantleCommandEnabled;
    private bool _killStreakExperienceEnabled;
    private bool _lowStorePriceWarningEnabled;
    private bool _defeatCountCommandEnabled;
    private bool _eventDailyLimitEnabled;
    private int _eventDailyLimit = 6;
    private int _maxAttackSpeed = DefaultMaxAttackSpeed;
    private bool _allowCastleSiegeSkillsOnOrdinaryMaps;
    private bool _isLoading = true;
    private bool _isSaving;
    private string? _savedMapRules;
    private string? _savedBonusEvents;
    private GameConfiguration? _game;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<GameplayRules> Logger { get; set; } = null!;

    [Inject]
    private HNMO.Interfaces.IServerProvider? ServerProvider { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private TimeZoneInfo BonusZone => HNMO.Interfaces.HnmoTime.ResolveZone(this._bonusConfig.TimeZone);

    private static T CloneConfig<T>(T value)
        where T : new() =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value)) ?? new T();

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            this._game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
            await this.LoadMapRulesAsync().ConfigureAwait(true);
            await this.LoadBonusEventsAsync().ConfigureAwait(true);
            await this.LoadCombatLimitsAsync().ConfigureAwait(true);
            await this.LoadMonsterAiAsync().ConfigureAwait(true);
            await this.LoadGuildLimitsAsync().ConfigureAwait(true);
            await this.LoadPlayerRulesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading gameplay rules."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task LoadMapRulesAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<MapRulesConfiguration>(this.PersistenceContextProvider, typeof(MapRulesPlugIn), default).ConfigureAwait(true);
        this._mapConfig = CloneConfig(saved ?? new MapRulesConfiguration());
        this._mapConfig.Enabled &= !exists || active;
        this._mapEdit = PlugInSettingsEdit.Of(typeof(MapRulesPlugIn), saved, this._mapConfig.Enabled, this._mapConfig);
        this._savedMapRules = JsonSerializer.Serialize(this._mapConfig);
    }

    private async Task LoadBonusEventsAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<BonusEventsConfiguration>(this.PersistenceContextProvider, typeof(BonusEventsPlugIn), default).ConfigureAwait(true);
        this._bonusConfig = CloneConfig(saved ?? new BonusEventsConfiguration());
        this._bonusConfig.Enabled &= !exists || active;
        this._bonusEdit = PlugInSettingsEdit.Of(typeof(BonusEventsPlugIn), saved, this._bonusConfig.Enabled, this._bonusConfig);
        this._savedBonusEvents = JsonSerializer.Serialize(this._bonusConfig);
    }

    private async Task LoadCombatLimitsAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<CombatLimitsConfiguration>(this.PersistenceContextProvider, typeof(CombatLimitsPlugIn), default).ConfigureAwait(true);
        this._combatConfig = CloneConfig(saved ?? new CombatLimitsConfiguration());
        this._combatConfig.Enabled &= !exists || active;
        this._combatEdit = PlugInSettingsEdit.Of(typeof(CombatLimitsPlugIn), saved, this._combatConfig.Enabled, this._combatConfig);
    }

    private async Task LoadMonsterAiAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<MonsterAiConfiguration>(this.PersistenceContextProvider, typeof(MonsterAiPlugIn), default).ConfigureAwait(true);
        this._monsterAiConfig = CloneConfig(saved ?? new MonsterAiConfiguration());
        this._monsterAiActive = !exists || active;
        this._monsterAiEdit = PlugInSettingsEdit.Of(typeof(MonsterAiPlugIn), saved, this._monsterAiActive, this._monsterAiConfig);
    }

    private async Task LoadGuildLimitsAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<GuildLimitsConfiguration>(this.PersistenceContextProvider, typeof(GuildLimitsPlugIn), default).ConfigureAwait(true);
        this._guildLimitsConfig = CloneConfig(saved ?? new GuildLimitsConfiguration());
        this._guildLimitsActive = !exists || active;
        this._guildLimitsEdit = PlugInSettingsEdit.Of(typeof(GuildLimitsPlugIn), saved, this._guildLimitsActive, this._guildLimitsConfig);
    }

    /// <summary>The map rules and bonus events on the page hold something which isn't saved yet.</summary>
    private bool HasUnsavedDropRules() => JsonSerializer.Serialize(this._mapConfig) != this._savedMapRules || JsonSerializer.Serialize(this._bonusConfig) != this._savedBonusEvents;

    private void ChooseMap(MapRuleEntry rule, int number)
    {
        rule.MapNumber = (short)number;
        rule.MapName = this._game?.Maps.FirstOrDefault(map => map.Number == number)?.Name.ToString() ?? string.Empty;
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

    private async Task SaveMapRulesAsync()
    {
        await this.SavePlugInAsync(this.LoadMapRulesAsync, this._mapEdit, this._mapConfig, this._mapConfig.Enabled, L("Saved per-map rules.", "Đã lưu luật bản đồ.")).ConfigureAwait(true);
        if (this.ServerProvider is not null)
        {
            foreach (var server in this.ServerProvider.Servers.OfType<HNMO.GameLogic.IGameServerContext>())
            {
                await MapRulesPlugIn.ApplyToMapsAsync(server).ConfigureAwait(true);
            }
        }
    }

    private Task SaveBonusEventsAsync() =>
        this.SavePlugInAsync(this.LoadBonusEventsAsync, this._bonusEdit, this._bonusConfig, this._bonusConfig.Enabled, L("Saved bonus event schedule.", "Đã lưu lịch Giờ vàng."));

    private Task SaveCombatLimitsAsync() =>
        this.SavePlugInAsync(this.LoadCombatLimitsAsync, this._combatEdit, this._combatConfig, this._combatConfig.Enabled, L("Saved combat damage limits.", "Đã lưu giới hạn chiến đấu."));

    private Task SaveMonsterAiAsync() =>
        this.SavePlugInAsync(this.LoadMonsterAiAsync, this._monsterAiEdit, this._monsterAiConfig, this._monsterAiActive, L("Saved monster AI rules.", "Đã lưu quy tắc AI quái vật."));

    private Task SaveGuildLimitsAsync() =>
        this.SavePlugInAsync(this.LoadGuildLimitsAsync, this._guildLimitsEdit, this._guildLimitsConfig, this._guildLimitsActive, L("Saved guild limits.", "Đã lưu giới hạn bang hội."));

    // The skills and quests which are switched off are in the same settings: they are read again, so that a change which
    // was made on the other page meanwhile stays.
    private async Task LoadPlayerRulesAsync()
    {
        var (exists, active, saved) = await PlugInSettings.ReadStoredAsync<PlayerRulesConfiguration>(this.PersistenceContextProvider, typeof(PlayerRulesPlugIn), default).ConfigureAwait(true);
        var rules = CloneConfig(active && saved is not null ? saved : new PlayerRulesConfiguration());
        this._playerRulesEdit = PlugInSettingsEdit.Of(typeof(PlayerRulesPlugIn), saved, !exists || active, rules);
        this._respawnSeconds = rules.RespawnSeconds;
        this._dismantleCommandEnabled = rules.DismantleCommandEnabled;
        this._killStreakExperienceEnabled = rules.KillStreakExperienceEnabled;
        this._lowStorePriceWarningEnabled = rules.LowStorePriceWarningEnabled;
        this._defeatCountCommandEnabled = rules.DefeatCountCommandEnabled;
        this._eventDailyLimitEnabled = rules.EventDailyLimitEnabled;
        this._eventDailyLimit = rules.EventDailyLimit;
        this._allowCastleSiegeSkillsOnOrdinaryMaps = rules.AllowCastleSiegeSkillsOnOrdinaryMaps;
        this._maxAttackSpeed = this.ReadStoredMaxAttackSpeed();
    }

    private int ReadStoredMaxAttackSpeed()
    {
        var attackMax = this._game?.Attributes.FirstOrDefault(a => a.Id == Stats.AttackSpeed.Id)?.MaximumValue;
        var magicMax = this._game?.Attributes.FirstOrDefault(a => a.Id == Stats.MagicSpeed.Id)?.MaximumValue;
        var current = Math.Max(attackMax ?? DefaultMaxAttackSpeed, magicMax ?? DefaultMaxAttackSpeed);
        return Math.Clamp((int)Math.Round(current, MidpointRounding.AwayFromZero), DefaultMaxAttackSpeed, MaxAttackSpeedLimit);
    }

    private async Task SavePlayerRulesAsync()
    {
        var rules = await this.ReadPlayerRulesAsync().ConfigureAwait(true);
        rules.RespawnSeconds = Math.Clamp(this._respawnSeconds, 1, PlayerRulesConfiguration.MaximumRespawnSeconds);
        rules.DismantleCommandEnabled = this._dismantleCommandEnabled;
        rules.KillStreakExperienceEnabled = this._killStreakExperienceEnabled;
        rules.LowStorePriceWarningEnabled = this._lowStorePriceWarningEnabled;
        rules.DefeatCountCommandEnabled = this._defeatCountCommandEnabled;
        rules.EventDailyLimitEnabled = this._eventDailyLimitEnabled;
        rules.EventDailyLimit = Math.Clamp(this._eventDailyLimit, 0, 100);
        if (!HNMO.GameLogic.PlugIns.ClassicRules.Active)
        {
            rules.AllowCastleSiegeSkillsOnOrdinaryMaps = this._allowCastleSiegeSkillsOnOrdinaryMaps;
        }

        var targetMaxSpeed = Math.Clamp(this._maxAttackSpeed, DefaultMaxAttackSpeed, MaxAttackSpeedLimit);
        await this.SavePlugInAsync(this.LoadPlayerRulesAsync, this._playerRulesEdit, rules, true, L("Saved.", "Đã lưu.")).ConfigureAwait(true);

        if (this._game is { } game)
        {
            var attackDef = game.Attributes.FirstOrDefault(a => a.Id == Stats.AttackSpeed.Id);
            var magicDef = game.Attributes.FirstOrDefault(a => a.Id == Stats.MagicSpeed.Id);
            var changed = (attackDef is not null && Math.Abs((attackDef.MaximumValue ?? 0) - targetMaxSpeed) > 0.01f)
                || (magicDef is not null && Math.Abs((magicDef.MaximumValue ?? 0) - targetMaxSpeed) > 0.01f);
            if (changed)
            {
                if (attackDef is not null)
                {
                    attackDef.MaximumValue = targetMaxSpeed;
                }

                if (magicDef is not null)
                {
                    magicDef.MaximumValue = targetMaxSpeed;
                }

                if (await this.ConfigurationSource.GetContextAsync().ConfigureAwait(true) is { } settingsContext)
                {
                    await settingsContext.SaveChangesAsync().ConfigureAwait(true);
                }

                (this.Services.GetService(typeof(IPendingRestartCoordinator)) as IPendingRestartCoordinator)?.MarkRestartRequired("default", RestartRequiredDomain.Settings);
                this._maxAttackSpeed = targetMaxSpeed;
            }
        }

        if (!HNMO.GameLogic.PlugIns.ClassicRules.Active
            && this.ServerProvider is { } provider)
        {
            var contexts = provider.Servers.OfType<HNMO.GameLogic.IGameServerContextProvider>().Select(s => (HNMO.GameLogic.IGameContext)s.Context).ToList();
            await PlayerRulesPlugIn.BroadcastCastleSiegeSkillRuleAsync(contexts, rules.AllowCastleSiegeSkillsOnOrdinaryMaps).ConfigureAwait(true);
        }
    }

    private async Task<PlayerRulesConfiguration> ReadPlayerRulesAsync()
    {
        var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<PlayerRulesConfiguration>(this.PersistenceContextProvider, typeof(PlayerRulesPlugIn), default).ConfigureAwait(true);
        return CloneConfig(isActive && saved is not null ? saved : new PlayerRulesConfiguration());
    }

    private async Task SavePlugInAsync(Func<Task> reload, PlugInSettingsEdit? edit, object cfg, bool isActive, string successMessage)
    {
        this._isSaving = true;
        try
        {
            using var pageSave = PageSave.Begin(this.Services, this.Navigation);
            await edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, isActive).ConfigureAwait(true);
            this.ToastService.ShowSuccess(successMessage);

            // Only this part is read again, so what was changed in the others and isn't saved yet stays.
            await reload().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Failed saving gameplay rules configuration."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
