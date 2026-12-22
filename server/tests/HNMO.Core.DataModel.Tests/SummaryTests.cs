// <copyright file="SummaryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Properties;

/// <summary>
/// Tests the texts by which objects are shown in both languages.
/// </summary>
[TestFixture]
internal class SummaryTests
{
    private static readonly CultureInfo English = new("en");

    private static readonly CultureInfo Vietnamese = new("vi");

    private static readonly MonsterDefinition Monster = new() { Number = 7, Designation = "Monster A||vi=Quái A" };

    private static readonly ExitGate Gate = new() { Map = new() { Name = "Map A||vi=Bản đồ A" }, X1 = 5, Y1 = 6, X2 = 5, Y2 = 6 };

    private static readonly ItemDefinition Item = new() { Name = "Item A||vi=Vật phẩm A" };

    private static IEnumerable<TestCaseData> Summaries =>
        [
            Case("Battle zone", new BattleZoneDefinition { Type = BattleType.Soccer }, "Battle Zone (Soccer)", "Khu vực thi đấu (Bóng đá)"),
            Case("Default battle zone", new BattleZoneDefinition(), "Battle Zone (Normal)", "Khu vực thi đấu (Bình thường)"),
            Case("Castle NPC", new CastleSiegeNpcDefinition { MonsterDefinition = Monster, InstanceId = 2, SpawnX = 3, SpawnY = 4 }, "Monster A (7) #2 at (3,4)", "Quái A (7) #2 tại (3,4)"),
            Case("Empty castle NPC", new CastleSiegeNpcDefinition(), " #0 at (0,0)", " #0 tại (0,0)"),
            Case("Schedule", new CastleSiegeStateScheduleEntry { State = CastleSiegeState.Notify, DayOfWeek = DayOfWeek.Sunday, Hour = 7, Minute = 5 }, "Notify on Sunday at 07:05", "Notify vào Chủ nhật lúc 07:05"),
            Case("Late schedule", new CastleSiegeStateScheduleEntry { State = CastleSiegeState.RegisterGuild, DayOfWeek = DayOfWeek.Friday, Hour = 21, Minute = 45 }, "RegisterGuild on Friday at 21:45", "RegisterGuild vào Thứ sáu lúc 21:45"),
            Case("Upgrade", new CastleSiegeUpgradeDefinition { Level = 1, Value = 2345, RequiredJewelOfGuardianCount = 3, RequiredZen = 4000 }, "Level 1: Value=2345, Jewels=3, Zen=4000", "Cấp 1: Giá trị=2345, Ngọc=3, Zen=4000"),
            Case("Zone", new CastleSiegeZoneDefinition { X1 = 1, Y1 = 2, X2 = 3, Y2 = 4 }, "1 / 2 to 3 / 4", "1 / 2 đến 3 / 4"),
            Case("Zone of one field", new CastleSiegeZoneDefinition { X1 = 1, Y1 = 2, X2 = 1, Y2 = 2 }, "1 / 2 to 1 / 2", "1 / 2 đến 1 / 2"),
            Case("Duels", new TestDuels(new(), new()) { Exit = Gate }, "Duel Configuration 2 Arenas, Exit: Map A @ (5, 6)", "Cấu hình đấu tay đôi 2 đấu trường, lối ra: Bản đồ A @ (5, 6)"),
            Case("No duels", new TestDuels(), "Duel Configuration 0 Arenas, Exit: ", "Cấu hình đấu tay đôi 0 đấu trường, lối ra: "),
            Case("Gate", new EnterGate { X1 = 1, Y1 = 2, X2 = 3, Y2 = 4, Number = 8, LevelRequirement = 90, TargetGate = Gate }, "(1, 2) - (3, 4) (8) (Level 90) to Map A @ (5, 6)", "(1, 2) - (3, 4) (8) (cấp 90) đến Bản đồ A @ (5, 6)"),
            Case("Gate without a target", new EnterGate(), "(0, 0) (0) (Level 0) to ", "(0, 0) (0) (cấp 0) đến "),
            Case("Option of a level", new ItemOptionOfLevel { Level = 2, RequiredItemLevel = 9, PowerUpDefinition = new TestPowerUp("Effect A") }, "Level 2: Effect A", "Cấp 2: Effect A"),
            Case("Option without an effect", new ItemOptionOfLevel { Level = 2 }, "Level 2: ", "Cấp 2: "),
            Case("Bonus", new LevelBonus(3, 1.5f), "Level 3: 1.5", "Cấp 3: 1,5"),
            Case("Damage", new LevelDependentDamage { Level = 4, Damage = 5678 }, "Level 4: 5678", "Cấp 4: 5678"),
            Case("Wave", new MiniGameSpawnWave { WaveNumber = 3, Description = "Wave A||vi=Đợt A", Message = "Message A" }, "Wave 3: Wave A", "Đợt 3: Đợt A"),
            Case("Wave without a description", new MiniGameSpawnWave(), "Wave 0: ", "Đợt 0: "),
            Case("Terrain which is set", new MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.NoGround, SetTerrainAttribute = true, StartX = 1, StartY = 2, EndX = 3, EndY = 4 }, "Set attribute 'No Ground' from (1, 2) to (3, 4); without client update", "Đặt thuộc tính 'Không có mặt đất' từ (1, 2) đến (3, 4); không cập nhật client"),
            Case("Terrain which is removed", new MiniGameTerrainChange { TerrainAttribute = TerrainAttributeType.Blocked, IsClientUpdateRequired = true, StartX = 1, StartY = 2, EndX = 3, EndY = 4 }, "Remove attribute 'Blocked' from (1, 2) to (3, 4); with client update", "Gỡ thuộc tính 'Bị chặn' từ (1, 2) đến (3, 4); có cập nhật client"),
            Case("Rectangle", new Rectangle { X1 = 1, Y1 = 2, X2 = 3, Y2 = 4 }, "1 / 2 to 3 / 4", "1 / 2 đến 3 / 4"),
            Case("Horizontal rectangle", new Rectangle { X1 = 1, Y1 = 2, X2 = 3, Y2 = 2 }, "1 / 2 to 3 / 2", "1 / 2 đến 3 / 2"),
            Case("Vertical rectangle", new Rectangle { X1 = 1, Y1 = 2, X2 = 1, Y2 = 4 }, "1 / 2 to 1 / 4", "1 / 2 đến 1 / 4"),
            Case("Point", new Rectangle { X1 = 1, Y1 = 2, X2 = 1, Y2 = 2 }, "1 / 2", "1 / 2"),
            Case("Area skill", new AreaSkillSettings(), "Area Skill Settings", "Cài đặt kỹ năng vùng"),
            Case("Master skill", new MasterSkillDefinition(), "Master Skills", "Kỹ năng Master"),
            Case("Castle siege", new CastleSiegeConfiguration(), "Castle Siege Configuration", "Cấu hình công thành chiến"),
            Case("Game configuration", new GameConfiguration(), "Game Configuration", "Cấu hình game"),
            Case("Reward Item", new QuestReward { RewardType = QuestRewardType.Item, Value = 1234, ItemReward = new TestItem { Definition = Item } }, "1234 x Slot 0: Item A", "1234 x Slot 0: Vật phẩm A"),
            Case("Reward Skill", new QuestReward { RewardType = QuestRewardType.Skill, Value = 1234, SkillReward = new Skill { Name = "Skill A||vi=Kỹ năng A" } }, "Skill: Skill A", "Kỹ năng: Kỹ năng A"),
            Case("Reward Attribute", new QuestReward { RewardType = QuestRewardType.Attribute, Value = 1234, AttributeReward = new(Guid.Empty, "Attribute A", null) }, "Attribute: 1234 x Attribute A", "Thuộc tính: 1234 x Attribute A"),
            Case("Reward Experience", new QuestReward { RewardType = QuestRewardType.Experience, Value = 1234 }, "1234 x Experience", "1234 x Kinh nghiệm"),
            Case("Reward Money", new QuestReward { RewardType = QuestRewardType.Money, Value = 1234 }, "1234 x Money", "1234 x Zen"),
            Case("Reward LevelUpPoints", new QuestReward { RewardType = QuestRewardType.LevelUpPoints, Value = 1234 }, "1234 x Level Up Points", "1234 x Điểm lên cấp"),
            Case("Reward GensAttribution", new QuestReward { RewardType = QuestRewardType.GensAttribution, Value = 1234 }, "1234 x Gens Attribution", "1234 x Gia nhập Gens"),
            Case("Reward Undefined", new QuestReward { RewardType = QuestRewardType.Undefined, Value = 1234 }, "Undefined", "Không xác định"),
            Case("Reward CharacterEvolutionFirstToSecond", new QuestReward { RewardType = QuestRewardType.CharacterEvolutionFirstToSecond, Value = 1234 }, "Character Evolution First To Second", "Chuyển lớp nhân vật lần 1 sang 2"),
            Case("Reward CharacterEvolutionSecondToThird", new QuestReward { RewardType = QuestRewardType.CharacterEvolutionSecondToThird, Value = 1234 }, "Character Evolution Second To Third", "Chuyển lớp nhân vật lần 2 sang 3"),
            Case("Empty item reward", new QuestReward { RewardType = QuestRewardType.Item, Value = 1 }, "1 x ", "1 x "),
            Case("Empty skill reward", new QuestReward { RewardType = QuestRewardType.Skill }, "Skill: ", "Kỹ năng: "),
            Case("Empty attribute reward", new QuestReward { RewardType = QuestRewardType.Attribute, Value = -1 }, "Attribute: -1 x ", "Thuộc tính: -1 x "),
            Case("Ingredient", new TestRequiredItem([Item]) { MinimumAmount = 2, MaximumAmount = 2 }, "2 x Item A", "2 x Vật phẩm A"),
            Case("Random ingredient", new TestRequiredItem { MinimumAmount = 1, MaximumAmount = 3 }, "1~3 x Random Item", "1~3 x Vật phẩm ngẫu nhiên"),
            Case("Ingredient of a level", new TestRequiredItem([Item]) { MinimumAmount = 1, MaximumAmount = 1, MinimumItemLevel = 4, MaximumItemLevel = 4 }, "1 x Item A+4", "1 x Vật phẩm A+4"),
            Case("Ingredient of several levels", new TestRequiredItem([Item]) { MinimumAmount = 1, MaximumAmount = 1, MaximumItemLevel = 6 }, "1 x Item A+0~6", "1 x Vật phẩm A+0~6"),
            Case("Random ingredient with options", new TestRequiredItem([], new ItemOptionType { Name = "Option A||vi=Tùy chọn A" }, new ItemOptionType { Name = "Option B" }) { MinimumItemLevel = 5, MaximumItemLevel = 6 }, "0 x Random Item+5~6+Option A+Option B", "0 x Vật phẩm ngẫu nhiên+5~6+Tùy chọn A+Option B"),
            Case("Ingredient with an option", new TestRequiredItem([Item], new ItemOptionType { Name = "Option B" }) { MinimumAmount = 1, MaximumAmount = 1 }, "1 x Item A+Option B", "1 x Vật phẩm A+Option B"),
        ];

    [TearDown]
    public void ResetCulture() => Resources.Culture = null;

    [TestCaseSource(nameof(Summaries))]
    public void ObjectsAreShownInBothLanguages(object value, string english, string vietnamese)
    {
        Assert.That(Show(value, English), Is.EqualTo(english));
        Assert.That(Show(value, Vietnamese), Is.EqualTo(vietnamese));
    }

    /// <summary>DM-043. A wave is only shown when the area depends on it.</summary>
    /// <param name="trigger">The trigger.</param>
    /// <param name="showsWave">If set to <c>true</c>, the wave is expected.</param>
    [TestCase(SpawnTrigger.Automatic, false)]
    [TestCase(SpawnTrigger.AutomaticDuringEvent, false)]
    [TestCase(SpawnTrigger.OnceAtEventStart, false)]
    [TestCase(SpawnTrigger.AutomaticDuringWave, true)]
    [TestCase(SpawnTrigger.OnceAtWaveStart, true)]
    [TestCase(SpawnTrigger.ManuallyForEvent, false)]
    [TestCase(SpawnTrigger.Wandering, false)]
    public void SpawnAreaShowsItsPlace(SpawnTrigger trigger, bool showsWave)
    {
        var area = new MonsterSpawnArea { MonsterDefinition = Monster, Quantity = 45, X1 = 10, Y1 = 20, X2 = 30, Y2 = 40, SpawnTrigger = trigger, WaveNumber = 6 };
        var (englishWave, vietnameseWave) = showsWave ? (" - Wave: 6", " - Đợt: 6") : (string.Empty, string.Empty);
        Assert.That(Show(area, English), Is.EqualTo("Monster A - Qty: 45 @ 10/20 to 30/40" + englishWave));
        Assert.That(Show(area, Vietnamese), Is.EqualTo("Quái A - SL: 45 @ 10/20 đến 30/40" + vietnameseWave));

        (area.X2, area.Y2) = (10, 20);
        Assert.That(Show(area, English), Is.EqualTo("Monster A - Qty: 45 @ 10/20" + englishWave));
        Assert.That(Show(area, Vietnamese), Is.EqualTo("Quái A - SL: 45 @ 10/20" + vietnameseWave));
    }

    [Test]
    public void EmptySpawnAreaIsAPoint()
    {
        Assert.That(Show(new MonsterSpawnArea(), English), Is.EqualTo(" - Qty: 0 @ 0/0"));
    }

    /// <summary>
    /// The text does not say which name stands for several possible items. The first one is taken, which is unconfirmed.
    /// </summary>
    [Test]
    public void FirstPossibleItemIsShown()
    {
        var other = new ItemDefinition { Name = "Item B" };
        Assert.That(Show(new TestRequiredItem([other, Item]) { MinimumAmount = 1, MaximumAmount = 1 }, English), Is.EqualTo("1 x Item B"));
    }

    /// <summary>The words follow the culture of the user interface, the numbers and the names of objects the current culture.</summary>
    [Test]
    [SetCulture("vi-VN")]
    [SetUICulture("en-US")]
    public void WordsAndNumbersMayHaveDifferentCultures()
    {
        Assert.That(new LevelBonus(3, 1.5f).ToString(), Is.EqualTo("Level 3: 1,5"));
        Assert.That(new MiniGameSpawnWave { WaveNumber = 3, Description = "Wave A||vi=Đợt A" }.ToString(), Is.EqualTo("Wave 3: Đợt A"));
        Assert.That(new BattleZoneDefinition().ToString(), Is.EqualTo("Battle Zone (Normal)"));
    }

    /// <summary>The name of a skill follows the culture of the texts and not the current one. The culture of the class of the texts comes first.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("vi-VN")]
    public void SkillRewardFollowsTheCultureOfTheTexts()
    {
        var reward = new QuestReward { RewardType = QuestRewardType.Skill, SkillReward = new() { Name = "Skill A||vi=Tên A" } };
        Assert.That(reward.ToString(), Is.EqualTo("Kỹ năng: Tên A"));

        Resources.Culture = English;
        Assert.That(reward.ToString(), Is.EqualTo("Skill: Skill A"));

        CultureInfo.CurrentUICulture = English;
        Resources.Culture = Vietnamese;
        Assert.That(reward.ToString(), Is.EqualTo("Kỹ năng: Tên A"));
    }

    /// <summary>The number of an attribute reward follows the current culture, even if the texts have another one.</summary>
    [Test]
    public void AttributeRewardFollowsTheCurrentCulture()
    {
        var culture = (CultureInfo)English.Clone();
        culture.NumberFormat.NegativeSign = "~";
        var reward = new QuestReward { RewardType = QuestRewardType.Attribute, Value = -8 };

        Resources.Culture = Vietnamese;
        Assert.That(Show(reward, culture), Is.EqualTo("Thuộc tính: ~8 x "));
    }

    /// <summary>A number without a name has no caption.</summary>
    [Test]
    public void UnknownRewardShowsItsNumber()
    {
        Assert.That(Show(new QuestReward { RewardType = (QuestRewardType)99, Value = 5 }, English), Is.EqualTo("99"));
    }

    private static string? Show(object value, CultureInfo culture)
    {
        using (CultureHelper.SetTemporaryCulture(culture))
        {
            return value.ToString();
        }
    }

    private static TestCaseData Case(string name, object value, string english, string vietnamese)
    {
        return new TestCaseData(value, english, vietnamese).SetArgDisplayNames(name);
    }
}
