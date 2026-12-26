// <copyright file="LocalizeEventNoticesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Upgrades untouched English event notices, invasion announcements, and chat command defaults stored
/// in saved <see cref="PlugInConfiguration.CustomConfiguration"/> JSON so both English and Vietnamese
/// players receive messages in their account language. Host-customized texts are preserved.
/// </summary>
public abstract class LocalizeEventNoticesUpdatePlugInBase : UpdatePlugInBase
{
    private static readonly IReadOnlyList<TargetRule> Rules =
    [
        ForType<ChaosCastleStartPlugIn>(
            Replace("EntranceOpenedMessage", "Chaos Castle entrance is open and closes in {0} minute(s).", "Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau {0} phút."),
            Replace("EntranceClosedMessage", "Chaos Castle entrance closed.", "Cổng Hỗn Nguyên Lâu đã đóng.")),
        ForType<BloodCastleStartPlugIn>(
            Replace("EntranceOpenedMessage", "Blood Castle entrance is open and closes in {0} minute(s).", "Cổng Huyết Lâu đang mở và sẽ đóng sau {0} phút."),
            Replace("EntranceClosedMessage", "Blood Castle entrance closed.", "Cổng Huyết Lâu đã đóng.")),
        ForType<DevilSquareStartPlugIn>(
            Replace("EntranceOpenedMessage", "Devil Square entrance is open and closes in {0} minute(s).", "Cổng Quảng Trường Quỷ đang mở và sẽ đóng sau {0} phút."),
            Replace("EntranceClosedMessage", "Devil Square entrance closed.", "Cổng Quảng Trường Quỷ đã đóng.")),
        ForType<IllusionTempleStartPlugIn>(
            Replace("EntranceOpenedMessage", "Illusion Temple entrance is open and closes in {0} minute(s).", "Cổng Đền Ảo Ảnh đang mở và sẽ đóng sau {0} phút."),
            Replace("EntranceClosedMessage", "Illusion Temple entrance closed.", "Cổng Đền Ảo Ảnh đã đóng.")),
        ForType<KanturuStartPlugIn>(
            Replace("EntranceOpenedMessage", "Kanturu Refinery Tower entrance is open and closes in {0} minute(s).", "Cổng Tháp Tinh Luyện Kanturu đang mở và sẽ đóng sau {0} phút."),
            Replace("EntranceClosedMessage", "Kanturu Refinery Tower entrance closed.", "Cổng Tháp Tinh Luyện Kanturu đã đóng.")),
        ForType<HappyHourPlugIn>(
            Replace("StartMessage", "Happy Hour event has been started!", "Sự kiện giờ vàng đã bắt đầu!"),
            Replace("EndMessage", "Happy Hour event has ended!", "Sự kiện giờ vàng đã kết thúc!")),
        ForType<GoldenInvasionPlugIn>(
            Replace(
                "StartMessage",
                [
                    "[{mapName}] Golden invasion!",
                    "[{mapName}] Rồng Vàng / Quái Vàng xâm lăng!",
                    "[{mapName}] Golden invasion!||vi=[{mapName}] Rồng Vàng / Quái Vàng xâm lăng!",
                ],
                "[{mapName}] Golden invasion!",
                "[{mapName}] Quái vật vàng xâm lăng!"),
            Replace(
                "EndMessage",
                [
                    "[{mapName}] Golden invasion has ended.",
                    "[{mapName}] Đợt Rồng Vàng / Quái Vàng xâm lăng đã kết thúc.",
                    "[{mapName}] Golden invasion has ended.||vi=[{mapName}] Đợt Rồng Vàng / Quái Vàng xâm lăng đã kết thúc.",
                ],
                "[{mapName}] Golden invasion has ended.",
                "[{mapName}] Đợt quái vật vàng xâm lăng đã kết thúc.")),
        ForType<RedDragonInvasionPlugIn>(
            Replace("StartMessage", "[{mapName}] Red Dragon invasion!", "[{mapName}] Rồng Đỏ xâm lăng!"),
            Replace("EndMessage", "[{mapName}] Red Dragon invasion has ended.", "[{mapName}] Đợt Rồng Đỏ xâm lăng đã kết thúc.")),
        ForType<WhiteWizardInvasionPlugIn>(
            Replace("StartMessage", "[{mapName}] White Wizard corps invasion!", "[{mapName}] Quân đoàn Phù Thủy Trắng xâm lăng!"),
            Replace("EndMessage", "[{mapName}] White Wizard corps invasion has ended.", "[{mapName}] Đợt Quân đoàn Phù Thủy Trắng xâm lăng đã kết thúc.")),
        ForType<RabbitInvasionPlugIn>(
            Replace("StartMessage", "[{mapName}] Lunar Rabbit invasion!", "[{mapName}] Thỏ Ngọc xâm lăng!"),
            Replace("EndMessage", "[{mapName}] Lunar Rabbit invasion has ended.", "[{mapName}] Đợt Thỏ Ngọc xâm lăng đã kết thúc.")),
        ForType<SnowmanInvasionPlugIn>(
            Replace("StartMessage", "[{mapName}] Snowman invasion!", "[{mapName}] Người Tuyết xâm lăng!"),
            Replace("EndMessage", "[{mapName}] Snowman invasion has ended.", "[{mapName}] Đợt Người Tuyết xâm lăng đã kết thúc.")),
        ForType<FindTheGmInvasionPlugIn>(
            Replace("StartMessage", "[{mapName}] Find the GM has started! Talk to the hidden GameMaster first to win!", "[{mapName}] Truy tìm GM đã bắt đầu! Hãy tìm và nói chuyện với GameMaster trước để chiến thắng!"),
            Replace("EndMessage", "[{mapName}] Find the GM has ended.", "[{mapName}] Truy tìm GM đã kết thúc.")),
        ForType<ClearInventoryChatCommandPlugIn>(
            Replace("ConfirmationMessage", "Confirmation: run again within 10 seconds to confirm inventory clearing", "Xác nhận: hãy nhập lại lệnh trong vòng 10 giây để xóa hành trang"),
            Replace("NotEnoughMoneyMessage", "Not enough money to run command", "Không đủ zen để dùng lệnh này"),
            Replace("InventoryClearedMessage", "Inventory cleared", "Đã xóa sạch hành trang")),
        ForType<NpcChatCommandPlugIn>(
            Replace("InsufficientVipLevelMessage", "Insufficient VIP level to use this command", "Cấp VIP không đủ để dùng lệnh này")),
        ForType<OpenWarehouseChatCommandPlugIn>(
            Replace("InsufficientVipLevelMessage", "Insufficient VIP level to use this command", "Cấp VIP không đủ để dùng lệnh này")),
        ForType<QuestMonsterKillCountPlugIn>(
            Replace("Message", "[{0}] Defeat {1} - {2}/{3}", "[{0}] Tiêu diệt {1} - {2}/{3}")),
        new(
            typeof(ServerAnnouncementsPlugIn).GUID,
            [],
            UpgradeServerAnnouncements),
    ];

    private static readonly Dictionary<Guid, TargetRule> RulesByTypeId = Rules.ToDictionary(r => r.TypeId);

    /// <inheritdoc />
    public override string Name => PlugInResources.LocalizeEventNoticesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.LocalizeEventNoticesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var plugInConfiguration in gameConfiguration.PlugInConfigurations)
        {
            if (string.IsNullOrWhiteSpace(plugInConfiguration.CustomConfiguration)
                || !RulesByTypeId.TryGetValue(plugInConfiguration.TypeId, out var rule))
            {
                continue;
            }

            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(plugInConfiguration.CustomConfiguration);
            }
            catch (JsonException)
            {
                continue;
            }

            if (parsed is not JsonObject root)
            {
                continue;
            }

            var changed = false;
            foreach (var prop in rule.Properties)
            {
                if (TryUpgradeProperty(root, prop.PropertyName, prop.Sources, prop.BilingualValue))
                {
                    changed = true;
                }
            }

            if (rule.CustomUpgrade is not null && rule.CustomUpgrade(root))
            {
                changed = true;
            }

            if (changed)
            {
                plugInConfiguration.CustomConfiguration = root.ToJsonString();
            }
        }

        return ValueTask.CompletedTask;
    }

    private static TargetRule ForType<TPlugIn>(params PropertyReplacement[] properties) =>
        new(typeof(TPlugIn).GUID, properties, null);

    private static PropertyReplacement Replace(string propertyName, string english, string vietnamese) =>
        new(propertyName, [english], LocalizedString.WithVietnamese(english, vietnamese).Value!);

    private static PropertyReplacement Replace(string propertyName, IReadOnlyList<string> sources, string english, string vietnamese) =>
        new(propertyName, sources, LocalizedString.WithVietnamese(english, vietnamese).Value!);

    private static bool UpgradeServerAnnouncements(JsonObject root)
    {
        var messagesNode = root["Messages"];
        JsonArray? array = messagesNode switch
        {
            JsonArray arr => arr,
            JsonObject wrapper when wrapper["$values"] is JsonArray wrapped => wrapped,
            _ => null,
        };

        if (array is null)
        {
            return false;
        }

        const string English = "Our team will never ask you for your password.";
        const string Vietnamese = "Đội ngũ quản trị sẽ không bao giờ hỏi mật khẩu của bạn.";
        var bilingual = LocalizedString.WithVietnamese(English, Vietnamese).Value!;
        var changed = false;

        foreach (var element in array)
        {
            if (element is JsonObject messageObj
                && TryUpgradeProperty(messageObj, "Text", [English, Vietnamese], bilingual))
            {
                changed = true;
            }
        }

        return changed;
    }

    private static bool TryUpgradeProperty(
        JsonObject container,
        string propertyName,
        IReadOnlyList<string> expectedUntouched,
        string bilingualValue)
    {
        if (!container.TryGetPropertyValue(propertyName, out var node) || node is null)
        {
            return false;
        }

        if (node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var raw))
        {
            if (!ContainsExact(expectedUntouched, raw))
            {
                return false;
            }

            container[propertyName] = JsonValue.Create(bilingualValue);
            return true;
        }

        // Legacy serializers wrote LocalizedString as {"Value": "..."}.
        if (node is JsonObject obj)
        {
            var valueKey = obj.ContainsKey("Value") ? "Value" : obj.ContainsKey("value") ? "value" : null;
            if (valueKey is not null
                && obj[valueKey] is JsonValue innerValue
                && innerValue.TryGetValue<string>(out var innerRaw)
                && ContainsExact(expectedUntouched, innerRaw))
            {
                obj[valueKey] = JsonValue.Create(bilingualValue);
                return true;
            }
        }

        return false;
    }

    private static bool ContainsExact(IReadOnlyList<string> candidates, string value)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (string.Equals(candidates[i], value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record PropertyReplacement(string PropertyName, IReadOnlyList<string> Sources, string BilingualValue);

    private sealed record TargetRule(Guid TypeId, IReadOnlyList<PropertyReplacement> Properties, Func<JsonObject, bool>? CustomUpgrade);
}
