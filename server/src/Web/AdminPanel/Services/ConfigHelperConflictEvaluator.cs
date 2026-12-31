// <copyright file="ConfigHelperConflictEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>
/// Pure evaluator that compares current live/manual <c>/config-helper</c> values against
/// the selected helper preset values, flagging diverging manual overrides and out-of-range
/// raw values with side-by-side values and plain-language EN/VI impact notes (<c>UX-RAW-13</c>).
/// </summary>
public static class ConfigHelperConflictEvaluator
{
    /// <summary>
    /// Evaluates conflicts and out-of-range manual overrides between <paramref name="current"/>
    /// (live/manual values) and <paramref name="selectedPreset"/> (selected helper preset values).
    /// </summary>
    /// <param name="current">Current live or manually edited configuration document.</param>
    /// <param name="selectedPreset">Selected helper preset document to compare against.</param>
    /// <returns>A <see cref="ConflictReport"/> listing all diverging or out-of-range fields.</returns>
    public static ConflictReport Evaluate(
        ConfigHelperPresetService.ConfigHelperPresetDocument current,
        ConfigHelperPresetService.ConfigHelperPresetDocument selectedPreset)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(selectedPreset);

        var items = new List<ConflictItem>();

        EvaluateSkill(items, current.Skill, selectedPreset.Skill);
        EvaluateDrop(items, current.Drop, selectedPreset.Drop);
        EvaluateChaosMix(items, current.ChaosMix, selectedPreset.ChaosMix);
        EvaluateMonster(items, current.Monster, selectedPreset.Monster);
        EvaluateSchedule(items, current.Schedule, selectedPreset.Schedule);
        EvaluatePvpSiege(items, current.PvpSiege, selectedPreset.PvpSiege);
        EvaluateEconomy(items, current.Economy, selectedPreset.Economy);
        EvaluateProgression(items, current.Progression, selectedPreset.Progression);
        EvaluateShopVip(items, current.ShopVip, selectedPreset.ShopVip);
        EvaluateGuildPartySocial(items, current.GuildPartySocial, selectedPreset.GuildPartySocial);
        EvaluateSecurityGuard(items, current.SecurityGuard, selectedPreset.SecurityGuard);

        if (current.SeasonNine is not null && selectedPreset.SeasonNine is not null)
        {
            EvaluateSeasonNine(items, current.SeasonNine, selectedPreset.SeasonNine);
        }

        return new ConflictReport(items);
    }

    private static void EvaluateSkill(
        List<ConflictItem> items,
        ConfigHelperPresetService.SkillTuningOptions cur,
        ConfigHelperPresetService.SkillTuningOptions pre)
    {
        const string key = "skill";
        const string secEn = "1. Skill Mana / AG & Buffs";
        const string secVi = "1. Mana / AG & Buff Kỹ năng";

        CheckDouble(
            items,
            "skill-mana",
            key,
            secEn,
            secVi,
            "Mana Multiplier",
            "Hệ số Mana",
            cur.ManaMultiplier,
            pre.ManaMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Skill Mana cost scaling will change across all skills.",
            "Hệ số tiêu hao Mana của tất cả kỹ năng sẽ thay đổi.");
        CheckDouble(
            items,
            "skill-ag",
            key,
            secEn,
            secVi,
            "Ability (AG) Multiplier",
            "Hệ số Nội lực (AG)",
            cur.AbilityMultiplier,
            pre.AbilityMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Skill Ability (AG) cost scaling will change across all skills.",
            "Hệ số tiêu hao Nội lực (AG) của tất cả kỹ năng sẽ thay đổi.");
        CheckDouble(
            items,
            "skill-dur",
            key,
            secEn,
            secVi,
            "Buff Duration Multiplier",
            "Hệ số Thời gian buff",
            cur.BuffDurationMultiplier,
            pre.BuffDurationMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Skill buff and cooldown durations will be rescaled.",
            "Thời gian duy trì buff kỹ năng sẽ được tính lại.");
    }

    private static void EvaluateDrop(
        List<ConflictItem> items,
        ConfigHelperPresetService.DropTuningOptions cur,
        ConfigHelperPresetService.DropTuningOptions pre)
    {
        const string key = "drop";
        const string secEn = "2. Drop-Rate & Ground Drops";
        const string secVi = "2. Tỉ lệ rơi đồ & Rơi đất";

        CheckDouble(
            items,
            "drop-mult",
            key,
            secEn,
            secVi,
            "Drop Chance Multiplier",
            "Hệ số Tỉ lệ rơi",
            cur.DropChanceMultiplier,
            pre.DropChanceMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Item drop probability across matching drop groups will be overwritten.",
            "Tỉ lệ rơi vật phẩm của các nhóm rơi tương ứng sẽ bị ghi đè.");
        CheckInt(
            items,
            "drop-item-sec",
            key,
            secEn,
            secVi,
            "Item Drop Duration",
            "Thời gian tồn tại đồ rơi",
            cur.ItemDropDurationSeconds,
            pre.ItemDropDurationSeconds,
            ConfigHelperPresetService.MinDropDurationSeconds,
            ConfigHelperPresetService.MaxDropDurationSeconds,
            "s",
            "Ground item despawn timer will change, affecting loot pickup windows.",
            "Thời gian đồ tồn tại trên đất sẽ thay đổi, ảnh hưởng thời gian nhặt đồ.");
        CheckInt(
            items,
            "drop-zen-sec",
            key,
            secEn,
            secVi,
            "Zen Drop Duration",
            "Thời gian tồn tại Zen rơi",
            cur.MoneyDropDurationSeconds,
            pre.MoneyDropDurationSeconds,
            ConfigHelperPresetService.MinDropDurationSeconds,
            ConfigHelperPresetService.MaxDropDurationSeconds,
            "s",
            "Ground Zen despawn timer will change.",
            "Thời gian Zen tồn tại trên đất sẽ thay đổi.");
        CheckInt(
            items,
            "drop-opt",
            key,
            secEn,
            secVi,
            "Max Item Option Level",
            "Cấp Option tối đa",
            cur.MaxItemOptionLevel,
            pre.MaxItemOptionLevel,
            ConfigHelperPresetService.MinMaxItemOptionLevel,
            ConfigHelperPresetService.MaxMaxItemOptionLevel,
            string.Empty,
            "Maximum Life option level on dropped items will change.",
            "Cấp dòng Life tối đa trên vật phẩm rơi sẽ thay đổi.");
        CheckInt(
            items,
            "drop-exc",
            key,
            secEn,
            secVi,
            "Excellent Drop Level Delta",
            "Chênh lệch cấp rơi đồ Hoàn Hảo",
            cur.ExcellentDropLevelDelta,
            pre.ExcellentDropLevelDelta,
            ConfigHelperPresetService.MinExcellentDropLevelDelta,
            ConfigHelperPresetService.MaxExcellentDropLevelDelta,
            string.Empty,
            "Monster level delta required for Excellent drops will change.",
            "Chênh lệch cấp quái để rơi đồ Hoàn Hảo sẽ thay đổi.");
    }

    private static void EvaluateChaosMix(
        List<ConflictItem> items,
        ConfigHelperPresetService.ChaosMixTuningOptions cur,
        ConfigHelperPresetService.ChaosMixTuningOptions pre)
    {
        const string key = "chaosMix";
        const string secEn = "3. Chaos Mix & Zen Cost";
        const string secVi = "3. Tỉ lệ Chaos Mix & Phí Zen";

        CheckDouble(
            items,
            "chaos-rate",
            key,
            secEn,
            secVi,
            "Success Rate Multiplier",
            "Hệ số Tỉ lệ thành công",
            cur.SuccessRateMultiplier,
            pre.SuccessRateMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Chaos Machine crafting success chances will be rescaled.",
            "Tỉ lệ thành công khi ép đồ tại Máy Chaos sẽ bị tính lại.");
        CheckDouble(
            items,
            "chaos-zen",
            key,
            secEn,
            secVi,
            "Zen Cost Multiplier",
            "Hệ số Phí Zen",
            cur.ZenCostMultiplier,
            pre.ZenCostMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Zen fees for Chaos Mix recipes will be overwritten.",
            "Phí Zen cho các công thức ép Chaos sẽ bị ghi đè.");
        CheckInt(
            items,
            "chaos-cap",
            key,
            secEn,
            secVi,
            "Max Success Cap",
            "Trần tỉ lệ thành công",
            cur.MaxSuccessPercentCap,
            pre.MaxSuccessPercentCap,
            ConfigHelperPresetService.MinChaosSuccessPercent,
            ConfigHelperPresetService.MaxChaosSuccessPercent,
            "%",
            "Maximum Chaos Mix success cap will be updated.",
            "Trần tỉ lệ thành công tối đa của Máy Chaos sẽ được cập nhật.");
    }

    private static void EvaluateMonster(
        List<ConflictItem> items,
        ConfigHelperPresetService.MonsterTuningOptions cur,
        ConfigHelperPresetService.MonsterTuningOptions pre)
    {
        const string key = "monster";
        const string secEn = "4. Per-Map Monster Tuning";
        const string secVi = "4. Chỉ số Quái theo bản đồ";

        CheckDouble(
            items,
            "mon-hp",
            key,
            secEn,
            secVi,
            "Monster HP Multiplier",
            "Hệ số Máu (HP) quái",
            cur.HealthMultiplier,
            pre.HealthMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Monster HP in the selected map scope will be overwritten.",
            "Máu (HP) của quái trong phạm vi bản đồ đã chọn sẽ bị ghi đè.");
        CheckDouble(
            items,
            "mon-dmg",
            key,
            secEn,
            secVi,
            "Monster DMG Multiplier",
            "Hệ số Sát thương quái",
            cur.DamageMultiplier,
            pre.DamageMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Monster base damage in the selected map scope will change.",
            "Sát thương cơ bản của quái trong phạm vi bản đồ sẽ thay đổi.");
        CheckDouble(
            items,
            "mon-def",
            key,
            secEn,
            secVi,
            "Monster DEF Multiplier",
            "Hệ số Phòng thủ quái",
            cur.DefenseMultiplier,
            pre.DefenseMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Monster defense in the selected map scope will change.",
            "Phòng thủ của quái trong phạm vi bản đồ sẽ thay đổi.");
    }

    private static void EvaluateSchedule(
        List<ConflictItem> items,
        ConfigHelperPresetService.ScheduleTuningOptions cur,
        ConfigHelperPresetService.ScheduleTuningOptions pre)
    {
        const string key = "schedule";
        const string secEn = "5. Events, Bosses & Dark Elf 412";
        const string secVi = "5. Sự kiện, Boss & Dark Elf 412";

        CheckInt(
            items,
            "sched-interval",
            key,
            secEn,
            secVi,
            "Schedule Interval",
            "Chu kỳ lịch",
            cur.IntervalMinutes,
            pre.IntervalMinutes,
            ConfigHelperPresetService.MinScheduleIntervalMinutes,
            ConfigHelperPresetService.MaxScheduleIntervalMinutes,
            "m",
            "Event and Dark Elf 412 respawn cadence will be updated.",
            "Chu kỳ mở sự kiện và hồi sinh Dark Elf 412 sẽ thay đổi.");
    }

    private static void EvaluatePvpSiege(
        List<ConflictItem> items,
        ConfigHelperPresetService.PvpSiegeTuningOptions cur,
        ConfigHelperPresetService.PvpSiegeTuningOptions pre)
    {
        const string key = "pvpSiege";
        const string secEn = "6. PvP, PK, Duel, Gens & Siege";
        const string secVi = "6. PvP, Rửa tội, Đấu tay đôi, Gens & Công thành";

        CheckBool(
            items,
            "pvp-limits",
            key,
            secEn,
            secVi,
            "Combat Limits Enabled",
            "Bật giới hạn PvP",
            cur.CombatLimitsEnabled,
            pre.CombatLimitsEnabled,
            "PvP damage caps and reduction rules will change state.",
            "Trạng thái bật/tắt giới hạn sát thương PvP sẽ thay đổi.");
        CheckInt(
            items,
            "pvp-dr",
            key,
            secEn,
            secVi,
            "PvP Damage Reduction",
            "Giảm sát thương PvP",
            cur.PvpDamageReductionPercent,
            pre.PvpDamageReductionPercent,
            0,
            90,
            "%",
            "Global PvP damage reduction percentage will be overwritten.",
            "Tỉ lệ giảm sát thương PvP toàn thế giới sẽ bị ghi đè.");
        CheckInt(
            items,
            "pvp-class-dmg",
            key,
            secEn,
            secVi,
            "PvP Class Damage %",
            "Sát thương PvP chủng tộc %",
            cur.PvpClassDamagePercent,
            pre.PvpClassDamagePercent,
            10,
            300,
            "%",
            "Overall PvP class damage multiplier will be overwritten.",
            "Hệ số sát thương PvP theo chủng tộc sẽ bị ghi đè.");
        CheckInt(
            items,
            "pk-zen",
            key,
            secEn,
            secVi,
            "PK Clear Zen / Kill",
            "Phí Zen rửa tội / mạng",
            cur.PkClearZenCostPerKill,
            pre.PkClearZenCostPerKill,
            0,
            100_000_000,
            string.Empty,
            "Zen cost per PK kill for /pkclear will be overwritten.",
            "Phí Zen mỗi mạng khi dùng lệnh /pkclear sẽ bị ghi đè.");
        CheckInt(
            items,
            "duel-score",
            key,
            secEn,
            secVi,
            "Duel Max Score",
            "Điểm thắng Đấu tay đôi",
            cur.DuelMaxScore,
            pre.DuelMaxScore,
            1,
            50,
            string.Empty,
            "Number of rounds needed to win a Duel will change.",
            "Số điểm cần để thắng trận Đấu tay đôi sẽ thay đổi.");
        CheckInt(
            items,
            "siege-crown",
            key,
            secEn,
            secVi,
            "Crown Hold Seconds",
            "Thời gian giữ ấn (giây)",
            cur.SiegeCrownHoldSeconds,
            pre.SiegeCrownHoldSeconds,
            5,
            180,
            "s",
            "Castle Siege crown hold duration will be overwritten.",
            "Thời gian giữ ấn Công thành chiến sẽ bị ghi đè.");
    }

    private static void EvaluateEconomy(
        List<ConflictItem> items,
        ConfigHelperPresetService.EconomyTuningOptions cur,
        ConfigHelperPresetService.EconomyTuningOptions pre)
    {
        const string key = "economy";
        const string secEn = "7. Economy, Zen & Jewel Rates";
        const string secVi = "7. Kinh tế, Zen & Tỉ lệ Ngọc";

        CheckInt(
            items,
            "eco-inv-zen",
            key,
            secEn,
            secVi,
            "Max Inventory Zen",
            "Giới hạn Zen túi đồ",
            cur.MaxInventoryMoney,
            pre.MaxInventoryMoney,
            0,
            2_000_000_000,
            string.Empty,
            "Character inventory Zen cap will be overwritten.",
            "Giới hạn Zen tối đa trong túi đồ nhân vật sẽ bị ghi đè.");
        CheckInt(
            items,
            "eco-vault-zen",
            key,
            secEn,
            secVi,
            "Max Vault Zen",
            "Giới hạn Zen hòm đồ",
            cur.MaxVaultMoney,
            pre.MaxVaultMoney,
            0,
            2_000_000_000,
            string.Empty,
            "Account vault Zen cap will be overwritten.",
            "Giới hạn Zen tối đa trong hòm đồ sẽ bị ghi đè.");
        CheckInt(
            items,
            "eco-zen-mult",
            key,
            secEn,
            secVi,
            "Zen Drop Multiplier %",
            "Hệ số Zen rơi %",
            cur.ZenDropMultiplierPercent,
            pre.ZenDropMultiplierPercent,
            10,
            1000,
            "%",
            "Server-wide Zen drop rate will be overwritten.",
            "Tỉ lệ rơi Zen toàn thế giới sẽ bị ghi đè.");
        CheckDouble(
            items,
            "eco-auc-fee",
            key,
            secEn,
            secVi,
            "Auction Fee %",
            "Phí Đấu giá %",
            cur.AuctionFeePercent,
            pre.AuctionFeePercent,
            0.0,
            50.0,
            "%",
            "Player auction house commission fee will change.",
            "Phí sàn Đấu giá của người chơi sẽ thay đổi.");
        CheckDouble(
            items,
            "eco-bless",
            key,
            secEn,
            secVi,
            "Bless Drop Multiplier",
            "Hệ số rơi Ngọc Ước Nguyện",
            cur.BlessDropMultiplier,
            pre.BlessDropMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Jewel of Bless drop rate multiplier will change.",
            "Hệ số rơi Ngọc Ước Nguyện sẽ thay đổi.");
    }

    private static void EvaluateProgression(
        List<ConflictItem> items,
        ConfigHelperPresetService.ProgressionTuningOptions cur,
        ConfigHelperPresetService.ProgressionTuningOptions pre)
    {
        const string key = "progression";
        const string secEn = "8. Progression, Resets & Classes";
        const string secVi = "8. Tiến trình, Reset & Chủng tộc";

        CheckDouble(
            items,
            "prog-exp",
            key,
            secEn,
            secVi,
            "EXP Rate",
            "Hệ số EXP",
            cur.ExperienceRate,
            pre.ExperienceRate,
            0.10,
            1000.0,
            "x",
            "Server base Experience rate will be overwritten.",
            "Hệ số EXP gốc của thế giới sẽ bị ghi đè.");
        CheckDouble(
            items,
            "prog-mexp",
            key,
            secEn,
            secVi,
            "Master EXP Rate",
            "Hệ số Master EXP",
            cur.MasterExperienceRate,
            pre.MasterExperienceRate,
            0.10,
            1000.0,
            "x",
            "Master Experience rate will be overwritten.",
            "Hệ số Master EXP sẽ bị ghi đè.");
        CheckInt(
            items,
            "prog-maxlvl",
            key,
            secEn,
            secVi,
            "Max Level",
            "Cấp độ tối đa",
            cur.MaximumLevel,
            pre.MaximumLevel,
            1,
            1000,
            string.Empty,
            "Maximum character level cap will be overwritten.",
            "Giới hạn cấp độ nhân vật tối đa sẽ bị ghi đè.");
        CheckInt(
            items,
            "prog-maxresets",
            key,
            secEn,
            secVi,
            "Maximum Resets",
            "Số Reset tối đa",
            cur.MaximumResets,
            pre.MaximumResets,
            0,
            10_000,
            string.Empty,
            "Maximum allowed resets per character will change.",
            "Số lần Reset tối đa mỗi nhân vật sẽ thay đổi.");
        CheckInt(
            items,
            "prog-t1-lvl",
            key,
            secEn,
            secVi,
            "Reset Tier 1 Required Level",
            "Reset Bậc 1 Cấp yêu cầu",
            cur.Tier1RequiredLevel,
            pre.Tier1RequiredLevel,
            1,
            1000,
            string.Empty,
            "Required level for Tier 1 Reset will change.",
            "Cấp yêu cầu để Reset Bậc 1 sẽ thay đổi.");
    }

    private static void EvaluateShopVip(
        List<ConflictItem> items,
        ConfigHelperPresetService.ShopVipTuningOptions cur,
        ConfigHelperPresetService.ShopVipTuningOptions pre)
    {
        const string key = "shopVip";
        const string secEn = "9. Cash Shop, VIP & WebShop";
        const string secVi = "9. Cash Shop, VIP & WebShop";

        CheckInt(
            items,
            "shop-disc",
            key,
            secEn,
            secVi,
            "Global Discount %",
            "Giảm giá toàn Shop %",
            cur.GlobalDiscountPercent,
            pre.GlobalDiscountPercent,
            0,
            90,
            "%",
            "Global Cash Shop / WebShop discount will be overwritten.",
            "Mức giảm giá toàn Shop sẽ bị ghi đè.");
        CheckBool(
            items,
            "shop-vip",
            key,
            secEn,
            secVi,
            "VIP System Enabled",
            "Bật hệ thống VIP",
            cur.VipEnabled,
            pre.VipEnabled,
            "VIP membership availability will change.",
            "Trạng thái bật/tắt hệ thống VIP sẽ thay đổi.");
        CheckDouble(
            items,
            "shop-mult",
            key,
            secEn,
            secVi,
            "Cash Shop Price Multiplier",
            "Hệ số giá Cash Shop",
            cur.CashShopPriceMultiplier,
            pre.CashShopPriceMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Cash Shop item pricing multiplier will be overwritten.",
            "Hệ số giá vật phẩm Cash Shop sẽ bị ghi đè.");
    }

    private static void EvaluateGuildPartySocial(
        List<ConflictItem> items,
        ConfigHelperPresetService.GuildPartySocialTuningOptions cur,
        ConfigHelperPresetService.GuildPartySocialTuningOptions pre)
    {
        const string key = "guildPartySocial";
        const string secEn = "10. Guild, Party-EXP & Social";
        const string secVi = "10. Bang hội, Party-EXP & Giao tiếp";

        CheckInt(
            items,
            "gps-guild-lvl",
            key,
            secEn,
            secVi,
            "Guild Min Create Level",
            "Cấp tối thiểu lập Bang",
            cur.GuildMinimumCreateLevel,
            pre.GuildMinimumCreateLevel,
            1,
            400,
            string.Empty,
            "Minimum level required to create a Guild will change.",
            "Cấp tối thiểu để lập Bang hội sẽ thay đổi.");
        CheckInt(
            items,
            "gps-guild-max",
            key,
            secEn,
            secVi,
            "Guild Max Members",
            "Thành viên Bang tối đa",
            cur.GuildMaximumMembers,
            pre.GuildMaximumMembers,
            5,
            200,
            string.Empty,
            "Maximum guild member capacity will be overwritten.",
            "Số thành viên tối đa trong Bang hội sẽ bị ghi đè.");
        CheckInt(
            items,
            "gps-post-lvl",
            key,
            secEn,
            secVi,
            "/post Min Level",
            "Cấp tối thiểu dùng /post",
            cur.PostMinimumLevel,
            pre.PostMinimumLevel,
            0,
            400,
            string.Empty,
            "Minimum character level for /post global chat will change.",
            "Cấp tối thiểu để dùng lệnh chat toàn server /post sẽ thay đổi.");
    }

    private static void EvaluateSecurityGuard(
        List<ConflictItem> items,
        ConfigHelperPresetService.SecurityGuardTuningOptions cur,
        ConfigHelperPresetService.SecurityGuardTuningOptions pre)
    {
        const string key = "securityGuard";
        const string secEn = "11. Security, Anti-Flood & Rate Limits";
        const string secVi = "11. Bảo mật, Chống Flood & Giới hạn IP";

        CheckInt(
            items,
            "sec-preauth",
            key,
            secEn,
            secVi,
            "Pre-Auth Max Concurrent / IP",
            "Kết nối Pre-Auth tối đa / IP",
            cur.PreAuthMaxConcurrentPerIp,
            pre.PreAuthMaxConcurrentPerIp,
            1,
            1000,
            string.Empty,
            "Pre-authentication connection limit per IP will be overwritten.",
            "Giới hạn kết nối Pre-Auth mỗi IP sẽ bị ghi đè.");
        CheckInt(
            items,
            "sec-anticheat",
            key,
            secEn,
            secVi,
            "Anti-Cheat Max Connections / IP",
            "Kết nối Anti-Cheat tối đa / IP",
            cur.AntiCheatMaxConnectionsPerIp,
            pre.AntiCheatMaxConnectionsPerIp,
            1,
            100,
            string.Empty,
            "Simultaneous game connections allowed per IP will change.",
            "Số kết nối game tối đa trên mỗi IP sẽ thay đổi.");
        CheckBoolWithBounds(
            items,
            "sec-loopback",
            key,
            secEn,
            secVi,
            "Exempt Loopback",
            "Miễn trừ Loopback (localhost)",
            cur.ExemptLoopback,
            pre.ExemptLoopback,
            isOutOfRange: !cur.ExemptLoopback,
            "Loopback exemption is disabled; local admin/health checks could be throttled.",
            "Miễn trừ Loopback đang tắt; kiểm tra nội bộ có thể bị chặn.",
            "Loopback IP exemption setting will change.",
            "Cài đặt miễn trừ IP Loopback sẽ thay đổi.");
        CheckInt(
            items,
            "sec-lockout",
            key,
            secEn,
            secVi,
            "Account Lockout Minutes",
            "Thời gian khóa tài khoản (phút)",
            cur.AccountSafetyLockoutMinutes,
            pre.AccountSafetyLockoutMinutes,
            1,
            1440,
            "m",
            "Brute-force account lockout duration will change.",
            "Thời gian khóa tài khoản khi nhập sai mật khẩu sẽ thay đổi.");
    }

    private static void EvaluateSeasonNine(
        List<ConflictItem> items,
        ConfigHelperPresetService.SeasonNineTuningOptions cur,
        ConfigHelperPresetService.SeasonNineTuningOptions pre)
    {
        const string key = "seasonNine";
        const string secEn = "12. Season 9 Master Skill, Muun & Pentagram";
        const string secVi = "12. Season 9 Master Skill, Muun & Pentagram";

        CheckInt(
            items,
            "s9-master-cap",
            key,
            secEn,
            secVi,
            "Master Level Max Cap",
            "Trần Cấp Master tối đa",
            cur.MasterLevelMaxCap,
            pre.MasterLevelMaxCap,
            200,
            400,
            string.Empty,
            "Season 9 Master Level cap will be overwritten.",
            "Trần Cấp Master tối đa của Season 9 sẽ bị ghi đè.");
        CheckDouble(
            items,
            "s9-muun-evo",
            key,
            secEn,
            secVi,
            "Muun Evo Point Multiplier",
            "Hệ số điểm tiến hóa Muun",
            cur.MuunEvoPointMultiplier,
            pre.MuunEvoPointMultiplier,
            ConfigHelperPresetService.MinMultiplier,
            ConfigHelperPresetService.MaxMultiplier,
            "x",
            "Muun evolution point gain rate will change.",
            "Tỉ lệ nhận điểm tiến hóa Muun sẽ thay đổi.");
        CheckInt(
            items,
            "s9-pent-crit",
            key,
            secEn,
            secVi,
            "Pentagram Critical Bonus %",
            "Thưởng Chí mạng Pentagram %",
            cur.PentagramCriticalBonusPct,
            pre.PentagramCriticalBonusPct,
            0,
            100,
            "%",
            "Elemental Pentagram critical bonus will be overwritten.",
            "Chỉ số thưởng chí mạng nguyên tố Pentagram sẽ bị ghi đè.");
    }

    private static void CheckDouble(
        List<ConflictItem> items,
        string id,
        string sectionKey,
        string secEn,
        string secVi,
        string fieldEn,
        string fieldVi,
        double current,
        double preset,
        double min,
        double max,
        string suffix,
        string impactEn,
        string impactVi)
    {
        var outOfRange = !double.IsFinite(current) || current < min || current > max;
        var diverges = Math.Abs(current - preset) > 0.0001;
        if (!outOfRange && !diverges)
        {
            return;
        }

        var curStr = double.IsFinite(current)
            ? $"{current.ToString("0.##", CultureInfo.InvariantCulture)}{suffix}"
            : current.ToString(CultureInfo.InvariantCulture);
        var preStr = $"{preset.ToString("0.##", CultureInfo.InvariantCulture)}{suffix}";

        var noteEn = outOfRange
            ? $"Out-of-range manual value ({curStr}; allowed {min:0.##}{suffix}–{max:0.##}{suffix}). {impactEn}"
            : $"Manual value ({curStr}) differs from preset ({preStr}). {impactEn}";
        var noteVi = outOfRange
            ? $"Giá trị thủ công ngoài giới hạn ({curStr}; cho phép {min:0.##}{suffix}–{max:0.##}{suffix}). {impactVi}"
            : $"Giá trị thủ công ({curStr}) khác với gói ({preStr}). {impactVi}";

        items.Add(new ConflictItem(
            id,
            sectionKey,
            secEn,
            secVi,
            fieldEn,
            fieldVi,
            curStr,
            preStr,
            outOfRange,
            noteEn,
            noteVi));
    }

    private static void CheckInt(
        List<ConflictItem> items,
        string id,
        string sectionKey,
        string secEn,
        string secVi,
        string fieldEn,
        string fieldVi,
        int current,
        int preset,
        int min,
        int max,
        string suffix,
        string impactEn,
        string impactVi)
    {
        var outOfRange = current < min || current > max;
        var diverges = current != preset;
        if (!outOfRange && !diverges)
        {
            return;
        }

        var curStr = $"{current.ToString("N0", CultureInfo.InvariantCulture)}{suffix}";
        var preStr = $"{preset.ToString("N0", CultureInfo.InvariantCulture)}{suffix}";

        var noteEn = outOfRange
            ? $"Out-of-range manual value ({curStr}; allowed {min:N0}{suffix}–{max:N0}{suffix}). {impactEn}"
            : $"Manual value ({curStr}) differs from preset ({preStr}). {impactEn}";
        var noteVi = outOfRange
            ? $"Giá trị thủ công ngoài giới hạn ({curStr}; cho phép {min:N0}{suffix}–{max:N0}{suffix}). {impactVi}"
            : $"Giá trị thủ công ({curStr}) khác với gói ({preStr}). {impactVi}";

        items.Add(new ConflictItem(
            id,
            sectionKey,
            secEn,
            secVi,
            fieldEn,
            fieldVi,
            curStr,
            preStr,
            outOfRange,
            noteEn,
            noteVi));
    }

    private static void CheckBool(
        List<ConflictItem> items,
        string id,
        string sectionKey,
        string secEn,
        string secVi,
        string fieldEn,
        string fieldVi,
        bool current,
        bool preset,
        string impactEn,
        string impactVi)
    {
        if (current == preset)
        {
            return;
        }

        var curStr = current ? "Enabled" : "Disabled";
        var preStr = preset ? "Enabled" : "Disabled";

        items.Add(new ConflictItem(
            id,
            sectionKey,
            secEn,
            secVi,
            fieldEn,
            fieldVi,
            curStr,
            preStr,
            IsOutOfRange: false,
            ImpactNoteEn: $"Manual value ({curStr}) differs from preset ({preStr}). {impactEn}",
            ImpactNoteVi: $"Giá trị thủ công ({curStr}) khác với gói ({preStr}). {impactVi}"));
    }

    private static void CheckBoolWithBounds(
        List<ConflictItem> items,
        string id,
        string sectionKey,
        string secEn,
        string secVi,
        string fieldEn,
        string fieldVi,
        bool current,
        bool preset,
        bool isOutOfRange,
        string outOfRangeEn,
        string outOfRangeVi,
        string impactEn,
        string impactVi)
    {
        if (!isOutOfRange && current == preset)
        {
            return;
        }

        var curStr = current ? "Enabled" : "Disabled";
        var preStr = preset ? "Enabled" : "Disabled";

        items.Add(new ConflictItem(
            id,
            sectionKey,
            secEn,
            secVi,
            fieldEn,
            fieldVi,
            curStr,
            preStr,
            isOutOfRange,
            isOutOfRange ? outOfRangeEn : $"Manual value ({curStr}) differs from preset ({preStr}). {impactEn}",
            isOutOfRange ? outOfRangeVi : $"Giá trị thủ công ({curStr}) khác với gói ({preStr}). {impactVi}"));
    }

    /// <summary>Represents a single manual-override or out-of-range conflict between current config and selected preset.</summary>
    public sealed record ConflictItem(
        string Id,
        string SectionKey,
        string SectionEn,
        string SectionVi,
        string FieldEn,
        string FieldVi,
        string CurrentValue,
        string PresetValue,
        bool IsOutOfRange,
        string ImpactNoteEn,
        string ImpactNoteVi)
    {
        /// <summary>Gets the localized section title.</summary>
        public string LocalizedSection(bool vi) => vi ? this.SectionVi : this.SectionEn;

        /// <summary>Gets the localized field label.</summary>
        public string LocalizedField(bool vi) => vi ? this.FieldVi : this.FieldEn;

        /// <summary>Gets the localized plain-language impact note.</summary>
        public string LocalizedImpactNote(bool vi) => vi ? this.ImpactNoteVi : this.ImpactNoteEn;
    }

    /// <summary>Aggregated conflict evaluation report for <c>/config-helper</c>.</summary>
    public sealed record ConflictReport(IReadOnlyList<ConflictItem> Conflicts)
    {
        /// <summary>Gets an empty conflict report.</summary>
        public static ConflictReport Empty { get; } = new([]);

        /// <summary>Gets a value indicating whether any manual-override or out-of-range conflicts exist.</summary>
        public bool HasConflicts => this.Conflicts.Count > 0;

        /// <summary>Gets the number of conflicts where the current manual value is out-of-range.</summary>
        public int OutOfRangeCount => this.Conflicts.Count(c => c.IsOutOfRange);

        /// <summary>Gets a value indicating whether any out-of-range manual override exists.</summary>
        public bool HasOutOfRange => this.OutOfRangeCount > 0;

        /// <summary>Gets a value indicating whether explicit host confirmation is required before overwriting.</summary>
        public bool RequiresConfirmation => this.HasConflicts;

        /// <summary>Filters conflicts to a specific section key.</summary>
        public IReadOnlyList<ConflictItem> ForSection(string sectionKey) =>
            this.Conflicts
                .Where(c => string.Equals(c.SectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
                .ToList();
    }
}
