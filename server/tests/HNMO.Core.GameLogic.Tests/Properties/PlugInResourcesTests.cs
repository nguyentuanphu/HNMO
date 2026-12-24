// <copyright file="PlugInResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Properties;

using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AnimationCounters;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.UnlockCharacterClass;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;

/// <summary>Tests for the names and descriptions of the plug-ins.</summary>
[TestFixture]
internal class PlugInResourcesTests
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    private static readonly Type[] WithoutTexts = [typeof(MiniGameSpawnGatePlugIn), typeof(ItemRegistrationFeaturePlugIn), typeof(ItemRegistrationNpcTalkPlugIn), typeof(GoldenArcherRegistrationStrategy), typeof(ApplyMagicEffectConsumeHandlerPlugIn)];

    [TearDown]
    public void ResetCulture() => PlugInResources.Culture = null;

    /// <summary>Both languages have the same texts, and each one has its property.</summary>
    [Test]
    public void BothLanguagesHaveAllTexts()
    {
        var names = typeof(PlugInResources).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).Select(x => x.Name).ToList();
        foreach (var culture in new[] { CultureInfo.InvariantCulture, Vietnamese })
        {
            var texts = PlugInResources.ResourceManager.GetResourceSet(culture, true, false)!.Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!);
            Assert.That(texts.Keys, Is.EquivalentTo(names));
            Assert.That(texts.Values, Has.All.Matches<string>(x => x.Length > 0 && x == x.Trim()));
        }
    }

    /// <summary>Each command has its own name and description in both languages, and they fit into the packet.</summary>
    /// <remarks>Only one Vietnamese name of the specification is too long, by one letter. The packet cuts it.</remarks>
    [Test]
    public void CommandsHaveTheirTexts()
    {
        var commands = typeof(IChatCommandPlugIn).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(IChatCommandPlugIn))).ToList();
        Assert.That(commands, Has.Count.EqualTo(ChatCommands.ChatCommandTable.Lines.Count));
        foreach (var command in commands)
        {
            var display = command.GetCustomAttribute<DisplayAttribute>();
            Assert.That((display?.ResourceType, display?.Name), Is.EqualTo((typeof(PlugInResources), $"{GetPrefix(command)}_Name")));
            Assert.That(display!.Description, Is.EqualTo($"{GetPrefix(command)}_Description"));
            PlugInResources.Culture = CultureInfo.InvariantCulture;
            var (name, description) = (display.GetName()!, display.GetDescription()!);
            PlugInResources.Culture = Vietnamese;
            Assert.That(display.GetName(), Is.Not.EqualTo(name));
            Assert.That(display.GetDescription(), Is.Not.EqualTo(description));
            Assert.That(new[] { name, display.GetName()! }.Max(Encoding.UTF8.GetByteCount), Is.LessThanOrEqualTo(command == typeof(SkipMiniGameWaitChatCommandPlugIn) ? 50 : 48), command.Name);
            Assert.That(new[] { description, display.GetDescription()! }.Max(Encoding.UTF8.GetByteCount), Is.LessThanOrEqualTo(256), command.Name);
        }
    }

    /// <summary>Each plug-in shows the host its own name and description in both languages.</summary>
    /// <remarks>Commands have their own test. The specification has no texts for a few plug-ins.</remarks>
    [Test]
    public void PlugInsHaveTheirTexts()
    {
        var plugIns = typeof(PlugInResources).Assembly.GetTypes().Where(x => x.GetCustomAttribute<PlugInAttribute>() is not null && !x.IsAssignableTo(typeof(IChatCommandPlugIn)) && !WithoutTexts.Contains(x)).ToList();
        Assert.That(plugIns, Has.Count.GreaterThan(100));
        Assert.Multiple(() =>
        {
            foreach (var plugIn in plugIns)
            {
                var display = plugIn.GetCustomAttribute<DisplayAttribute>(false);
                Assert.That((display?.ResourceType, display?.Name, display?.Description), Is.EqualTo((typeof(PlugInResources), $"{plugIn.Name}_Name", $"{plugIn.Name}_Description")));
                PlugInResources.Culture = CultureInfo.InvariantCulture;
                var description = display?.GetDescription();
                PlugInResources.Culture = Vietnamese;
                Assert.That(display?.GetDescription(), Is.Not.EqualTo(description), plugIn.Name);
            }
        });
    }

    /// <summary>Plug-ins without texts stay so, like in the specification.</summary>
    /// <param name="plugIn">The type of the plug-in.</param>
    [TestCaseSource(nameof(WithoutTexts))]
    public void PlugInsWithoutTexts(Type plugIn) => Assert.That(plugIn.GetCustomAttribute<DisplayAttribute>(), Is.Null);

    /// <summary>The names of the specification.</summary>
    /// <param name="plugIn">The type of the plug-in.</param>
    /// <param name="english">The English name.</param>
    /// <param name="vietnamese">The Vietnamese name.</param>
    [TestCase(typeof(BloodCastleArchangelTalkPlugIn), "Blood Castle Archangel", "Tổng lãnh thiên thần Huyết Lâu")]
    [TestCase(typeof(BloodCastleStartPlugIn), "Blood Castle", "Huyết Lâu")]
    [TestCase(typeof(CashShopFeaturePlugIn), "Cash shop", "Cửa hàng tiền mặt")]
    [TestCase(typeof(CashShopVersionPlugIn), "Cash shop version", "Phiên bản cửa hàng tiền mặt")]
    [TestCase(typeof(ChaosCastleStartPlugIn), "Chaos Castle", "Hỗn Nguyên Lâu")]
    [TestCase(typeof(DevilSquareStartPlugIn), "Devil Square", "Quảng Trường Quỷ")]
    [TestCase(typeof(DoppelgangerRewardChestPlugIn), "Doppelganger reward chests", "Rương thưởng Doppelganger")]
    [TestCase(typeof(DuelSpawnGatePlugIn), "DuelSpawnGatePlugIn", "Cổng xuất hiện khi đấu tay đôi")]
    [TestCase(typeof(DurabilityDecayPlugIn), "Durability Decay", "Giảm độ bền theo thời gian")]
    [TestCase(typeof(EvilSpiritAnimationCounterStrategy), "Evil Spirit animation counter", "Bộ đếm hoạt ảnh Evil Spirit")]
    [TestCase(typeof(GameEventPublisherPlugIn), "Game Event Publisher", "Phát sự kiện game")]
    [TestCase(typeof(GoblinPointsForPlayTimePlugIn), "Goblin Points for play time", "Goblin Point theo thời gian chơi")]
    [TestCase(typeof(GoldenInvasionPlugIn), "Golden Invasion", "Quái Vàng xâm lăng")]
    [TestCase(typeof(GuildWarKillScorePlugIn), "Guild soccer kill score", "Điểm hạ gục trong bóng đá guild")]
    [TestCase(typeof(HappyHourPlugIn), "Happy Hour", "Giờ vàng")]
    [TestCase(typeof(HelpCommand), "Help command", "Lệnh trợ giúp")]
    [TestCase(typeof(IllusionTempleAllianceStorageTalkPlugIn), "Illusion Temple Alliance Item Storage", "Kho vật phẩm Liên minh Đền Ảo Ảnh")]
    [TestCase(typeof(IllusionTempleIllusionStorageTalkPlugIn), "Illusion Temple Illusion Item Storage", "Kho vật phẩm Ảo Ảnh Đền Ảo Ảnh")]
    [TestCase(typeof(IllusionTempleStartPlugIn), "Illusion Temple", "Đền Ảo Ảnh")]
    [TestCase(typeof(IllusionTempleStoneStatueTalkPlugIn), "Illusion Temple Stone Statue", "Tượng đá Đền Ảo Ảnh")]
    [TestCase(typeof(InventoryExtensionDeliveryPlugIn), "Cash shop: Magic Backpack", "Cửa hàng tiền mặt: Magic Backpack")]
    [TestCase(typeof(KanturuGatewayPlugIn), "KanturuGatewayPlugIn", "Cổng Kanturu")]
    [TestCase(typeof(KanturuStartPlugIn), "Kanturu", "Kanturu")]
    [TestCase(typeof(KundunHealthRefillPlugIn), "Kundun health refill", "Kundun hồi máu")]
    [TestCase(typeof(LearnSkillsByLevelPlugIn), "Learn skills by level", "Học kỹ năng theo cấp")]
    [TestCase(typeof(ListCommand), "List command", "Lệnh liệt kê")]
    [TestCase(typeof(LoginTimeoutPlugIn), "Login Timeout", "Hết thời gian đăng nhập")]
    [TestCase(typeof(LostConnectionDetectionPlugIn), "Lost connection detection", "Phát hiện mất kết nối")]
    [TestCase(typeof(MaximumConnectionsPerIpPlugIn), "Maximum Connections Per IP", "Số kết nối tối đa mỗi IP")]
    [TestCase(typeof(MonsterAmountPlugIn), "Monster amount per map", "Số lượng quái theo bản đồ")]
    [TestCase(typeof(MonsterAttributeScaler), "Monster Attribute Scaler", "Tăng chỉ số quái")]
    [TestCase(typeof(MultiShotAnimationCounterStrategy), "Multi-Shot animation counter", "Bộ đếm hoạt ảnh Multi-Shot")]
    [TestCase(typeof(PeriodicSaveProgressPlugIn), "Periodic Save Progress", "Lưu tiến trình định kỳ")]
    [TestCase(typeof(PetExperiencePlugIn), "PetExperiencePlugIn", "Kinh nghiệm thú cưng")]
    [TestCase(typeof(PlayerLosesExperienceAfterDeathPlugIn), "Player exp loss after death", "Mất kinh nghiệm khi chết")]
    [TestCase(typeof(PlayerLosesMoneyAfterDeathPlugIn), "Player money loss after death", "Mất zen khi chết")]
    [TestCase(typeof(PlayerShopCurrenciesFeaturePlugIn), "Player shop currencies", "Tiền tệ cửa hàng người chơi")]
    [TestCase(typeof(QuestMonsterKillCountPlugIn), "Count killed quest monsters", "Đếm quái nhiệm vụ đã giết")]
    [TestCase(typeof(RageFighterCharacterCardDeliveryPlugIn), "Cash shop: Rage Fighter Character Card", "Cửa hàng tiền mặt: Rage Fighter Character Card")]
    [TestCase(typeof(RedDragonInvasionPlugIn), "Red Dragon Invasion", "Rồng Đỏ xâm lăng")]
    [TestCase(typeof(ResetFeaturePlugIn), "Reset Feature", "Tính năng reset")]
    [TestCase(typeof(SelfDefensePlugIn), "Self Defense", "Tự vệ")]
    [TestCase(typeof(ServerAnnouncementsPlugIn), "Server announcements", "Thông báo máy chủ")]
    [TestCase(typeof(ShieldRecoveryHiatusPlugIn), "Shield Recovery Hiatus", "Tạm ngưng hồi SD")]
    [TestCase(typeof(ShowMessageToAllWhenPlayerEnteredWorldPlugIn), "Show Message To All When Player Entered World", "Thông báo cho mọi người khi người chơi vào game")]
    [TestCase(typeof(ShowShopCurrenciesAfterEnterWorldPlugIn), "Show player shop currencies after entering the game", "Hiện tiền tệ cửa hàng người chơi khi vào game")]
    [TestCase(typeof(SignOfDimensionsStackedPlugIn), "Sign of dimensions stack transformation", "Ghép chồng Sign of Dimensions")]
    [TestCase(typeof(SoccerSpawnGatePlugIn), "SoccerSpawnGatePlugIn", "Cổng xuất hiện bóng đá")]
    [TestCase(typeof(SpeedHackDetectPlugIn), "Speedhack Anti-Cheat", "Chống hack tốc độ")]
    [TestCase(typeof(StatResetFeaturePlugIn), "Stat Reset Feature", "Tính năng đặt lại chỉ số")]
    [TestCase(typeof(SummonerCharacterCardDeliveryPlugIn), "Cash shop: Summoner Character Card", "Cửa hàng tiền mặt: Summoner Character Card")]
    [TestCase(typeof(SuspiciousScrapOfPaperStackedPlugIn), "Suspicious scrap of paper stack transformation", "Ghép chồng Suspicious Scrap of Paper")]
    [TestCase(typeof(SymbolOfKundunStackedPlugIn), "SymbolOfKundunStackedPlugIn", "Ghép chồng Symbol of Kundun")]
    [TestCase(typeof(TwisterAnimationCounterStrategy), "Twister animation counter", "Bộ đếm hoạt ảnh Twister")]
    [TestCase(typeof(UnlockDarkLordAtLevel250), "UnlockDarkLordAtLevel250", "Mở khóa Dark Lord ở cấp 250")]
    [TestCase(typeof(UnlockMagicGladiatorAtLevel220), "UnlockMagicGladiatorAtLevel220", "Mở khóa Magic Gladiator ở cấp 220")]
    [TestCase(typeof(UnlockRageFighterAtLevel150), "UnlockRageFighterAtLevel150", "Mở khóa Rage Fighter ở cấp 150")]
    [TestCase(typeof(UnlockSummonerAtLevel1), "UnlockSummonerAtLevel1", "Mở khóa Summoner ở cấp 1")]
    [TestCase(typeof(UpdateIsInSafezoneAfterPlayerMoved), "UpdateIsInSafezoneAfterPlayerMoved", "Cập nhật vùng an toàn sau khi di chuyển")]
    [TestCase(typeof(UpdatePetCommandManagerOnItemMovePlugIn), "Update Pet Command Manager On Item Move", "Cập nhật lệnh thú cưng khi di chuyển vật phẩm")]
    [TestCase(typeof(VaultExtensionDeliveryPlugIn), "Cash shop: Vault Expansion Certificate", "Cửa hàng tiền mặt: Vault Expansion Certificate")]
    [TestCase(typeof(WanderingMerchantsPlugIn), "Wandering Merchants", "Thương nhân lang thang")]
    [TestCase(typeof(WeatherUpdatePlugIn), "Weather Update", "Cập nhật thời tiết")]
    [TestCase(typeof(WhiteWizardInvasionPlugIn), "White Wizard Invasion", "Phù Thủy Trắng xâm lăng")]
    public void NamesOfSpecification(Type plugIn, string english, string vietnamese)
    {
        var display = plugIn.GetCustomAttribute<DisplayAttribute>()!;
        PlugInResources.Culture = CultureInfo.InvariantCulture;
        Assert.That(display.GetName(), Is.EqualTo(english));
        PlugInResources.Culture = Vietnamese;
        Assert.That(display.GetName(), Is.EqualTo(vietnamese));
    }

    /// <summary>Each text belongs to the member of the same name, and settings show their names in both languages.</summary>
    /// <remarks>The two commands for remote windows share their settings.</remarks>
    [Test]
    public void EachTextIsUsed()
    {
        var types = typeof(PlugInResources).Assembly.GetTypes();
        var members = types.Concat<MemberInfo>(types.SelectMany(x => x.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(y => y is PropertyInfo or FieldInfo)));
        var displays = members.Select(x => (Member: x, Display: x.GetCustomAttribute<DisplayAttribute>(false)!)).Where(x => x.Display?.ResourceType == typeof(PlugInResources)).ToList();
        var keys = displays.SelectMany(x => new[] { x.Display.Name, x.Display.Description }).OfType<string>().ToHashSet();
        var names = typeof(PlugInResources).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).Select(x => x.Name);
        Assert.That(names.Except(keys).Except([nameof(PlugInResources.BaseInvasionPlugIn_DefaultStartMessage)]), Has.All.StartsWith("OpenWarehouseChatCommandConfiguration_"));
        Assert.Multiple(() =>
        {
            foreach (var (member, display) in displays.Where(x => x.Member is not Type))
            {
                Assert.That(Regex.Replace(display.Name!, "_(Name|Caption)$", string.Empty), Does.EndWith($"_{member.Name}"));
                Assert.That(display.Description, Is.Null.Or.EndsWith($"_{member.Name}_Description"));
                PlugInResources.Culture = CultureInfo.InvariantCulture;
                var (name, description) = (display.GetName(), display.GetDescription());
                Assert.That(name, Is.Not.Empty.And.Not.EqualTo(display.Name));
                PlugInResources.Culture = Vietnamese;
                Assert.That(display.GetName(), Is.Not.Empty);
                Assert.That(display.GetDescription(), description is null ? Is.Null : Is.Not.EqualTo(description));
            }
        });
    }

    private static string GetPrefix(Type command) => command == typeof(ShowNpcIdsChatCommand) ? $"{command.Name}_{command.Name}" : command.Name;
}
