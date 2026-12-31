// <copyright file="VaultChaosRewards.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using PersistenceIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Admin panel page for Chaos Machine rates (14.4), Multi-vault (14.5), and Event rewards per level (14.7).
/// </summary>
public partial class VaultChaosRewards : ComponentBase
{
    private ChaosRatesConfiguration _chaosConfig = new();
    private MultiVaultConfiguration _vaultConfig = new();
    private IReadOnlyList<(short Number, string Name)> _recipes = [];
    private IReadOnlyList<(Guid Id, MiniGameType Type, byte Level, string Name)> _definitions = [];
    private List<MiniGameRewardEntryDto> _allRewards = [];
    private readonly Dictionary<Guid, List<MiniGameRewardEntryDto>> _rewardsByLevel = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _knownRewardIdsByLevel = [];
    private List<MiniGameRewardEntryDto> _editableRewards = [];
    private IReadOnlyList<(Guid Id, string Label)> _dropGroups = [];
    private Guid _selectedDefinitionId;
    private PlugInSettingsEdit? _chaosEdit;
    private PlugInSettingsEdit? _vaultEdit;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;
    private object? _new;
    private GameConfiguration? _game;

    [Inject]
    private IDataSource<GameConfiguration> ConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private EventRewardsOperations RewardsOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private ILogger<VaultChaosRewards> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.LoadAsync().ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static T Clone<T>(T value)
        where T : new() =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value)) ?? new T();

    private static string TypeName(MiniGameRewardType type) => type switch
    {
        MiniGameRewardType.Money => "Zen",
        MiniGameRewardType.Experience => "EXP",
        MiniGameRewardType.ExperiencePerRemainingSeconds => L("EXP for each second left", "EXP cho mỗi giây còn lại"),
        MiniGameRewardType.Item => L("Items into the bag", "Vật phẩm vào túi"),
        MiniGameRewardType.ItemDrop => L("Items on the ground", "Vật phẩm rơi xuống đất"),
        MiniGameRewardType.Score => L("Points for the ranking", "Điểm xếp hạng"),
        _ => L("Nothing (not set)", "Không có gì (chưa đặt)"),
    };

    private static string FlagName(MiniGameSuccessFlags flag) => flag switch
    {
        MiniGameSuccessFlags.Winner => L("the winner", "người thắng"),
        MiniGameSuccessFlags.WinningParty => L("the winner's party", "tổ đội của người thắng"),
        MiniGameSuccessFlags.WinnerOrInWinningParty => L("the winner and the party", "người thắng và tổ đội"),
        MiniGameSuccessFlags.Loser => L("players who didn't win", "người không thắng"),
        MiniGameSuccessFlags.Alive => L("players still alive", "người còn sống"),
        MiniGameSuccessFlags.Dead => L("players who died", "người đã chết"),
        MiniGameSuccessFlags.WinnerExists => L("games with a winner", "trận có người thắng"),
        MiniGameSuccessFlags.WinnerNotExists => L("games without a winner", "trận không có người thắng"),
        _ => flag.ToString(),
    };

    private string LookupRecipeName(short num)
    {
        var name = this._game?.Monsters.SelectMany(m => m.ItemCraftings).FirstOrDefault(c => c.Number == num)?.Name.GetTranslation(CultureInfo.CurrentUICulture);
        return !string.IsNullOrWhiteSpace(name) ? name
            : this._recipes.FirstOrDefault(r => r.Number == num).Name ?? string.Format(L("Combination {0} (unknown in this season)", "Công thức {0} (không có trong season này)"), num);
    }

    private ItemDefinition? ItemOf(short recipe) =>
        this._game?.Monsters.SelectMany(m => m.ItemCraftings).FirstOrDefault(c => c.Number == recipe)?.SimpleCraftingSettings?.ResultItems.FirstOrDefault()?.ItemDefinition;

    private void ChooseRecipe(ChaosRecipeOverride recipe, ChangeEventArgs args)
    {
        if (short.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            recipe.RecipeNumber = number;
            recipe.RecipeName = this._recipes.FirstOrDefault(r => r.Number == number).Name ?? recipe.RecipeName;
        }
    }

    private string ChaosSummary() => string.Format(
        L("Every chance is multiplied by {0:0.##}. {1} combination(s) have their own chance.", "Mọi tỷ lệ được nhân với {0:0.##}. {1} công thức có tỷ lệ riêng."),
        this._chaosConfig.ServerWideMultiplier,
        this._chaosConfig.RecipeOverrides.Count);

    private string RecipeSentence(ChaosRecipeOverride recipe)
    {
        var name = this.LookupRecipeName(recipe.RecipeNumber);
        var times = recipe.RateMultiplier * this._chaosConfig.ServerWideMultiplier;
        return recipe.SuccessRateOverridePercent is { } rate
            ? string.Format(L("{0}: works in {1}% of all tries", "{0}: thành công {1}% số lần"), name, Math.Clamp((int)Math.Round(rate * times), rate == 0 ? 0 : 1, 100))
            : string.Format(L("{0}: the game's chance times {1:0.##}", "{0}: tỷ lệ của game nhân {1:0.##}"), name, times);
    }

    private string VaultSummary()
    {
        var c = this._vaultConfig;
        var most = Math.Max(1, c.MaxVaultsPerAccount);
        var text = string.Format(
            L("Everyone has {0} vault(s), VIP players {1}, and nobody more than {2}.", "Mỗi người có {0} rương, người chơi VIP {1} rương, và không ai quá {2} rương."),
            Math.Clamp(c.DefaultVaultCount, 1, most),
            Math.Clamp(c.DefaultVaultCount + c.VipExtraVaults, 1, most),
            most);
        return text + " " + (c.PurchaseExtraVaultCost > 0
            ? string.Format(L("One more costs {0}.", "Mua thêm một rương giá {0}."), EventText.Coins(c.PurchaseExtraVaultCost, c.PurchaseCoinType))
            : L("More can't be bought.", "Không bán thêm rương."));
    }

    private string EventName((Guid Id, MiniGameType Type, byte Level, string Name) definition)
    {
        var translated = this._game?.MiniGameDefinitions.FirstOrDefault(d => d is PersistenceIdentifiable known && known.Id == definition.Id)?.Name.GetTranslation(CultureInfo.CurrentUICulture);
        var name = string.IsNullOrWhiteSpace(translated) ? definition.Name : translated;
        return name.Contains(definition.Level.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ? name : string.Format(L("{0}, level {1}", "{0}, cấp {1}"), name, definition.Level);
    }

    private IReadOnlyList<ItemDefinition> ItemsOf(MiniGameRewardEntryDto reward) =>
        reward.RewardType is MiniGameRewardType.Item or MiniGameRewardType.ItemDrop && reward.ItemRewardGroupId is { } id
            ? this._game?.DropItemGroups.FirstOrDefault(g => g is PersistenceIdentifiable known && known.Id == id)?.PossibleItems.ToList() ?? []
            : [];

    private string? UnusedExcludedRewardsText()
    {
        var unused = this._game?.MiniGameDefinitions
            .Where(d => EventRewardsOperations.UsesExtraPrizeInsteadOfMiniGameRewards(d.Type) && d.Rewards.Count > 0)
            .GroupBy(d => d.Type)
            .Select(g => this.ExcludedTypeName(g.Key))
            .ToList();
        if (unused is not { Count: > 0 })
        {
            return null;
        }

        var hint = ArenaRules.Active
            ? string.Empty
            : L(
                " Configure their extra gifts or Zen on the Event & Boss Timetable instead.",
                " Hãy cấu hình Quà tặng thêm hoặc Zen tại trang Lịch sự kiện & Boss.");
        return string.Format(
            CultureInfo.CurrentCulture,
            L(
                "Saved rows already exist here for {0}, but the game does not give rewards from this list for those events — those saved rows have no effect.{1}",
                "Đã có sẵn dòng phần thưởng cho {0}, nhưng game không phát thưởng từ danh sách này cho các sự kiện đó — các dòng đã lưu này không có tác dụng.{1}"),
            EventText.And(unused),
            hint);
    }

    private string ExcludedTypeName(MiniGameType type) => type switch
    {
        MiniGameType.Doppelganger => "Doppelganger",
        MiniGameType.ImperialGuardian => L("Imperial Guardian", "Hộ Vệ Hoàng Gia (Imperial Guardian)"),
        MiniGameType.Kanturu => L("Kanturu", "Tháp Tinh Luyện Kanturu"),
        _ => type.ToString(),
    };

    private MonsterDefinition? KillOf(MiniGameRewardEntryDto reward) => reward.RewardId == Guid.Empty
        ? null
        : this._game?.MiniGameDefinitions.SelectMany(d => d.Rewards).FirstOrDefault(r => r is PersistenceIdentifiable known && known.Id == reward.RewardId)?.RequiredKill;

    private string RewardSentence(MiniGameRewardEntryDto reward)
    {
        var amount = EventText.Amount(reward.RewardAmount);
        var what = reward.RewardType switch
        {
            MiniGameRewardType.Money => $"{amount} Zen",
            MiniGameRewardType.Experience => $"{amount} EXP",
            MiniGameRewardType.ExperiencePerRemainingSeconds => string.Format(L("{0} EXP for each second left", "{0} EXP cho mỗi giây còn lại"), amount),
            MiniGameRewardType.Score => string.Format(L("{0} points for the ranking", "{0} điểm xếp hạng"), amount),
            MiniGameRewardType.Item or MiniGameRewardType.ItemDrop => $"{amount} × {(reward.ItemRewardGroupId is { } id ? this._dropGroups.FirstOrDefault(g => g.Id == id).Label ?? L("unknown items", "vật phẩm không rõ") : L("no items chosen", "chưa chọn vật phẩm"))}",
            _ => TypeName(reward.RewardType),
        };
        return reward.Rank is { } rank ? string.Format(L("Place {0}: {1}", "Hạng {0}: {1}"), rank, what) : what;
    }

    private string RewardDetail(MiniGameRewardEntryDto reward)
    {
        var flags = Enum.GetValues<MiniGameSuccessFlags>().Where(flag => flag != MiniGameSuccessFlags.None && reward.RequiredSuccess.HasFlag(flag)).Select(FlagName).ToList();
        var text = flags.Count == 0 ? (reward.Rank is null ? L("For everyone", "Cho mọi người") : L("Whoever has this place", "Ai đạt hạng này")) : string.Format(L("Only for: {0}", "Chỉ dành cho: {0}"), string.Join(" + ", flags));
        return this.KillOf(reward) is { } monster
            ? $"{text} · {string.Format(L("when {0} is beaten", "khi hạ được {0}"), monster.Designation.GetTranslation(CultureInfo.CurrentUICulture))}"
            : text;
    }

    private async Task LoadAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._isLoading = true;
        this._accessDenied = false;
        this._loadError = false;
        try
        {
            await this.LoadChaosAsync().ConfigureAwait(true);
            await this.LoadVaultAsync().ConfigureAwait(true);
            await this.LoadRewardsAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex) when (ex.Kind == AdminOperationErrorKind.Forbidden)
        {
            if (this._disposed)
            {
                return;
            }

            this._accessDenied = true;
        }
        catch (Exception ex)
        {
            if (this._disposed)
            {
                return;
            }

            this._loadError = true;
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading Chaos/Vault/Rewards page."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task LoadChaosAsync()
    {
        var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<ChaosRatesConfiguration>(this.PersistenceContextProvider, typeof(ChaosRatesPlugIn), default).ConfigureAwait(true);
        var recipes = await this.RewardsOperations.LoadChaosRecipesAsync(default).ConfigureAwait(true);
        if (this._disposed)
        {
            return;
        }

        this._chaosConfig = Clone(saved ?? new ChaosRatesConfiguration());
        if (exists && !isActive)
        {
            this._chaosConfig.Enabled = false;
        }

        this._chaosEdit = PlugInSettingsEdit.Of(typeof(ChaosRatesPlugIn), saved, this._chaosConfig.Enabled, this._chaosConfig);

        this._recipes = recipes;
    }

    private async Task LoadVaultAsync()
    {
        var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<MultiVaultConfiguration>(this.PersistenceContextProvider, typeof(MultiVaultPlugIn), default).ConfigureAwait(true);
        if (this._disposed)
        {
            return;
        }

        this._vaultConfig = Clone(saved ?? new MultiVaultConfiguration());
        if (exists && !isActive)
        {
            this._vaultConfig.Enabled = false;
        }

        this._vaultEdit = PlugInSettingsEdit.Of(typeof(MultiVaultPlugIn), saved, this._vaultConfig.Enabled, this._vaultConfig);
    }

    private async Task LoadRewardsAsync()
    {
        var (definitions, rewards, groups) = await this.RewardsOperations.LoadRewardsAsync(default).ConfigureAwait(true);
        var game = await this.ConfigurationSource.GetOwnerAsync().ConfigureAwait(true);
        if (this._disposed)
        {
            return;
        }

        this._game = game;
        this._definitions = definitions;
        this._allRewards = rewards.ToList();
        this._dropGroups = groups;
        if (this._selectedDefinitionId == Guid.Empty && definitions.Count > 0)
        {
            this._selectedDefinitionId = definitions[0].Id;
        }

        this.RefreshSelectedRewards();
    }

    private void OnEventChanged(ChangeEventArgs args)
    {
        if (Guid.TryParse(args.Value?.ToString(), out var id))
        {
            this._selectedDefinitionId = id;
            this.RefreshSelectedRewards();
        }
    }

    // The rows of each level stay as the host edited them, until that level is saved.
    private void RefreshSelectedRewards()
    {
        if (!this._rewardsByLevel.TryGetValue(this._selectedDefinitionId, out var rewards))
        {
            rewards = this._allRewards.Where(r => r.MiniGameDefinitionId == this._selectedDefinitionId).ToList();
            this._rewardsByLevel.Add(this._selectedDefinitionId, rewards);
            this._knownRewardIdsByLevel[this._selectedDefinitionId] = rewards.Select(r => r.RewardId).Where(id => id != Guid.Empty).ToHashSet();
        }

        this._editableRewards = rewards;
    }

    private void AddChaosOverride()
    {
        var first = this._recipes.FirstOrDefault();
        var recipe = new ChaosRecipeOverride
        {
            RecipeNumber = first.Name is null ? (short)1 : first.Number,
            RecipeName = first.Name ?? "Chaos Mix",
            RateMultiplier = 1.0,
        };
        this._new = recipe;
        this._chaosConfig.RecipeOverrides.Add(recipe);
    }

    private void AddRewardRow()
    {
        var def = this._definitions.FirstOrDefault(d => d.Id == this._selectedDefinitionId);
        var reward = new MiniGameRewardEntryDto
        {
            MiniGameDefinitionId = this._selectedDefinitionId,
            Type = def.Type,
            GameLevel = def.Level,
            EventName = def.Name ?? string.Empty,
            RewardType = MiniGameRewardType.Money,
            RewardAmount = 100000,
            RequiredSuccess = MiniGameSuccessFlags.Winner,
        };
        this._new = reward;
        this._editableRewards.Add(reward);
    }

    // After a save only the saved part is read again: the other parts can hold changes which aren't saved yet.
    private Task SaveChaosAsync()
    {
        var validation = GameplayBalanceConfigValidator.ValidateChaosRates(this._chaosConfig);
        if (!validation.IsValid)
        {
            var firstError = validation.Issues.First(i => i.Severity == BalanceValidationSeverity.Error);
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            this.ToastService.ShowError(isVi ? firstError.MessageVi : firstError.MessageEn);
            return Task.CompletedTask;
        }

        if (validation.HasWarnings)
        {
            var firstWarning = validation.Issues.First(i => i.Severity == BalanceValidationSeverity.Warning);
            var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            this.ToastService.ShowWarning(isVi ? firstWarning.MessageVi : firstWarning.MessageEn);
        }

        return this.SavePlugInAsync(this._chaosEdit, this._chaosConfig, this._chaosConfig.Enabled, this.LoadChaosAsync, L("Saved Chaos Machine rates.", "Đã lưu tỉ lệ Máy Chaos."));
    }

    private Task SaveVaultAsync() =>
        this.SavePlugInAsync(this._vaultEdit, this._vaultConfig, this._vaultConfig.Enabled, this.LoadVaultAsync, L("Saved multi-vault settings.", "Đã lưu cài đặt nhiều rương."));

    private async Task SaveEventRewardsAsync()
    {
        if (this._selectedDefinitionId == Guid.Empty)
        {
            return;
        }

        var definitionId = this._selectedDefinitionId;
        this._isSaving = true;
        try
        {
            await this.RewardsOperations.SaveRewardsForDefinitionAsync(
                this._selectedDefinitionId,
                this._editableRewards,
                default,
                this._knownRewardIdsByLevel.GetValueOrDefault(this._selectedDefinitionId)).ConfigureAwait(true);
            this._rewardsByLevel.Remove(this._selectedDefinitionId);
            this._knownRewardIdsByLevel.Remove(this._selectedDefinitionId);
            this.ToastService.ShowSuccess(L("Saved event level rewards.", "Đã lưu phần thưởng cấp sự kiện."));
            await this.LoadRewardsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving event rewards."));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task SavePlugInAsync(PlugInSettingsEdit? edit, object cfg, bool isActive, Func<Task> reload, string successMessage)
    {
        this._isSaving = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        try
        {
            await edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, isActive).ConfigureAwait(true);
            this.ToastService.ShowSuccess(successMessage);

            // Only this part is read again, so what the host changed in the other two and didn't save yet stays.
            await reload().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Failed saving plugin configuration."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
