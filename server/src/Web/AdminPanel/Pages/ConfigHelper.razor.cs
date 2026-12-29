// <copyright file="ConfigHelper.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Friendly AdminPanel Config Helper for Skill Mana/AG/Buff Duration and Drop-Rate presets (<c>UX-RAW-01</c>).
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
