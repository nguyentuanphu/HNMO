// <copyright file="AutoPlay.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Unified AdminPanel page consolidating Ultimate Autoplay, Classic MU Helper, and <c>/offlevel</c> settings.
/// </summary>
public partial class AutoPlay : ComponentBase
{
    private readonly List<GameMapDefinition> _maps = [];
    private UltimateAutoPlayConfiguration? _configuration;
    private bool _isActive = true;
    private PlugInSettingsEdit? _edit;
    private bool _offlevelExists;
    private bool _offlevelActive;
    private bool _offlevelSavedActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private bool _isClassicRealm;
    private bool _muHelperEnabled;

    /// <summary>Optional test override for Classic realm detection.</summary>
    [Parameter]
    public bool? IsClassicRealm { get; set; }

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Inject]
    private ILogger<AutoPlay> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static IReadOnlyList<Function> Functions() => FunctionGroups().SelectMany(g => g.Items).ToList();

    private static IReadOnlyList<FunctionGroup> FunctionGroups() =>
    [
        new(
            L("1. Combat", "1. Chiến đấu"),
            [
                new("uap-mode-target", L("Clever targets and loot", "Chọn mục tiêu và nhặt đồ"), L("First the monster which attacks, first the rare items.", "Ưu tiên quái đang đánh mình và đồ hiếm."), c => c.TargetPriority, (c, mode) => c.TargetPriority = mode),
                new("uap-mode-autopick", L("Auto-pick best skills", "Tự chọn kỹ năng tối ưu"), L("One-click best-skill selection for the character class.", "Tự động chọn kỹ năng phù hợp nhất cho lớp nhân vật."), c => c.AutoPickSkills, (c, mode) => c.AutoPickSkills = mode),
                new("uap-mode-boss", L("World bosses and quests", "Boss thế giới và nhiệm vụ"), L("Tells the player when a world boss appears on the map.", "Báo khi Boss thế giới xuất hiện trên bản đồ."), c => c.BossFocus, (c, mode) => c.BossFocus = mode),
                new("uap-mode-autostat", L("Auto-add stat points", "Tự cộng điểm tiềm năng"), L("Allocates level-up points by percentage split inside the character's max limits.", "Tự động cộng điểm tiềm năng theo tỉ lệ phần trăm trong giới hạn tối đa."), c => c.AutoStat, (c, mode) => c.AutoStat = mode),
                new("uap-mode-automap", L("Auto map progression", "Tự chuyển bản đồ theo cấp"), L("Warps to the next hunting map bracket as the character levels up.", "Tự chuyển sang bản đồ săn quái phù hợp khi nhân vật tăng cấp."), c => c.AutoMapProgression, (c, mode) => c.AutoMapProgression = mode),
                new("uap-mode-autoevents", L("Auto-join Blood Castle / Devil Square / Chaos Castle", "Tự vào Blood Castle / Devil Square / Chaos Castle"), L("Enters scheduled Blood Castle, Devil Square, or Chaos Castle when eligible.", "Tự vào Blood Castle, Devil Square hoặc Chaos Castle khi đủ điều kiện."), c => c.AutoJoinEvents, (c, mode) => c.AutoJoinEvents = mode),
            ]),
        new(
            L("2. Buffs & Recovery", "2. Buff & Hồi phục"),
            [
                new("uap-mode-potions", L("Mana and SD potions", "Bình Mana và SD"), L("Drinks them in time and buys new mana potions.", "Tự uống đúng lúc và mua thêm bình Mana."), c => c.ManaSdPotions, (c, mode) => c.ManaSdPotions = mode),
            ]),
        new(
            L("3. Pickup & Repair", "3. Nhặt đồ & Sửa đồ"),
            [
                new("uap-mode-jewel", L("Jewels into the Jewel Bank", "Gửi ngọc vào Ngân hàng ngọc"), L("Puts the jewels away before the bag is full.", "Cất ngọc trước khi đầy túi."), c => c.JewelDeposit, (c, mode) => c.JewelDeposit = mode),
            ]),
        new(
            L("4. Town & Survival", "4. Về thành & Sinh tồn"),
            [
                new("uap-mode-extras", L("Trips to town", "Tự về thành"), L("With a full bag or without healing potions the character goes to Lorencia, sells junk and buys potions.", "Khi đầy túi hoặc hết bình máu, nhân vật về Lorencia bán đồ rác và mua bình máu."), c => c.ExtrasTown, (c, mode) => c.ExtrasTown = mode),
                new("uap-mode-survival", L("Flight from danger", "Chạy khi nguy hiểm"), L("Flees to Lorencia when nearly dead, and can go back after a death.", "Về Lorencia khi sắp chết và có thể quay lại sau khi chết."), c => c.Survival, (c, mode) => c.Survival = mode),
                new("uap-mode-antipkretreat", L("Anti-PK retreat", "Tự lùi về thành khi bị PK"), L("Retreats to the safezone when attacked by another player below HP threshold.", "Tự về khu an toàn khi bị người chơi khác tấn công dưới ngưỡng máu."), c => c.AntiPkRetreat, (c, mode) => c.AntiPkRetreat = mode),
                new("uap-mode-alerts", L("Death and bag-full alerts", "Cảnh báo chết và đầy túi"), L("Shows alerts when the character dies or the inventory is full.", "Báo khi nhân vật chết hoặc túi đồ đã đầy."), c => c.Alerts, (c, mode) => c.Alerts = mode),
            ]),
        new(
            L("5. Patrol & After leaving", "5. Tuần tra & Khi đã thoát game"),
            [
                new("uap-mode-patrol", L("Several hunting places", "Nhiều bãi săn"), L("Goes from place to place (2 to 8) when one is empty.", "Đổi giữa 2 đến 8 bãi khi hết quái."), c => c.Patrol, (c, mode) => c.Patrol = mode),
                new("uap-mode-sparkle", L("Glowing trail on the ground", "Vệt sáng trên mặt đất"), L("Shows the way to monsters, quests and world bosses.", "Dẫn tới quái, nhiệm vụ và Boss thế giới."), c => c.SparkleGuide, (c, mode) => c.SparkleGuide = mode),
                new("uap-mode-presets", L("Ready-made settings and counters", "Cài đặt có sẵn và bảng đếm"), L("Chooses the skill of the class, frees a stuck character, counts kills and EXP.", "Chọn kỹ năng theo lớp, gỡ nhân vật bị kẹt, đếm quái và EXP."), c => c.PresetsAndStats, (c, mode) => c.PresetsAndStats = mode),
                new("uap-mode-stoptimer", L("Auto-stop timer", "Hẹn giờ tự dừng"), L("Stops hunting automatically after a set number of minutes.", "Tự dừng đánh sau số phút đã hẹn."), c => c.StopTimer, (c, mode) => c.StopTimer = mode),
                new("uap-mode-offlinesummary", L("Auto Play summary after leaving", "Thống kê Tự động chơi khi đã thoát game"), L("Tracks levels, resets, Zen, deaths, and rare drops for Auto Play sessions after you leave the game.", "Ghi nhận cấp độ, reset, Zen, số lần chết và đồ hiếm cho phiên Tự động chơi khi đã thoát game."), c => c.OfflineSummary, (c, mode) => c.OfflineSummary = mode),
            ]),
    ];

    private static IReadOnlyList<HelperFunctionGroup> HelperFunctionGroups() =>
    [
        new(
            L("Combat, Range & Skills", "Chiến đấu, Phạm vi & Kỹ năng"),
            [
                new("muh-mode-huntingrange", L("Hunting range", "Phạm vi đánh"), h => h.HuntingRangeMode, (h, m) => h.HuntingRangeMode = m),
                new("muh-mode-longcounter", L("Long-distance counter attack", "Đánh trả tầm xa"), h => h.LongRangeCounterAttackMode, (h, m) => h.LongRangeCounterAttackMode = m),
                new("muh-mode-returnspot", L("Return to original spot", "Về vị trí ban đầu"), h => h.ReturnToOriginalPositionMode, (h, m) => h.ReturnToOriginalPositionMode = m),
                new("muh-mode-fallback", L("Basic attack fallback", "Đánh thường dự phòng"), h => h.FallbackBasicAttackMode, (h, m) => h.FallbackBasicAttackMode = m),
                new("muh-mode-selfdefense", L("PVP counterattack", "Phản kích PVP"), h => h.SelfDefenseMode, (h, m) => h.SelfDefenseMode = m),
                new("muh-mode-basicskill", L("Basic attack skill slot", "Ô kỹ năng cơ bản"), h => h.BasicSkillMode, (h, m) => h.BasicSkillMode = m),
                new("muh-mode-act1", L("Activation Skill 1 (delay/condition)", "Kỹ năng kích hoạt 1 (hẹn giờ/điều kiện)"), h => h.ActivationSkill1Mode, (h, m) => h.ActivationSkill1Mode = m),
                new("muh-mode-act2", L("Activation Skill 2 (delay/condition)", "Kỹ năng kích hoạt 2 (hẹn giờ/điều kiện)"), h => h.ActivationSkill2Mode, (h, m) => h.ActivationSkill2Mode = m),
                new("muh-mode-combo", L("Combo skill", "Kỹ năng Combo"), h => h.ComboMode, (h, m) => h.ComboMode = m),
            ]),
        new(
            L("Buffs, Party & Pet", "Buff, Tổ đội & Thú nuôi"),
            [
                new("muh-mode-buffs", L("Buff slots, duration & interval", "Ô Buff, tự buff & giãn cách"), h => h.BuffsMode, (h, m) => h.BuffsMode = m),
                new("muh-mode-partysupport", L("Party support & buff all members", "Hỗ trợ tổ đội & buff cả nhóm"), h => h.PartySupportMode, (h, m) => h.PartySupportMode = m),
                new("muh-mode-partyheal", L("Preference of party heal", "Ưu tiên hồi máu tổ đội"), h => h.PartyHealMode, (h, m) => h.PartyHealMode = m),
                new("muh-mode-darkraven", L("Dark Spirits / Dark Raven control", "Điều khiển Quạ Tinh"), h => h.DarkRavenMode, (h, m) => h.DarkRavenMode = m),
            ]),
        new(
            L("Healing & Recovery", "Hồi phục & Sinh lực"),
            [
                new("muh-mode-healpotion", L("Auto heal potion", "Tự uống bình máu"), h => h.AutoHealPotionMode, (h, m) => h.AutoHealPotionMode = m),
                new("muh-mode-healskill", L("Auto heal skill", "Kỹ năng tự hồi máu"), h => h.AutoHealSkillMode, (h, m) => h.AutoHealSkillMode = m),
                new("muh-mode-drainlife", L("Drain life skill", "Kỹ năng Hút sinh lực"), h => h.DrainLifeMode, (h, m) => h.DrainLifeMode = m),
            ]),
        new(
            L("Pickup, Repair & Party Auto-Accept", "Nhặt đồ, Sửa đồ & Tự nhận nhóm"),
            [
            new("muh-mode-autorepair", L("Repair item automatically", "Tự động sửa đồ"), h => h.AutoRepairMode, (h, m) => h.AutoRepairMode = m),
            new("muh-mode-obtainrange", L("Obtaining range", "Phạm vi nhặt đồ"), h => h.ObtainRangeMode, (h, m) => h.ObtainRangeMode = m),
            new("muh-mode-pickall", L("Pick all nearby items", "Nhặt tất cả đồ gần"), h => h.PickAllItemsMode, (h, m) => h.PickAllItemsMode = m),
            new("muh-mode-pickselect", L("Pick selected items", "Nhặt theo bộ lọc đã chọn"), h => h.PickSelectItemsMode, (h, m) => h.PickSelectItemsMode = m),
            new("muh-mode-pickjewel", L("Filter: Jewel / Gem", "Lọc: Ngọc / Đá quý"), h => h.PickJewelMode, (h, m) => h.PickJewelMode = m),
            new("muh-mode-pickzen", L("Filter: Zen", "Lọc: Zen"), h => h.PickZenMode, (h, m) => h.PickZenMode = m),
            new("muh-mode-pickancient", L("Filter: Set / Ancient item", "Lọc: Đồ Thần / Set"), h => h.PickAncientMode, (h, m) => h.PickAncientMode = m),
            new("muh-mode-pickexcellent", L("Filter: Excellent item", "Lọc: Đồ Hoàn Hảo"), h => h.PickExcellentMode, (h, m) => h.PickExcellentMode = m),
            new("muh-mode-pickextra", L("Filter: Extra items by name", "Lọc: Nhặt thêm theo tên"), h => h.PickExtraItemsMode, (h, m) => h.PickExtraItemsMode = m),
            new("muh-mode-acceptfriend", L("Auto accept Friend party", "Tự đồng ý tổ đội Bạn bè"), h => h.AutoAcceptFriendMode, (h, m) => h.AutoAcceptFriendMode = m),
            new("muh-mode-acceptguild", L("Auto accept Guild party", "Tự đồng ý tổ đội Bang hội"), h => h.AutoAcceptGuildMode, (h, m) => h.AutoAcceptGuildMode = m),
        ]),
    ];

    private static string Summary(UltimateAutoPlayConfiguration c)
    {
        var parts = Functions().GroupBy(f => f.Get(c)).Where(group => group.Key != UltimateFeatureMode.Off).OrderBy(group => group.Key)
            .Select(group => $"{ModeLabels().First(label => label.Mode == group.Key).Label}: {EventText.And(group.Select(f => f.Name).ToList())}.").ToList();
        return parts.Count == 0 ? L("Nobody may use any of the functions.", "Không ai được dùng tính năng nào.") : string.Join(" ", parts);
    }

    private static string HelperSummary(MuHelperConfiguration c)
    {
        var levels = string.Format(
            L("Characters from level {0} (with VIP from {1}) up to level {2} may use it.", "Nhân vật từ cấp {0} (có VIP: từ cấp {1}) đến cấp {2} được dùng."),
            c.MinLevel,
            c.GetMinimumLevel(true),
            c.MaxLevel);
        if (c.CostPerStage.Count == 0)
        {
            return levels + " " + L("There is no price, so it stops at the first payment.", "Chưa có giá nên sẽ dừng ở lần trả phí đầu tiên.");
        }

        return levels + " " + string.Format(
            L("At level 100 it costs {0} Zen every {1:0.##} minutes at first and {2} Zen in the end.", "Ở cấp 100, lúc đầu tốn {0} Zen mỗi {1:0.##} phút và cuối cùng là {2} Zen."),
            EventText.Amount(c.CostPerStage[0] * 100L),
            c.PayInterval.TotalMinutes,
            EventText.Amount(c.CostPerStage[^1] * 100L));
    }

    private void ToggleAllowedMap(MuHelperConfiguration helper, short mapNumber, ChangeEventArgs e)
    {
        var checkedValue = e.Value as bool? ?? string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (checkedValue)
        {
            if (!helper.AllowedMapNumbers.Contains(mapNumber))
            {
                helper.AllowedMapNumbers.Add(mapNumber);
            }
        }
        else
        {
            helper.AllowedMapNumbers.Remove(mapNumber);
        }
    }

    private string FormatAllowedMapSummary(MuHelperConfiguration helper)
    {
        if (helper.AllowedMapNumbers.Count == 0)
        {
            return L("All maps", "Mọi bản đồ");
        }

        var names = this._maps.Where(m => helper.AllowedMapNumbers.Contains(m.Number)).Select(m => m.Name.ToString()).ToList();
        return names.Count switch
        {
            0 => L("All maps", "Mọi bản đồ"),
            <= 2 => string.Join(", ", names),
            _ => L($"{names.Count} maps selected", $"Đã chọn {names.Count} bản đồ"),
        };
    }

    private static IEnumerable<(UltimateFeatureMode Mode, string Label)> ModeLabels() =>
    [
        (UltimateFeatureMode.Off, L("Nobody", "Không ai")),
        (UltimateFeatureMode.Free, L("Everyone", "Mọi người")),
        (UltimateFeatureMode.VipOnly, L("VIP from Bronze", "VIP từ Đồng")),
        (UltimateFeatureMode.HigherVip, L("VIP from Silver", "VIP từ Bạc")),
    ];

    private static void SetAllHelperModes(MuHelperConfiguration helper, UltimateFeatureMode mode)
    {
        foreach (var group in HelperFunctionGroups())
        {
            foreach (var fn in group.Items)
            {
                fn.Set(helper, mode);
            }
        }
    }

    private static void ResetHelperDefaults(MuHelperConfiguration helper)
    {
        helper.DefaultHuntingRange = 6;
        helper.DefaultLongRangeCounterAttack = false;
        helper.DefaultReturnToOriginalPosition = false;
        helper.DefaultMaxSecondsAway = 0;
        helper.DefaultSkill1IntervalSeconds = 0;
        helper.DefaultSkill2IntervalSeconds = 0;
        helper.DefaultUseCombo = false;
        helper.DefaultFallbackBasicAttack = false;
        helper.DefaultUseSelfDefense = false;
        helper.DefaultBuffOnDuration = false;
        helper.DefaultBuffDurationForParty = false;
        helper.DefaultBuffCastIntervalSeconds = 0;
        helper.DefaultSupportParty = false;
        helper.DefaultAutoHealParty = false;
        helper.DefaultHealPartyThresholdPercent = 0;
        helper.DefaultUseHealPotion = false;
        helper.DefaultPotionThresholdPercent = 0;
        helper.DefaultAutoHeal = false;
        helper.DefaultHealThresholdPercent = 0;
        helper.DefaultUseDrainLife = false;
        helper.DefaultUseDarkRaven = false;
        helper.DefaultDarkRavenBehavior = 0;
        helper.DefaultRepairItem = false;
        helper.DefaultObtainRange = 8;
        helper.DefaultPickAllItems = true;
        helper.DefaultPickSelectItems = false;
        helper.DefaultPickJewel = false;
        helper.DefaultPickZen = false;
        helper.DefaultPickAncient = false;
        helper.DefaultPickExcellent = false;
        helper.DefaultPickExtraItems = false;
        helper.DefaultExtraItemNames = [];
        helper.DefaultAutoAcceptFriend = false;
        helper.DefaultAutoAcceptGuild = false;
    }

    private static void ResetUltimateDefaults(UltimateAutoPlayConfiguration cfg)
    {
        cfg.DefaultPreset = "custom";
        cfg.DefaultReturnWhenBagFull = false;
        cfg.DefaultReturnWhenOutOfPotions = false;
        cfg.DefaultPotionsToBuy = 0;
        cfg.DefaultSellJunk = false;
        cfg.DefaultStopAfterMinutes = 0;
        cfg.DefaultAlertOnDeath = false;
        cfg.DefaultAlertOnBagFull = false;
        cfg.DefaultUseManaPotion = false;
        cfg.DefaultManaThreshold = 0;
        cfg.DefaultManaPotionsToBuy = 0;
        cfg.DefaultUseSdPotion = false;
        cfg.DefaultSdThreshold = 0;
        cfg.DefaultAutoDepositJewels = false;
        cfg.DefaultTargetPriority = "nearest";
        cfg.DefaultPrioritizeRareDrops = false;
        cfg.DefaultPatrolEnabled = false;
        cfg.DefaultPatrolIdleSeconds = 0;
        cfg.DefaultRetreatHpPercent = 0;
        cfg.DefaultAutoReturnAfterDeath = false;
        cfg.DefaultShowUltimateHud = false;
        cfg.DefaultSparkleGuide = false;
        cfg.DefaultBossFocus = false;
    }

    private static void SetDefaultPickAll(MuHelperConfiguration helper, bool enabled)
    {
        helper.DefaultPickAllItems = enabled;
        if (enabled)
        {
            helper.DefaultPickSelectItems = false;
        }
    }

    private static void SetDefaultPickSelect(MuHelperConfiguration helper, bool enabled)
    {
        helper.DefaultPickSelectItems = enabled;
        if (enabled)
        {
            helper.DefaultPickAllItems = false;
        }
    }

    private static string FormatExtraItems(IEnumerable<string>? items) =>
        items is null ? string.Empty : string.Join(", ", items);

    private static void SetExtraItems(MuHelperConfiguration helper, string? raw)
    {
        helper.DefaultExtraItemNames = (raw ?? string.Empty)
            .Split([',', '\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Length > 15 ? s[..15] : s)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(12)
            .ToList();
    }

    private RenderFragment RenderModeSelect(string id, UltimateFeatureMode current, Action<UltimateFeatureMode> setter) => builder =>
    {
        builder.OpenElement(0, "select");
        builder.AddAttribute(1, "id", id);
        builder.AddAttribute(2, "class", "form-select form-select-sm");
        builder.AddAttribute(3, "value", (int)current);
        builder.AddAttribute(4, "title", L("Who may use this function", "Ai được dùng tính năng này"));
        builder.AddAttribute(5, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, e =>
        {
            if (int.TryParse(e.Value?.ToString(), out var parsed) && Enum.IsDefined(typeof(UltimateFeatureMode), parsed))
            {
                setter((UltimateFeatureMode)parsed);
            }
        }));
        foreach (var (mode, label) in ModeLabels())
        {
            builder.OpenElement(6, "option");
            builder.AddAttribute(7, "value", (int)mode);
            builder.AddContent(8, label);
            builder.CloseElement();
        }

        builder.CloseElement();
    };

    // The game needs both values, so the page has one switch for them.
    private bool IsOn => this._isActive && this._configuration?.Enabled is true;

    private void SwitchOn(bool isOn)
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        configuration.Enabled = isOn;
        this._isActive |= isOn;
    }

    private void ApplyRecommendedSplit()
    {
        if (this._configuration is null)
        {
            return;
        }

        this.SwitchOn(true);
        this._configuration.SparkleGuide = UltimateFeatureMode.Free;
        this._configuration.ExtrasTown = UltimateFeatureMode.VipOnly;
        this._configuration.ManaSdPotions = UltimateFeatureMode.HigherVip;
        this._configuration.JewelDeposit = UltimateFeatureMode.HigherVip;
        this._configuration.TargetPriority = UltimateFeatureMode.HigherVip;
        this._configuration.Patrol = UltimateFeatureMode.HigherVip;
        this._configuration.Survival = UltimateFeatureMode.HigherVip;
        this._configuration.BossFocus = UltimateFeatureMode.HigherVip;
        this._configuration.PresetsAndStats = UltimateFeatureMode.HigherVip;
        this._configuration.StopTimer = UltimateFeatureMode.Free;
        this._configuration.Alerts = UltimateFeatureMode.Free;
        this._configuration.HudBar = UltimateFeatureMode.Free;
        this._configuration.AutoPickSkills = UltimateFeatureMode.Free;
    }

    private void ApplyAllFree() => this.SetAllModes(UltimateFeatureMode.Free);

    private void ApplyAllHigherVip() => this.SetAllModes(UltimateFeatureMode.HigherVip);

    private void ApplyAllOff()
    {
        this.SetAllModes(UltimateFeatureMode.Off);
        if (this._configuration is not null)
        {
            this._configuration.Enabled = false;
        }
    }

    private void SetAllModes(UltimateFeatureMode mode)
    {
        if (this._configuration is null)
        {
            return;
        }

        this.SwitchOn(true);
        this._configuration.SparkleGuide = mode;
        this._configuration.ExtrasTown = mode;
        this._configuration.ManaSdPotions = mode;
        this._configuration.JewelDeposit = mode;
        this._configuration.TargetPriority = mode;
        this._configuration.Patrol = mode;
        this._configuration.Survival = mode;
        this._configuration.BossFocus = mode;
        this._configuration.PresetsAndStats = mode;
        this._configuration.StopTimer = mode;
        this._configuration.Alerts = mode;
        this._configuration.HudBar = mode;
        this._configuration.AutoPickSkills = mode;
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, active, cfg) = await PlugInSettings.ReadStoredAsync<UltimateAutoPlayConfiguration>(
                this.PersistenceContextProvider,
                typeof(UltimateAutoPlayPlugIn),
                default).ConfigureAwait(true);
            this._isActive = active;
            this._edit = PlugInSettingsEdit.Of(typeof(UltimateAutoPlayPlugIn), cfg, active);
            this._configuration = cfg ?? new UltimateAutoPlayConfiguration();

            this._isClassicRealm = this.IsClassicRealm
                ?? string.Equals(AdminPanelSeason.Of(this.Services), HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase);
            if (this._isClassicRealm)
            {
                var (_, helperActive, helperCfg) = await PlugInSettings.ReadStoredAsync<MuHelperConfiguration>(
                    this.PersistenceContextProvider,
                    typeof(MuHelperFeaturePlugIn),
                    default).ConfigureAwait(true);
                this._muHelperEnabled = helperCfg?.Enabled is true;
                if (this.Services.GetService<QuirksAndFunAdminService>() is { } quirksService)
                {
                    var quirksState = quirksService.LoadState().ClassicQuirks;
                    var (finalEnabled, shouldPersist) = HNMO.GameLogic.Classic.ClassicQuirksConfig.MigrateClassicAutoPlayOnce(
                        this._muHelperEnabled,
                        quirksState.ClassicAllowMuHelperAutoPlay,
                        quirksState.ClassicAutoPlayMigrated);
                    if (shouldPersist)
                    {
                        if (finalEnabled && helperCfg is not null && !helperCfg.Enabled)
                        {
                            var helperEdit = PlugInSettingsEdit.Of(typeof(MuHelperFeaturePlugIn), helperCfg, helperActive);
                            helperCfg.Enabled = true;
                            await helperEdit.SaveAsync(
                                this.PersistenceContextProvider,
                                this.PluginOperations,
                                helperCfg,
                                true).ConfigureAwait(true);
                        }

                        this._muHelperEnabled = finalEnabled;
                        quirksState.ClassicAllowMuHelperAutoPlay = false;
                        quirksState.ClassicAutoPlayMigrated = true;
                        quirksService.TrySaveClassicQuirks(quirksState, isClassicRealm: true, isVi: false, out _);
                    }
                }
            }

            var gameConfiguration = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(true);
            this._maps.Clear();
            if (gameConfiguration is not null)
            {
                this._maps.AddRange(gameConfiguration.Maps.Where(m => m.IsActive).OrderBy(m => m.Number));
            }
            var offlevelRow = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(OfflineLevelingChatCommandPlugIn).GUID);
            this._offlevelExists = offlevelRow is not null;
            if (offlevelRow is not null)
            {
                this._offlevelActive = this._offlevelSavedActive = offlevelRow.IsActive;
            }
        }
        catch (Exception ex)
        {
            this._configuration = new UltimateAutoPlayConfiguration();
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading Autoplay settings."));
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
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        try
        {
            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, cfg, this._isActive).ConfigureAwait(true);

            await this.LoadAsync().ConfigureAwait(true);
            this.ToastService.ShowSuccess(L("Saved Auto Play settings.", "Đã lưu cài đặt Tự động chơi."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving Auto Play settings."));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task SaveOfflevelAsync()
    {
        if (!this._offlevelExists)
        {
            return;
        }

        this._isSaving = true;
        using var pageSave = PageSave.Begin(this.Services, this.Navigation);
        try
        {
            var id = typeof(OfflineLevelingChatCommandPlugIn).GUID;
            var preview = await this.PluginOperations.SetActiveAsync(id, this._offlevelActive, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.SetActiveAsync(id, this._offlevelActive, true, token, default).ConfigureAwait(true);
            }

            this._offlevelSavedActive = this._offlevelActive;
            this.ToastService.ShowSuccess(L("Saved /offlevel setting.", "Đã lưu cài đặt lệnh /offlevel."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving /offlevel setting."));
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private sealed record Function(string Id, string Name, string About, Func<UltimateAutoPlayConfiguration, UltimateFeatureMode> Get, Action<UltimateAutoPlayConfiguration, UltimateFeatureMode> Set);

    private sealed record FunctionGroup(string Title, IReadOnlyList<Function> Items);

    private sealed record HelperFunction(string Id, string Name, Func<MuHelperConfiguration, UltimateFeatureMode> Get, Action<MuHelperConfiguration, UltimateFeatureMode> Set);

    private sealed record HelperFunctionGroup(string Title, IReadOnlyList<HelperFunction> Items);
}
