// <copyright file="ConfigHelper.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Friendly AdminPanel Config Helper for Skill Mana/AG/Buff Duration, Drop-Rate, Chaos Mix,
/// Per-Map Monster Tuning, and Event/Boss Schedule presets (<c>UX-RAW-01</c>, <c>UX-RAW-02</c>, <c>UX-RAW-03</c>).
/// </summary>
public partial class ConfigHelper : ComponentBase, IAsyncDisposable
{
    private CancellationTokenSource? _disposeCts;
    private IContext? _persistenceContext;
    private GameConfiguration? _gameConfiguration;
    private List<Skill> _skills = [];

    private bool _isLoading = true;
    private bool _isSaving;
    private string? _statusMessage;
    private bool _statusIsError;

    private string _selectedSkillPresetId = "classic-standard";
    private double _manaMultiplier = 1.00;
    private double _abilityMultiplier = 1.00;
    private double _buffDurationMultiplier = 1.00;
    private string _skillFilter = string.Empty;

    private string _selectedDropPresetId = "balanced-official";
    private double _dropChanceMultiplier = 1.00;
    private ConfigHelperPresetService.DropPresetScope _dropScope = ConfigHelperPresetService.DropPresetScope.All;
    private bool _applyGeneralDropSettings = true;
    private int _itemDropDurationSeconds = 60;
    private int _moneyDropDurationSeconds = 45;
    private byte _maxItemOptionLevel = 4;
    private byte _excellentDropLevelDelta = 25;

    private string _selectedChaosPresetId = "balanced-standard";
    private double _chaosSuccessMultiplier = 1.00;
    private double _chaosZenMultiplier = 1.00;
    private byte _chaosMaxSuccessCap = 85;
    private ConfigHelperPresetService.ChaosMixPresetScope _chaosScope = ConfigHelperPresetService.ChaosMixPresetScope.ChaosMachineOnly;

    private string _selectedMonsterPresetId = "balanced-vanilla";
    private ConfigHelperPresetService.MonsterMapScope _monsterMapScope = ConfigHelperPresetService.MonsterMapScope.StarterMaps;
    private short? _selectedMonsterMapNumber;
    private double _monsterHealthMultiplier = 1.00;
    private double _monsterDamageMultiplier = 1.00;
    private double _monsterDefenseMultiplier = 1.00;
    private List<GameMapDefinition> _maps = [];

    private ConfigHelperPresetService.ScheduleTargetKind _scheduleTarget = ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses;
    private string _selectedSchedulePresetId = "3h";
    private int _scheduleIntervalMinutes = ConfigHelperPresetService.DarkElfS9DefaultRespawnMinutes;
    private string _scheduleStartTimeText = "00:00";
    private ConfigHelperPresetService.EventBossScheduleState _scheduleState = new();
    private ConfigHelperPresetService.ScheduleRollbackSnapshot? _scheduleRollbackSnapshot;
    private PlugInSettingsEdit? _bloodCastleEdit;
    private bool _bloodCastleActive = true;
    private PlugInSettingsEdit? _devilSquareEdit;
    private bool _devilSquareActive = true;
    private PlugInSettingsEdit? _chaosCastleEdit;
    private bool _chaosCastleActive = true;
    private PlugInSettingsEdit? _illusionTempleEdit;
    private bool _illusionTempleActive = true;
    private PlugInSettingsEdit? _worldBossesEdit;
    private bool _worldBossesActive = true;
    private bool _scheduleDirty;

    /// <summary>Gets or sets the optional clock override used for deterministic trigger previews in tests.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = static () => DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the service provider for optional AdminPanel services.</summary>
    [Inject]
    public IServiceProvider? Services { get; set; }

    /// <summary>Gets or sets the policy guard.</summary>
    [Inject]
    public AdminPolicyGuard PolicyGuard { get; set; } = null!;

    /// <summary>Gets or sets the game configuration data source.</summary>
    [Inject]
    public IDataSource<GameConfiguration> DataSource { get; set; } = null!;

    /// <summary>Gets or sets the toast service.</summary>
    [Inject]
    public IToastService ToastService { get; set; } = null!;

    /// <summary>Gets or sets the logger.</summary>
    [Inject]
    public ILogger<ConfigHelper> Logger { get; set; } = null!;

    /// <summary>Gets or sets the optional loading overlay service.</summary>
    [Inject]
    public LoadingOverlayService? LoadingService { get; set; }

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<Skill> FilteredSkills =>
        string.IsNullOrWhiteSpace(this._skillFilter)
            ? this._skills
            : this._skills.Where(s =>
                s.Number.ToString(CultureInfo.InvariantCulture).Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase)
                || (s.Name.ToString()?.Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.Name.ValueInNeutralLanguage?.Contains(this._skillFilter.Trim(), StringComparison.OrdinalIgnoreCase) ?? false));

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await (this._disposeCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        this._disposeCts?.Dispose();
        this._disposeCts = null;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        this._disposeCts = new CancellationTokenSource();
        await this.LoadDataAsync(this._disposeCts.Token).ConfigureAwait(true);
    }

    private static string L(string en, string vi) => IsVi ? vi : en;

    private async Task LoadDataAsync(CancellationToken cancellationToken)
    {
        this._isLoading = true;
        using var loading = this.LoadingService?.ShowLoadingIndicator();
        try
        {
            this._persistenceContext = await this.DataSource.GetContextAsync(cancellationToken).ConfigureAwait(true);
            var config = await this.DataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(true);
            this._gameConfiguration = config;
            this._skills = config.Skills.OrderBy(s => s.Number).ToList();
            this._maps = config.Maps.OrderBy(m => m.Number).ToList();
            if (!this._selectedMonsterMapNumber.HasValue && this._maps.Count > 0)
            {
                this._selectedMonsterMapNumber = this._maps[0].Number;
            }

            this._itemDropDurationSeconds = Math.Clamp(
                (int)Math.Round(config.ItemDropDuration.TotalSeconds),
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._moneyDropDurationSeconds = Math.Clamp(
                (int)Math.Round(config.MoneyDropDuration.TotalSeconds),
                ConfigHelperPresetService.MinDropDurationSeconds,
                ConfigHelperPresetService.MaxDropDurationSeconds);
            this._maxItemOptionLevel = Math.Clamp(
                config.MaximumItemOptionLevelDrop,
                ConfigHelperPresetService.MinMaxItemOptionLevel,
                ConfigHelperPresetService.MaxMaxItemOptionLevel);
            this._excellentDropLevelDelta = config.ExcellentItemDropLevelDelta;

            await this.LoadScheduleStateAsync(config, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Expected on navigation away.
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading config helper data");
            this.SetStatus(L("Failed to load configuration.", "Không thể tải dữ liệu cấu hình."), isError: true);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void SelectSkillPreset(ConfigHelperPresetService.SkillPresetDefinition preset)
    {
        this._selectedSkillPresetId = preset.Id;
        this._manaMultiplier = preset.Options.ManaMultiplier;
        this._abilityMultiplier = preset.Options.AbilityMultiplier;
        this._buffDurationMultiplier = preset.Options.BuffDurationMultiplier;
    }

    private void SelectDropPreset(ConfigHelperPresetService.DropPresetDefinition preset)
    {
        this._selectedDropPresetId = preset.Id;
        this._dropChanceMultiplier = preset.Options.DropChanceMultiplier;
        this._dropScope = preset.Options.Scope;
        this._applyGeneralDropSettings = preset.Options.ApplyGeneralDropSettings;
        this._itemDropDurationSeconds = preset.Options.ItemDropDurationSeconds;
        this._moneyDropDurationSeconds = preset.Options.MoneyDropDurationSeconds;
        this._maxItemOptionLevel = preset.Options.MaxItemOptionLevel;
        this._excellentDropLevelDelta = preset.Options.ExcellentDropLevelDelta;
    }

    private void SelectChaosPreset(ConfigHelperPresetService.ChaosMixPresetDefinition preset)
    {
        this._selectedChaosPresetId = preset.Id;
        this._chaosSuccessMultiplier = preset.Options.SuccessRateMultiplier;
        this._chaosZenMultiplier = preset.Options.ZenCostMultiplier;
        this._chaosMaxSuccessCap = preset.Options.MaxSuccessPercentCap;
        this._chaosScope = preset.Options.Scope;
    }

    private void SelectMonsterPreset(ConfigHelperPresetService.MonsterPresetDefinition preset)
    {
        this._selectedMonsterPresetId = preset.Id;
        this._monsterHealthMultiplier = preset.HealthMultiplier;
        this._monsterDamageMultiplier = preset.DamageMultiplier;
        this._monsterDefenseMultiplier = preset.DefenseMultiplier;
    }

    private void SelectSchedulePreset(ConfigHelperPresetService.ScheduleIntervalPresetDefinition preset)
    {
        this._selectedSchedulePresetId = preset.Id;
        this._scheduleIntervalMinutes = preset.IntervalMinutes;
    }

    private async Task LoadScheduleStateAsync(GameConfiguration config, CancellationToken cancellationToken)
    {
        var darkElf = config.Monsters.FirstOrDefault(m => m.Number == ConfigHelperPresetService.DarkElfMonsterNumber);
        if (this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence)
        {
            var (_, bcActive, bcSaved) = await PlugInSettings.ReadStoredAsync<BloodCastleStartConfiguration>(persistence, typeof(BloodCastleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, dsActive, dsSaved) = await PlugInSettings.ReadStoredAsync<DevilSquareStartConfiguration>(persistence, typeof(DevilSquareStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, ccActive, ccSaved) = await PlugInSettings.ReadStoredAsync<ChaosCastleStartConfiguration>(persistence, typeof(ChaosCastleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, itActive, itSaved) = await PlugInSettings.ReadStoredAsync<IllusionTempleStartConfiguration>(persistence, typeof(IllusionTempleStartPlugIn), cancellationToken).ConfigureAwait(true);
            var (_, wbActive, wbSaved) = await PlugInSettings.ReadStoredAsync<WorldBossesConfiguration>(persistence, typeof(WorldBossesPlugIn), cancellationToken).ConfigureAwait(true);

            this._bloodCastleActive = bcActive;
            this._devilSquareActive = dsActive;
            this._chaosCastleActive = ccActive;
            this._illusionTempleActive = itActive;
            this._worldBossesActive = wbActive;

            this._bloodCastleEdit = PlugInSettingsEdit.Of(typeof(BloodCastleStartPlugIn), bcSaved, bcActive);
            this._devilSquareEdit = PlugInSettingsEdit.Of(typeof(DevilSquareStartPlugIn), dsSaved, dsActive);
            this._chaosCastleEdit = PlugInSettingsEdit.Of(typeof(ChaosCastleStartPlugIn), ccSaved, ccActive);
            this._illusionTempleEdit = PlugInSettingsEdit.Of(typeof(IllusionTempleStartPlugIn), itSaved, itActive);
            this._worldBossesEdit = PlugInSettingsEdit.Of(typeof(WorldBossesPlugIn), wbSaved, wbActive);

            this._scheduleState = new ConfigHelperPresetService.EventBossScheduleState
            {
                BloodCastle = bcSaved ?? BloodCastleStartConfiguration.Default,
                DevilSquare = dsSaved ?? DevilSquareStartConfiguration.Default,
                ChaosCastle = ccSaved ?? ChaosCastleStartConfiguration.Default,
                IllusionTemple = itSaved ?? IllusionTempleStartConfiguration.Default,
                WorldBosses = wbSaved ?? new WorldBossesConfiguration(),
                DarkElf412 = darkElf,
            };
        }
        else
        {
            this._scheduleState = new ConfigHelperPresetService.EventBossScheduleState
            {
                BloodCastle = BloodCastleStartConfiguration.Default,
                DevilSquare = DevilSquareStartConfiguration.Default,
                ChaosCastle = ChaosCastleStartConfiguration.Default,
                IllusionTemple = IllusionTempleStartConfiguration.Default,
                WorldBosses = new WorldBossesConfiguration(),
                DarkElf412 = darkElf,
            };
        }

        this._scheduleRollbackSnapshot = null;
        this._scheduleDirty = false;
    }

    private ConfigHelperPresetService.SkillTuningOptions CurrentSkillOptions() =>
        new(this._manaMultiplier, this._abilityMultiplier, this._buffDurationMultiplier);

    private ConfigHelperPresetService.DropTuningOptions CurrentDropOptions() =>
        new(
            this._dropChanceMultiplier,
            this._dropScope,
            this._applyGeneralDropSettings,
            this._itemDropDurationSeconds,
            this._moneyDropDurationSeconds,
            this._maxItemOptionLevel,
            this._excellentDropLevelDelta);

    private ConfigHelperPresetService.SkillPresetPreview BuildSkillPreview() =>
        ConfigHelperPresetService.PreviewSkillTuning(this._skills, this.CurrentSkillOptions());

    private ConfigHelperPresetService.DropPresetPreview BuildDropPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.DropPresetPreview(0, 0, 0, [])
            : ConfigHelperPresetService.PreviewDropTuning(this._gameConfiguration, this.CurrentDropOptions());

    private ConfigHelperPresetService.ChaosMixTuningOptions CurrentChaosOptions() =>
        new(this._chaosSuccessMultiplier, this._chaosZenMultiplier, this._chaosMaxSuccessCap, this._chaosScope);

    private ConfigHelperPresetService.MonsterTuningOptions CurrentMonsterOptions() =>
        new(
            this._monsterMapScope,
            this._selectedMonsterMapNumber,
            this._monsterHealthMultiplier,
            this._monsterDamageMultiplier,
            this._monsterDefenseMultiplier);

    private ConfigHelperPresetService.ChaosMixPresetPreview BuildChaosPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.ChaosMixPresetPreview(0, 0, 0, [])
            : ConfigHelperPresetService.PreviewChaosMixTuning(this._gameConfiguration, this.CurrentChaosOptions());

    private ConfigHelperPresetService.MonsterPresetPreview BuildMonsterPreview() =>
        this._gameConfiguration is null
            ? new ConfigHelperPresetService.MonsterPresetPreview(0, 0, [])
            : ConfigHelperPresetService.PreviewMonsterTuning(this._gameConfiguration, this.CurrentMonsterOptions());

    private ConfigHelperPresetService.ScheduleTuningOptions CurrentScheduleOptions()
    {
        var startTime = TimeOnly.TryParseExact(this._scheduleStartTimeText, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : new TimeOnly(0, 0);
        return new ConfigHelperPresetService.ScheduleTuningOptions(
            this._scheduleTarget,
            this._scheduleIntervalMinutes,
            startTime);
    }

    private ConfigHelperPresetService.SchedulePresetPreview BuildSchedulePreview() =>
        ConfigHelperPresetService.PreviewScheduleTuning(
            this._scheduleState,
            this.CurrentScheduleOptions(),
            this.Clock(),
            TimeZoneInfo.Utc,
            IsVi);

    private void ApplySkillPreset()
    {
        var result = ConfigHelperPresetService.ApplySkillTuning(this._skills, this.CurrentSkillOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid skill preset values.", "Thông số gói kỹ năng không hợp lệ."), isError: true);
            return;
        }

        this.SetStatus(
            L($"Applied skill preset ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} Buff durations updated). Click Save Changes to persist.",
              $"Đã áp dụng gói kỹ năng ({result.UpdatedManaCount} Mana, {result.UpdatedAbilityCount} AG, {result.UpdatedDurationCount} thời gian buff). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyDropPreset()
    {
        if (this._gameConfiguration is null)
        {
            return;
        }

        var result = ConfigHelperPresetService.ApplyDropTuning(this._gameConfiguration, this.CurrentDropOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid drop preset values.", "Thông số gói tỉ lệ rơi không hợp lệ."), isError: true);
            return;
        }

        this.SetStatus(
            L($"Applied drop preset ({result.UpdatedGroupsCount} drop groups updated). Click Save Changes to persist.",
              $"Đã áp dụng gói tỉ lệ rơi ({result.UpdatedGroupsCount} nhóm rơi được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyChaosPreset()
    {
        if (this._gameConfiguration is null)
        {
            return;
        }

        var result = ConfigHelperPresetService.ApplyChaosMixTuning(this._gameConfiguration, this.CurrentChaosOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid Chaos Mix preset values.", "Thông số gói Chaos Mix không hợp lệ."), isError: true);
            return;
        }

        this.SetStatus(
            L($"Applied Chaos Mix preset ({result.UpdatedCraftingsCount} recipes updated). Click Save Changes to persist.",
              $"Đã áp dụng gói Chaos Mix ({result.UpdatedCraftingsCount} công thức được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplyMonsterPreset()
    {
        if (this._gameConfiguration is null)
        {
            return;
        }

        var result = ConfigHelperPresetService.ApplyMonsterTuning(this._gameConfiguration, this.CurrentMonsterOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid monster preset values.", "Thông số gói quái vật không hợp lệ."), isError: true);
            return;
        }

        this.SetStatus(
            L($"Applied monster preset ({result.UpdatedMonstersCount} monsters across {result.UpdatedMapsCount} maps updated). Click Save Changes to persist.",
              $"Đã áp dụng gói quái vật ({result.UpdatedMonstersCount} quái trên {result.UpdatedMapsCount} bản đồ được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ApplySchedulePreset()
    {
        if (!TimeOnly.TryParseExact(this._scheduleStartTimeText, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            this.SetStatus(
                L("Start time must be in HH:mm format (00:00 – 23:59).", "Giờ bắt đầu phải theo định dạng HH:mm (00:00 – 23:59)."),
                isError: true);
            return;
        }

        var result = ConfigHelperPresetService.ApplyScheduleTuning(this._scheduleState, this.CurrentScheduleOptions(), IsVi);
        if (!result.Success)
        {
            this.SetStatus(result.ErrorMessage ?? L("Invalid schedule interval.", "Chu kỳ lịch không hợp lệ."), isError: true);
            return;
        }

        this._scheduleRollbackSnapshot = result.RollbackSnapshot;
        this._scheduleDirty = true;
        this.SetStatus(
            L($"Applied schedule / respawn preset ({result.UpdatedEntriesCount} entries updated). Click Save Changes to persist.",
              $"Đã áp dụng lịch sự kiện / hồi sinh boss ({result.UpdatedEntriesCount} mục được cập nhật). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void ResetScheduleDefaults()
    {
        var result = ConfigHelperPresetService.ResetScheduleToDefaults(this._scheduleState, this._scheduleTarget);
        this._scheduleRollbackSnapshot = result.RollbackSnapshot;
        this._scheduleDirty = true;
        this.SetStatus(
            L($"Reset {result.UpdatedEntriesCount} entries to Season 9 defaults (Dark Elf 412 = 3h). Click Save Changes to persist.",
              $"Đã khôi phục {result.UpdatedEntriesCount} mục về mặc định Season 9 (Dark Elf 412 = 3h). Nhấn Lưu thay đổi để ghi lại."),
            isError: false);
    }

    private void RollbackSchedulePreset()
    {
        if (this._scheduleRollbackSnapshot is null)
        {
            return;
        }

        var restored = ConfigHelperPresetService.RollbackScheduleSnapshot(this._scheduleState, this._scheduleRollbackSnapshot);
        this._scheduleRollbackSnapshot = null;
        this._scheduleDirty = true;
        this.SetStatus(
            L($"Rolled back {restored} schedule / boss entries to the previous snapshot.",
              $"Đã hoàn tác {restored} mục lịch sự kiện / boss về trạng thái trước đó."),
            isError: false);
    }

    private void UpdateSingleSkillMana(Skill skill, string? raw)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, parsed, null, null, out var error, IsVi))
        {
            this.SetStatus(L("Mana cost must be an integer between 0 and 50000.", "Mana phải là số nguyên từ 0 đến 50000."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated Mana for {skill.Name}.", $"Đã cập nhật Mana cho {skill.Name}."), isError: false);
    }

    private void UpdateSingleSkillAbility(Skill skill, string? raw)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, parsed, null, out _, IsVi))
        {
            this.SetStatus(L("Ability (AG) cost must be an integer between 0 and 50000.", "Nội lực (AG) phải là số nguyên từ 0 đến 50000."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated AG for {skill.Name}.", $"Đã cập nhật AG cho {skill.Name}."), isError: false);
    }

    private void UpdateSingleSkillDuration(Skill skill, string? raw)
    {
        string? error = null;
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || !ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, null, parsed, out error, IsVi))
        {
            this.SetStatus(error ?? L("Buff duration must be between 1 and 3600 seconds.", "Thời gian buff phải từ 1 đến 3600 giây."), isError: true);
            return;
        }

        this.SetStatus(L($"Updated buff duration for {skill.Name}.", $"Đã cập nhật thời gian buff cho {skill.Name}."), isError: false);
    }

    private async Task SaveChangesAsync()
    {
        if (this._persistenceContext is null)
        {
            return;
        }

        await this.PolicyGuard.EnsureAuthorizedAsync(AdminPolicies.Administrator).ConfigureAwait(true);

        this._isSaving = true;
        try
        {
            await this._persistenceContext.SaveChangesAsync().ConfigureAwait(true);

            if (this._scheduleDirty
                && this.Services?.GetService(typeof(IPersistenceContextProvider)) is IPersistenceContextProvider persistence
                && this.Services?.GetService(typeof(PluginWriteOperations)) is PluginWriteOperations pluginOps)
            {
                if (this._bloodCastleEdit is not null && this._scheduleState.BloodCastle is not null)
                {
                    await this._bloodCastleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.BloodCastle, this._bloodCastleActive).ConfigureAwait(true);
                }

                if (this._devilSquareEdit is not null && this._scheduleState.DevilSquare is not null)
                {
                    await this._devilSquareEdit.SaveAsync(persistence, pluginOps, this._scheduleState.DevilSquare, this._devilSquareActive).ConfigureAwait(true);
                }

                if (this._chaosCastleEdit is not null && this._scheduleState.ChaosCastle is not null)
                {
                    await this._chaosCastleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.ChaosCastle, this._chaosCastleActive).ConfigureAwait(true);
                }

                if (this._illusionTempleEdit is not null && this._scheduleState.IllusionTemple is not null)
                {
                    await this._illusionTempleEdit.SaveAsync(persistence, pluginOps, this._scheduleState.IllusionTemple, this._illusionTempleActive).ConfigureAwait(true);
                }

                if (this._worldBossesEdit is not null && this._scheduleState.WorldBosses is not null)
                {
                    await this._worldBossesEdit.SaveAsync(persistence, pluginOps, this._scheduleState.WorldBosses, this._worldBossesActive).ConfigureAwait(true);
                }

                this._scheduleDirty = false;
            }

            var msg = L("Configuration changes saved.", "Đã lưu thay đổi cấu hình.");
            this.SetStatus(msg, isError: false);
            this.ToastService.ShowSuccess(msg);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to save config helper changes");
            var msg = L("Failed to save configuration changes.", "Không thể lưu thay đổi cấu hình.");
            this.SetStatus(msg, isError: true);
            this.ToastService.ShowError(msg);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task DiscardChangesAsync()
    {
        await this.DataSource.DiscardChangesAsync().ConfigureAwait(true);
        await this.LoadDataAsync(this._disposeCts?.Token ?? CancellationToken.None).ConfigureAwait(true);
        this.SetStatus(L("Discarded unsaved changes.", "Đã hủy các thay đổi chưa lưu."), isError: false);
    }

    private void SetStatus(string message, bool isError)
    {
        this._statusMessage = message;
        this._statusIsError = isError;
    }
}
