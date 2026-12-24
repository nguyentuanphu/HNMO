// <copyright file="OnboardingStarterKit.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// The page "Onboarding and starter kit": the steps of the new-player guide with their rewards, the final reward and the
/// starter kit of the <see cref="OnboardingPlugIn"/>, in one form. It saves the plug-in's configuration like the plug-in
/// editor does, so the running game servers use it at once.
/// </summary>
public partial class OnboardingStarterKit : ComponentBase
{
    private readonly List<StepRow> _rows = new();
    private readonly List<StarterKitItem> _kitItems = new();
    private readonly List<string> _errors = new();
    private readonly List<string> _weaponReport = new();
    private readonly List<(int Number, string Name)> _classes = new();
    private readonly Dictionary<(short Group, short Number), ItemDefinition> _itemByKey = new();
    private IReadOnlyList<ItemDefinition> _itemDefinitions = Array.Empty<ItemDefinition>();
    private IReadOnlyList<CharacterClass> _pickerClasses = Array.Empty<CharacterClass>();
    private GameConfiguration? _gameConfiguration;
    private OnboardingConfiguration? _configuration;
    private MissionRewardText _finalReward = new();
    private short _pickerClassNumber = -1;
    private int _previewClassNumber;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _weaponReportHasProblems;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<OnboardingStarterKit> Logger { get; set; } = null!;

    /// <summary>
    /// Checks the edited configuration and puts the edited lists into it.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="steps">The steps with their reward item texts, in their order.</param>
    /// <param name="finalItems">The items text of the final reward.</param>
    /// <param name="kitItems">The starter kit's items.</param>
    /// <param name="gameConfiguration">Optional active game configuration used to reject inactive items.</param>
    /// <returns>The errors; none when it's valid.</returns>
    internal static List<string> Apply(OnboardingConfiguration configuration, IReadOnlyList<(OnboardingStep Step, string ItemsText)> steps, string finalItems, IReadOnlyList<StarterKitItem> kitItems, GameConfiguration? gameConfiguration = null)
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (step, itemsText) in steps)
        {
            step.Id = step.Id.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(step.Id, "^[A-Za-z0-9_-]{1,40}$"))
            {
                errors.Add(string.Format(Resources.OnboardingErrorId, step.Id));
            }
            else if (!ids.Add(step.Id))
            {
                errors.Add(string.Format(Resources.OnboardingErrorDuplicateId, step.Id));
            }

            if (step.Target < 1)
            {
                errors.Add(string.Format(Resources.OnboardingErrorTarget, step.Id));
            }

            if (MissionConfigurationText.TryParseItems(itemsText, out var items))
            {
                step.Reward.Items = items;
            }
            else
            {
                errors.Add(string.Format(Resources.MissionsErrorItems, step.Id));
            }

            step.Reward.Zen = Math.Max(0, step.Reward.Zen);
            step.Reward.Coins = Math.Max(0, step.Reward.Coins);
            step.MapNumber = (short)Math.Clamp((int)step.MapNumber, -1, 255);
            step.ItemGroup = (short)Math.Clamp((int)step.ItemGroup, -1, 15);
            step.ItemNumber = (short)Math.Clamp((int)step.ItemNumber, -1, 511);
            step.NpcNumber = Math.Max((short)0, step.NpcNumber);
            step.MonsterNumber = Math.Max((short)0, step.MonsterNumber);
            step.SkillNumber = Math.Max((short)0, step.SkillNumber);
            step.Radius = Math.Min(step.Radius, (byte)50);
        }

        configuration.Steps = steps.Select(s => s.Step).ToList();
        if (MissionConfigurationText.TryParseItems(finalItems, out var final))
        {
            configuration.FinalReward.Items = final;
        }
        else
        {
            errors.Add(string.Format(Resources.MissionsErrorItems, Resources.OnboardingFinalReward));
        }

        configuration.FinalReward.Zen = Math.Max(0, configuration.FinalReward.Zen);
        configuration.FinalReward.Coins = Math.Max(0, configuration.FinalReward.Coins);

        var number = 0;
        foreach (var item in kitItems)
        {
            number++;
            if (item.Group is < 0 or > 15 || item.Number is < 0 or > 511 || item.Level > 15 || item.Count is < 1 or > 50)
            {
                errors.Add(string.Format(Resources.OnboardingErrorKitItem, number));
            }

            item.OptionLevel = Math.Min(item.OptionLevel, (byte)7);
            item.ExcellentOptions = Math.Min(item.ExcellentOptions, (byte)63);
            if (gameConfiguration is not null
                && gameConfiguration.Items.FirstOrDefault(d => d.Group == item.Group && d.Number == item.Number) is { IsActive: false })
            {
                errors.Add(string.Format(CultureInfo.CurrentCulture, Resources.OnboardingErrorInactiveItem, item.Group, item.Number));
            }
        }

        if (gameConfiguration is not null)
        {
            foreach (var rewardItem in configuration.Steps.SelectMany(s => s.Reward.Items).Concat(configuration.FinalReward.Items))
            {
                if (gameConfiguration.Items.FirstOrDefault(d => d.Group == rewardItem.Group && d.Number == rewardItem.Number) is { IsActive: false })
                {
                    errors.Add(string.Format(CultureInfo.CurrentCulture, Resources.OnboardingErrorInactiveItem, rewardItem.Group, rewardItem.Number));
                }
            }
        }

        var kit = configuration.StarterKit;
        kit.Items = kitItems.ToList();
        kit.Zen = Math.Max(0, kit.Zen);
        kit.Coins = Math.Max(0, kit.Coins);
        kit.LevelUpPoints = Math.Clamp(kit.LevelUpPoints, 0, 10_000);
        kit.ExperienceBuff.Minutes = Math.Clamp(kit.ExperienceBuff.Minutes, 1, 10080);
        configuration.NewCharacterMaxLevel = Math.Clamp(configuration.NewCharacterMaxLevel, 0, 1000);
        return errors;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.LoadAsync().ConfigureAwait(true);
        await base.OnInitializedAsync().ConfigureAwait(true);
    }

    private static string KindCaption(OnboardingStepKind kind) => kind switch
    {
        OnboardingStepKind.TalkToNpc => Resources.OnboardingKindTalkToNpc,
        OnboardingStepKind.EnterMap => Resources.OnboardingKindEnterMap,
        OnboardingStepKind.WalkTo => Resources.OnboardingKindWalkTo,
        OnboardingStepKind.KillMonsters => Resources.OnboardingKindKillMonsters,
        OnboardingStepKind.UseItem => Resources.OnboardingKindUseItem,
        OnboardingStepKind.UseSkill => Resources.OnboardingKindUseSkill,
        OnboardingStepKind.LearnSkill => Resources.OnboardingKindLearnSkill,
        OnboardingStepKind.ReachLevel => Resources.OnboardingKindReachLevel,
        OnboardingStepKind.JoinParty => Resources.OnboardingKindJoinParty,
        OnboardingStepKind.AddStatPoints => Resources.OnboardingKindAddStatPoints,
        OnboardingStepKind.OpenCashShop => Resources.OnboardingKindOpenCashShop,
        _ => Resources.OnboardingKindOpenMissions,
    };

    private static bool HasCount(OnboardingStepKind kind) =>
        kind is OnboardingStepKind.KillMonsters or OnboardingStepKind.UseItem or OnboardingStepKind.UseSkill or OnboardingStepKind.LearnSkill
            or OnboardingStepKind.ReachLevel or OnboardingStepKind.AddStatPoints or OnboardingStepKind.TalkToNpc;

    private static bool HasMap(OnboardingStepKind kind) => kind is OnboardingStepKind.EnterMap or OnboardingStepKind.WalkTo or OnboardingStepKind.KillMonsters;

    private async Task LoadAsync()
    {
        this._isLoading = true;
        this._errors.Clear();
        try
        {
            // Straight from the database: the panel's cached game configuration can miss the row the game
            // server added when it first started.
            var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<OnboardingConfiguration>(this.PersistenceContextProvider, typeof(OnboardingPlugIn), default).ConfigureAwait(true);
            if (!exists)
            {
                this._configuration = null;
                return;
            }

            this._isActive = isActive;
            var configuration = saved ?? new OnboardingConfiguration();

            // A copy, so that an unsaved edit doesn't change a cached configuration.
            configuration = JsonSerializer.Deserialize<OnboardingConfiguration>(JsonSerializer.Serialize(configuration)) ?? new OnboardingConfiguration();
            this._configuration = configuration;
            this._rows.Clear();
            this._rows.AddRange(configuration.Steps.Select(s => new StepRow(s)));
            this._kitItems.Clear();
            this._kitItems.AddRange(configuration.StarterKit.Items);
            this._finalReward = new MissionRewardText { ItemsText = MissionConfigurationText.FormatItems(configuration.FinalReward.Items) };
            await this.LoadClassesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading the onboarding configuration.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>
    /// Adds a +3 weapon with luck for each class a new character can have, which a new character of the class can equip
    /// (<see cref="StarterKitWeapons.AddForAllClasses"/>, by the game's own equip rules). Rows the admin made are never
    /// changed: a class whose weapon row its new characters can't use is reported as a conflict, a class without a
    /// fitting weapon as unresolved. Works for both S6.3 and S9.
    /// </summary>
    /// <param name="gameConfiguration">The loaded game configuration.</param>
    /// <param name="kitItems">The target starter kit item list.</param>
    /// <returns>What was done per class.</returns>
    internal static StarterWeaponPlan AddStarterWeaponsForAllClasses(GameConfiguration gameConfiguration, IList<StarterKitItem> kitItems) =>
        StarterKitWeapons.AddForAllClasses(gameConfiguration, kitItems);

    /// <summary>
    /// Describes what <see cref="AddStarterWeaponsForAllClasses(GameConfiguration, IList{StarterKitItem})"/> did, in the
    /// language of the page.
    /// </summary>
    /// <param name="plan">The result.</param>
    /// <param name="className">Gives the name of a class number.</param>
    /// <param name="itemName">Gives the name of a kit row's item.</param>
    /// <returns>The lines; the first one says how many weapons were added.</returns>
    internal static List<string> DescribeWeaponPlan(StarterWeaponPlan plan, Func<int, string> className, Func<StarterKitItem, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var lines = new List<string>();
        if (plan.Added.Count > 0)
        {
            lines.Add(string.Format(CultureInfo.CurrentCulture, L("Added a starter weapon for {0} class(es): {1}.", "Đã thêm vũ khí khởi đầu cho {0} lớp nhân vật: {1}."), plan.Added.Count, string.Join(", ", plan.Added.Select(a => $"{className(a.ClassNumber)}: {itemName(a)} +{a.Level}"))));
        }
        else if (plan.Conflicts.Count == 0 && plan.Unresolved.Count == 0)
        {
            lines.Add(L("All classes already have a starter weapon.", "Mọi lớp nhân vật đã có vũ khí khởi đầu."));
        }

        foreach (var conflict in plan.Conflicts)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture,
                L("{0}: a new character can't use \"{1}\" ({2}). The row is kept; change or remove it.", "{0}: nhân vật mới không dùng được \"{1}\" ({2}). Dòng này được giữ nguyên; hãy sửa hoặc xóa nó."),
                className(conflict.ClassNumber),
                itemName(conflict.Row),
                ProblemText(conflict.Problem, conflict.Row.Level)));
        }

        foreach (var exception in plan.StatsFirst)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture,
                L("{0}: \"{1}\" +{2} needs {3} first; a new character can equip it after spending stat points (an approved exception).", "{0}: \"{1}\" +{2} cần thêm {3} trước; nhân vật mới trang bị được sau khi cộng điểm (ngoại lệ đã được duyệt)."),
                className(exception.ClassNumber),
                itemName(exception.Row),
                exception.Row.Level,
                string.Join(", ", exception.Missing.Select(m => $"{m.Missing} {m.Stat}"))));
        }

        if (plan.Unresolved.Count > 0)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture,
                L("No weapon of the game data fits a new character of: {0}. Pick one by hand (it will need stat points first).", "Không có vũ khí nào trong dữ liệu game phù hợp với nhân vật mới thuộc lớp: {0}. Hãy chọn thủ công (nhân vật sẽ cần cộng điểm trước)."),
                string.Join(", ", plan.Unresolved.Select(className))));
        }

        return lines;
    }

    /// <summary>
    /// Gets what a new character of the class gets from the kit as it's edited: nothing at all when the kit is off, the
    /// items (when they're on) and the money, points and buff which are on.
    /// </summary>
    /// <param name="kit">The kit settings.</param>
    /// <param name="items">The kit's items as edited.</param>
    /// <param name="classNumber">The class.</param>
    /// <returns>The rewards.</returns>
    internal static KitPreview PreviewOf(StarterKitConfiguration kit, IEnumerable<StarterKitItem> items, int classNumber)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.Enabled)
        {
            return new KitPreview(Array.Empty<StarterKitItem>(), 0, 0, 0, 0);
        }

        var kitItems = kit.ItemsEnabled
            ? OnboardingEngine.KitItemsOf(new StarterKitConfiguration { Items = items.ToList() }, classNumber)
            : new List<StarterKitItem>();
        return new KitPreview(
            kitItems,
            kit.ZenEnabled ? Math.Max(0, kit.Zen) : 0,
            kit.CoinsEnabled ? Math.Max(0, kit.Coins) : 0,
            kit.PointsEnabled ? Math.Max(0, kit.LevelUpPoints) : 0,
            kit.ExperienceBuff.Enabled ? Math.Max(0, kit.ExperienceBuff.Minutes) : 0);
    }

    private static string ProblemText(StarterWeaponProblem problem, byte level) => problem switch
    {
        StarterWeaponProblem.UnknownItem => L("the item doesn't exist", "vật phẩm không tồn tại"),
        StarterWeaponProblem.Inactive => L("the item is turned off", "vật phẩm đang bị tắt"),
        StarterWeaponProblem.NotAWeapon => L("it isn't a weapon", "không phải vũ khí"),
        StarterWeaponProblem.WrongSlot => L("it can't be held in a hand", "không cầm được trên tay"),
        StarterWeaponProblem.WrongClass => L("this class can't wear it", "lớp này không dùng được"),
        StarterWeaponProblem.ItemLevel => string.Format(CultureInfo.CurrentCulture, L("the item can't be +{0}", "vật phẩm không thể lên +{0}"), level),
        StarterWeaponProblem.NoLuck => L("the item can't have Luck", "vật phẩm không thể có Luck"),
        StarterWeaponProblem.InvalidOptions => L("the item can't have these options", "vật phẩm không thể có các tùy chọn này"),
        StarterWeaponProblem.CharacterLevel => L("a new character's level is too low", "cấp của nhân vật mới quá thấp"),
        StarterWeaponProblem.Stats => L("a new character's stats are too low", "chỉ số của nhân vật mới quá thấp"),
        _ => problem.ToString(),
    };

    private async Task LoadClassesAsync()
    {
        this._classes.Clear();
        this._itemByKey.Clear();
        this._itemDefinitions = Array.Empty<ItemDefinition>();
        this._pickerClasses = Array.Empty<CharacterClass>();
        this._gameConfiguration = null;
        try
        {
            var gameConfiguration = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(true);
            this._gameConfiguration = gameConfiguration;
            var creatable = gameConfiguration.CharacterClasses
                .Where(c => c.CanGetCreated)
                .OrderBy(c => c.Number)
                .ToList();
            this._pickerClasses = creatable;
            this._classes.AddRange(creatable.Select(c =>
                ((int)c.Number, c.Name.ToString() is { Length: > 0 } localized ? localized : c.Name.ValueInNeutralLanguage ?? c.Number.ToString(CultureInfo.InvariantCulture))));
            this._itemDefinitions = gameConfiguration.Items
                .Where(i => i.IsActive)
                .OrderBy(i => i.Group)
                .ThenBy(i => i.Number)
                .ToList();
            foreach (var def in gameConfiguration.Items)
            {
                this._itemByKey.TryAdd((def.Group, def.Number), def);
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogDebug(ex, "The character classes weren't read.");
        }

        // Classes the items name but the game data doesn't list (or wasn't read) stay selectable.
        foreach (var number in this._kitItems.Select(i => (int)i.ClassNumber).Where(n => n >= 0).Distinct())
        {
            if (this._classes.All(c => c.Number != number))
            {
                this._classes.Add((number, $"#{number}"));
            }
        }

        if (this._classes.Count > 0 && this._classes.All(c => c.Number != this._previewClassNumber))
        {
            this._previewClassNumber = this._classes[0].Number;
        }
    }

    private void AddStep()
    {
        var number = this._rows.Count + 1;
        while (this._rows.Any(r => r.Step.Id == $"step-{number}"))
        {
            number++;
        }

        this._rows.Add(new StepRow(new OnboardingStep { Id = $"step-{number}", Kind = OnboardingStepKind.KillMonsters, Target = 10, TitleEn = "New step", TitleVi = "Bước mới" }));
    }

    private void RemoveStep(StepRow row) => this._rows.Remove(row);

    private void MoveStep(StepRow row, int by)
    {
        var index = this._rows.IndexOf(row);
        var target = index + by;
        if (index < 0 || target < 0 || target >= this._rows.Count)
        {
            return;
        }

        this._rows.RemoveAt(index);
        this._rows.Insert(target, row);
    }

    private void AddKitItemFromPicker(ItemDefinition definition) =>
        this._kitItems.Add(new StarterKitItem
        {
            Group = (short)definition.Group,
            Number = (short)definition.Number,
            Count = 1,
            // 0: the count means single pieces, and equipment gets its full durability when it is given.
            Durability = 0,
            ClassNumber = this._pickerClassNumber,
        });

    private void AddStarterWeaponsForAllClasses()
    {
        if (this._gameConfiguration is null)
        {
            return;
        }

        var plan = AddStarterWeaponsForAllClasses(this._gameConfiguration, this._kitItems);
        this._weaponReport.Clear();
        this._weaponReport.AddRange(DescribeWeaponPlan(plan, this.ClassName, this.GetItemDisplayName));
        this._weaponReportHasProblems = plan.Conflicts.Count > 0 || plan.Unresolved.Count > 0;
        if (this._weaponReportHasProblems)
        {
            this.ToastService.ShowError(string.Join(" ", this._weaponReport));
        }
        else
        {
            this.ToastService.ShowInfo(string.Join(" ", this._weaponReport));
        }
    }

    private string ClassName(int classNumber) =>
        this._classes.FirstOrDefault(c => c.Number == classNumber).Name ?? $"#{classNumber}";

    private string GetItemDisplayName(StarterKitItem item)
    {
        if (this._itemByKey.TryGetValue((item.Group, item.Number), out var def))
        {
            var localized = def.Name.ToString();
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }

            if (!string.IsNullOrWhiteSpace(def.Name.ValueInNeutralLanguage))
            {
                return def.Name.ValueInNeutralLanguage;
            }
        }

        return $"{item.Group}:{item.Number}";
    }

    private string FormatKitItemSummary(StarterKitItem item)
    {
        var parts = new List<string> { this.GetItemDisplayName(item) };
        if (item.Level > 0)
        {
            parts.Add($"+{item.Level}");
        }

        if (item.Skill)
        {
            parts.Add("Skill");
        }

        if (item.Luck)
        {
            parts.Add("Luck");
        }

        if (item.OptionLevel > 0)
        {
            parts.Add($"+{item.OptionLevel * 4} Opt");
        }

        if (item.ExcellentOptions > 0)
        {
            parts.Add($"Exc({item.ExcellentOptions})");
        }

        if (item.Count > 1)
        {
            parts.Add($"×{item.Count}");
        }

        return string.Join(" ", parts);
    }

    private void RemoveKitItem(StarterKitItem item) => this._kitItems.Remove(item);

    private async Task SaveAsync()
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        this._errors.Clear();
        this._errors.AddRange(Apply(configuration, this._rows.Select(r => (r.Step, r.Reward.ItemsText)).ToList(), this._finalReward.ItemsText, this._kitItems, this._gameConfiguration));
        if (this._errors.Count > 0)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(configuration, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(OnboardingPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, configuration, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, configuration, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<OnboardingConfiguration>(this.PersistenceContextProvider, typeof(OnboardingPlugIn), default).ConfigureAwait(true);
            if (active != this._isActive)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, this._isActive, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, this._isActive, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.Logger.LogInformation("Saved the onboarding configuration: {Count} steps, {Items} kit items, active: {Active}.", configuration.Steps.Count, configuration.StarterKit.Items.Count, this._isActive);
            this.ToastService.ShowSuccess(Resources.OnboardingSaved);
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving the onboarding configuration.");
            this.ToastService.ShowError(string.Format(Resources.UnexpectedErrorOccurred, ex.Message));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    /// <summary>
    /// A row of the steps table.
    /// </summary>
    private sealed class StepRow
    {
        public StepRow(OnboardingStep step)
        {
            this.Step = step;
            this.Reward = new MissionRewardText { ItemsText = MissionConfigurationText.FormatItems(step.Reward.Items) };
        }

        public OnboardingStep Step { get; }

        public MissionRewardText Reward { get; }
    }

    /// <summary>
    /// What a new character of a class gets from the kit, as the preview shows it.
    /// </summary>
    /// <param name="Items">The items.</param>
    /// <param name="Zen">The zen.</param>
    /// <param name="Coins">The coins.</param>
    /// <param name="Points">The extra stat points.</param>
    /// <param name="BuffMinutes">The minutes of the EXP buff.</param>
    internal sealed record KitPreview(IReadOnlyList<StarterKitItem> Items, int Zen, int Coins, int Points, int BuffMinutes)
    {
        /// <summary>Gets a value indicating whether the kit gives nothing.</summary>
        public bool IsEmpty => this.Items.Count == 0 && this.Zen == 0 && this.Coins == 0 && this.Points == 0 && this.BuffMinutes == 0;
    }
}
