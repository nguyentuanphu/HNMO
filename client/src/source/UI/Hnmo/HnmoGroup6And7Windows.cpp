#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"

#include "Core/Utilities/BugReportContextCollector.h"
#include "Data/GameConfig/GameConfig.h"
#include "Network/Server/WSclient.h"
#include "Render/Textures/ZzzOpenglUtil.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <array>
#include <cstdio>
#include <random>
#include <string_view>
#include <utility>

namespace mu::ui::hnmo
{
namespace
{
std::string TruncateUtf8(std::string_view text, std::size_t maxBytes)
{
    if (text.size() <= maxBytes)
        return std::string(text);

    std::size_t end = maxBytes;
    while (end > 0 && (static_cast<unsigned char>(text[end]) & 0xC0u) == 0x80u)
        --end;

    if (end < maxBytes)
    {
        const unsigned char lead = static_cast<unsigned char>(text[end]);
        std::size_t expectedLen = 1;
        if ((lead & 0xE0u) == 0xC0u)
            expectedLen = 2;
        else if ((lead & 0xF0u) == 0xE0u)
            expectedLen = 3;
        else if ((lead & 0xF8u) == 0xF0u)
            expectedLen = 4;

        if (end + expectedLen > maxBytes)
            return std::string(text.substr(0, end));
    }

    return std::string(text.substr(0, end));
}

std::string FormatOfferTitle(std::string_view localizedName, int days, bool vi)
{
    const std::string suffix = " (" + std::to_string(days) + (vi ? " ngày)" : " days)");
    constexpr std::size_t kMaxTitleBytes = 95;
    if (localizedName.size() + suffix.size() <= kMaxTitleBytes)
        return std::string(localizedName) + suffix;

    constexpr std::string_view kEllipsis = "...";
    if (kMaxTitleBytes <= suffix.size() + kEllipsis.size())
        return TruncateUtf8(localizedName, kMaxTitleBytes);

    const std::size_t maxNameBytes = kMaxTitleBytes - suffix.size() - kEllipsis.size();
    return TruncateUtf8(localizedName, maxNameBytes) + std::string(kEllipsis) + suffix;
}
std::string GenerateUuidV4()
{
    static thread_local std::mt19937_64 rng(std::random_device{}());
    std::uniform_int_distribution<std::uint64_t> dist;
    const std::uint64_t hi = (dist(rng) & ~0x000000000000F000ULL) | 0x0000000000004000ULL;
    const std::uint64_t lo = (dist(rng) & 0x3FFFFFFFFFFFFFFFULL) | 0x8000000000000000ULL;
    char buf[40]{};
    std::snprintf(buf, sizeof(buf), "%08x-%04x-%04x-%04x-%012llx",
                  static_cast<unsigned>((hi >> 32) & 0xFFFFFFFFU),
                  static_cast<unsigned>((hi >> 16) & 0xFFFFU),
                  static_cast<unsigned>(hi & 0xFFFFU),
                  static_cast<unsigned>((lo >> 48) & 0xFFFFU),
                  static_cast<unsigned long long>(lo & 0x0000FFFFFFFFFFFFULL));
    return std::string(buf);
}

std::string FormatUtcSummary(const std::string& iso)
{
    if (iso.size() >= 16)
    {
        std::string out = iso.substr(0, 16);
        std::replace(out.begin(), out.end(), 'T', ' ');
        return out + " UTC";
    }
    return iso;
}

Rml::String LocalizeVipStatus(const std::string& status, const std::string& rule, bool vi)
{
    if (status == "Applied")
        return vi ? "Đã kích hoạt VIP." : "VIP membership activated.";
    if (status == "Pending")
        return vi ? "Giao dịch đang chờ xác nhận — bấm Hoàn tất để tiếp tục."
                  : "Payment pending confirmation — click Retry Pending to finish.";
    if (status == "PriceChanged")
        return vi ? "Giá gói VIP đã thay đổi — vui lòng xem lại và xác nhận."
                  : "Offer updated — review the price and confirm again.";
    if (status == "Conflict")
        return vi ? "Có giao dịch VIP khác đang chờ xử lý."
                  : "Another VIP purchase is currently pending.";
    if (status == "DailyApplied")
        return vi ? "Đã nhận thưởng xu VIP hằng ngày."
                  : "Daily VIP coins claimed!";
    if (status == "AlreadyClaimed")
        return vi ? "Bạn đã nhận thưởng VIP hôm nay rồi."
                  : "Daily VIP reward was already claimed today.";
    if (status == "DailyPending")
        return vi ? "Thưởng xu VIP hằng ngày đang chờ xác nhận."
                  : "Daily VIP reward is awaiting confirmation.";
    if (status == "DailyUnavailable")
        return vi ? "Thưởng xu VIP hằng ngày hiện không khả dụng."
                  : "Daily VIP reward is currently unavailable.";
    if (status == "BalanceFull")
        return vi ? "Số dư xu đã đầy — hãy dùng bớt xu trước khi nhận."
                  : "Your coin balance is full — spend some coins first.";
    if (status == "Online")
        return vi ? "Tài khoản đang trực tuyến — vui lòng thử lại sau."
                  : "Account is busy — please try again shortly.";
    if (status == "Refused")
    {
        if (rule == "InsufficientCoins")
            return vi ? "Không đủ xu để mua gói VIP này." : "Insufficient coins for this VIP offer.";
        if (rule == "DifferentActiveLevel")
            return vi ? "Cấp VIP hiện tại khác gói đã chọn."
                      : "Your active VIP is at a different tier than the selected offer.";
        if (rule == "Disabled")
            return vi ? "Tính năng VIP hiện đang tạm tắt." : "VIP shop is currently disabled.";
        if (rule == "UnknownLevel" || rule == "UnknownDuration")
            return vi ? "Gói VIP không khả dụng." : "Selected VIP offer is no longer available.";
        if (rule == "Invalid")
            return vi ? "Yêu cầu VIP không hợp lệ." : "Invalid VIP request.";
        return vi ? "Yêu cầu bị từ chối." : "VIP purchase was refused.";
    }
    if (!status.empty())
        return vi ? "Trạng thái VIP không xác định." : "Unknown VIP status.";
    return {};
}

bool SameOffer(const VipPendingData& pending, const VipOfferData& offer)
{
    return pending.levelId == offer.levelId && pending.days == offer.days && pending.offerToken == offer.offerToken;
}
} // namespace
CHnmoSeasonPlanWindow& CHnmoSeasonPlanWindow::Instance()
{
    static CHnmoSeasonPlanWindow s_instance;
    return s_instance;
}

void CHnmoSeasonPlanWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoSeasonPlanRequest();
}

void CHnmoSeasonPlanWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoSeasonPlanWindow::BindModel(Rml::DataModelConstructor& c, SeasonPlanRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<SeasonPlanRowItem>();
    rowStruct.RegisterMember("title", &SeasonPlanRowItem::title);
    rowStruct.RegisterMember("state", &SeasonPlanRowItem::state);
    rowStruct.RegisterMember("summary", &SeasonPlanRowItem::summary);
    rowStruct.RegisterMember("needs", &SeasonPlanRowItem::needs);
    rowStruct.RegisterMember("open", &SeasonPlanRowItem::open);
    c.RegisterArray<std::vector<SeasonPlanRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("sp_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoSeasonPlanRequest();
    });
    c.BindEventCallback("sp_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoSeasonPlanWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &SeasonPlanRmlModel::title, "title", Tx("Season Plan", "Lộ trình mùa giải"));
    SyncField(b, &SeasonPlanRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &SeasonPlanRmlModel::emptyLabel, "empty_label", Tx("No season milestones.", "Chưa có mốc mùa giải."));
    SyncField(b, &SeasonPlanRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &SeasonPlanRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoSeasonPlanWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool on = JsonBool(j, "enabled");
    std::vector<SeasonPlanRowItem> rows;
    for (const auto& stage : on ? JsonList(j, "stages") : nlohmann::json::array())
    {
        std::string needs;
        const auto need = [&needs](const std::string& text) { needs += (needs.empty() ? "" : ", ") + text; };
        if (const auto at = JsonLong(stage, "unlockAt"); at > 0)
            need(Fill(Tx("from %s (your time)", "từ %s (giờ của bạn)"), {LocalTimeOf(at)}));
        if (const std::string boss = JsonStr(stage, "requiredBossId"); !boss.empty())
            need("Boss " + boss + ": " + std::to_string(JsonInt(stage, "currentBossKills")) + "/"
                 + std::to_string((std::max)(1, JsonInt(stage, "requiredBossKills"))));
        const int level = JsonInt(stage, "requiredPlayerLevel");
        const int players = JsonInt(stage, "requiredPlayersCount");
        if (level > 0 && players > 0)
            need(Fill(Tx("players of level %s: %s/%s", "người chơi cấp %s: %s/%s"),
                      {std::to_string(level), std::to_string(JsonInt(stage, "currentPlayers")), std::to_string(players)}));
        const bool open = JsonBool(stage, "unlocked");
        rows.push_back({JsonBoth(stage, "name"), open ? Tx("Open", "Đã mở") : Tx("Locked", "Khóa"),
                        JsonBoth(stage, "description"), needs, open});
    }
    SyncField(b, &SeasonPlanRmlModel::emptyLabel, "empty_label",
              on ? Tx("No season milestones.", "Chưa có mốc mùa giải.")
                 : Tx("The season plan is turned off.", "Lộ trình mùa giải hiện đang tắt."));
    SyncField(b, &SeasonPlanRmlModel::loading, "loading", false);
    SyncField(b, &SeasonPlanRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &SeasonPlanRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoMountChainWindow& CHnmoMountChainWindow::Instance()
{
    static CHnmoMountChainWindow s_instance;
    return s_instance;
}

void CHnmoMountChainWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    Refresh();
}

void CHnmoMountChainWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMountChainWindow::Send(const IdCommand& command)
{
    // One command at a time: what the rows say about the bag is old until its answer comes.
    SyncField(m_View.Binder(), &MountChainRmlModel::ready, "ready", false);
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(command);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMountChainCommand(command.action, Utf8ToU16(command.id).c_str());
}

void CHnmoMountChainWindow::Refresh()
{
    Send({Request});
}

void CHnmoMountChainWindow::BindModel(Rml::DataModelConstructor& c, MountChainRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MountChainRowItem>();
    rowStruct.RegisterMember("id", &MountChainRowItem::id);
    rowStruct.RegisterMember("name", &MountChainRowItem::name);
    rowStruct.RegisterMember("state", &MountChainRowItem::state);
    rowStruct.RegisterMember("cost", &MountChainRowItem::cost);
    rowStruct.RegisterMember("bonus", &MountChainRowItem::bonus);
    rowStruct.RegisterMember("can_craft", &MountChainRowItem::canCraft);
    rowStruct.RegisterMember("can_activate", &MountChainRowItem::canActivate);
    rowStruct.RegisterMember("can_salvage", &MountChainRowItem::canSalvage);
    c.RegisterArray<std::vector<MountChainRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("ready", &model.ready);
    c.Bind("is_off", &model.isOff);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("shards_text", &model.shardsText);
    c.Bind("help_text", &model.helpText);
    c.Bind("craft_label", &model.craftLabel);
    c.Bind("activate_label", &model.activateLabel);
    c.Bind("salvage_label", &model.salvageLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("mc_act", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() == 2)
            Act(args[0].Get<int>(0), args[1].Get<Rml::String>());
    });
    c.BindEventCallback("mc_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("mc_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMountChainWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MountChainRmlModel::title, "title", Tx("Mount chain", "Bộ sưu tập thú cưỡi"));
    SyncField(b, &MountChainRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MountChainRmlModel::offLabel, "off_label", Tx("The mount chain is off on this server.", "Bộ sưu tập thú cưỡi đang tắt trên server này."));
    SyncField(b, &MountChainRmlModel::helpText, "help_text", Tx("Golden Bosses and spare mounts give shards. Forging takes shards, Zen and the mount of the tier before from your bag.", "Boss Hoàng Kim và thú dư cho mảnh. Chế tạo cần mảnh, Zen và thú của bậc trước trong túi."));
    SyncField(b, &MountChainRmlModel::craftLabel, "craft_label", Tx("Forge", "Chế tạo"));
    SyncField(b, &MountChainRmlModel::activateLabel, "activate_label", Tx("Activate", "Kích hoạt"));
    SyncField(b, &MountChainRmlModel::salvageLabel, "salvage_label", Tx("Salvage", "Tách mảnh"));
    SyncField(b, &MountChainRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &MountChainRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

void CHnmoMountChainWindow::Act(int action, const std::string& id)
{
    const auto& model = m_View.GetModel();
    const auto row = std::find_if(model.rows.begin(), model.rows.end(), [&id](const MountChainRowItem& item) { return item.id == id; });
    if (!model.ready || row == model.rows.end())
        return;
    if ((action == Craft && row->canCraft) || (action == Activate && row->canActivate) || (action == Salvage && row->canSalvage))
        Send({static_cast<std::uint8_t>(action), id});
}

bool CHnmoMountChainWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    MoneyAnswer read;
    const bool enabled = read.Flag(j, "enabled");
    std::vector<MountChainRowItem> rows;
    std::string shards;
    if (enabled)
    {
        shards = Fill(Tx("Mount shards: %s", "Mảnh thú cưỡi: %s"), {Grouped(read.Number(j, "shards"))});
        const std::string active = JsonStr(j, "activeTierId"); // empty: none
        const auto& tiers = read.List(j, "tiers");
        for (const auto& tier : tiers)
        {
            MountChainRowItem row;
            row.id = read.Text(tier, "id");
            row.name = read.Both(tier, "name");
            const bool unlocked = read.Flag(tier, "unlocked");
            const bool isActive = row.id == active;
            row.state = isActive ? Tx("in use", "đang dùng") : unlocked ? Tx("unlocked", "đã mở") : Tx("locked", "chưa mở");
            row.cost = Fill(Tx("Cost: %s shards", "Cần: %s mảnh"), {Grouped(read.Number(tier, "shardsRequired"))});
            const std::string previousId = JsonStr(tier, "previousTierId"); // empty for the first tier
            if (const auto count = read.Number(tier, "previousMountsRequired"); count > 0 && !previousId.empty())
            {
                const auto previous = std::find_if(tiers.begin(), tiers.end(), [&](const auto& other) { return JsonStr(other, "id") == previousId; });
                if (previous == tiers.end())
                    read.Refuse();
                else
                    row.cost += ", " + std::to_string(count) + "x " + read.Both(*previous, "name");
            }
            const std::int64_t inBag = read.Number(tier, "bagDuplicates");
            row.cost += ", " + Grouped(read.Number(tier, "zenCost")) + " Zen. " + Tx("In your bag: ", "Trong túi: ") + Grouped(inBag);
            row.bonus = Fill(Tx("+%s PvE defence, +%s% EXP, +%s% Zen, salvage: %s shards",
                                "+%s thủ PvE, +%s% EXP, +%s% Zen rơi, tách được %s mảnh"),
                             {ShortNumber(read.Percent(tier, "pveDefenseBonus")), ShortNumber(read.Percent(tier, "bonusExpPercent")),
                              ShortNumber(read.Percent(tier, "bonusZenPercent")), Grouped(read.Number(tier, "shardsOnSalvage"))});
            row.canCraft = read.Flag(tier, "canCraft");
            row.canActivate = unlocked && !isActive;
            row.canSalvage = inBag > 0;
            rows.push_back(std::move(row));
        }
    }

    const bool readable = read.Readable();
    if (!readable)
        rows.clear();
    SyncField(b, &MountChainRmlModel::loading, "loading", false);
    SyncField(b, &MountChainRmlModel::ready, "ready", readable && enabled);
    SyncField(b, &MountChainRmlModel::isOff, "is_off", readable && !enabled);
    SyncField(b, &MountChainRmlModel::shardsText, "shards_text", Rml::String(readable ? shards : ""));
    SyncField(b, &MountChainRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &MountChainRmlModel::statusText, "status_text", readable ? NoticeText(j) : UnreadableAnswer());
    return true;
}

CHnmoVipWindow& CHnmoVipWindow::Instance()
{
    static CHnmoVipWindow s_instance;
    return s_instance;
}

void CHnmoVipWindow::SetRequestSenderForTesting(VipRequestSender sender)
{
    m_RequestSenderForTesting = std::move(sender);
}

void CHnmoVipWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    SyncInteractiveState();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    RequestState();
}

void CHnmoVipWindow::Close()
{
    m_Open = false;
    m_Busy = false;
    m_WaitingRequestIds.clear();
    m_RequestStartedAt = {};
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoVipWindow::Toggle()
{
    if (m_Open)
    {
        Close();
    }
    else
    {
        Open();
    }
}

void CHnmoVipWindow::ResetSession()
{
    m_Busy = false;
    m_WaitingRequestIds.clear();
    m_RequestStartedAt = {};
    m_AccountKey.clear();
    m_Offers.clear();
    m_SelectedOffer = -1;
    m_ActiveOp = {};
    m_ServerPending = {};
    m_HasActive = false;
    m_HasPending = false;
    m_DailyAvailable = false;
    m_DailyClaimed = false;
    m_Enabled = true;

    {
        auto& b = m_View.Binder();
        SyncField(b, &VipRmlModel::loading, "loading", true);
        SyncField(b, &VipRmlModel::hasStatus, "has_status", false);
        SyncField(b, &VipRmlModel::statusText, "status_text", Rml::String());
        SyncField(b, &VipRmlModel::tiers, "tiers", std::vector<VipTierItem>{});
        SyncInteractiveState();
    }
    if (m_Open)
        Close();
}

bool CHnmoVipWindow::SendVipAction(const std::string& action, const std::string& operationId, int levelId, int days,
                                   const std::string& offerToken)
{
    if (!m_RequestSenderForTesting && (SocketClient == nullptr || SocketClient->ToGameServer() == nullptr))
    {
        auto& b = m_View.Binder();
        SyncField(b, &VipRmlModel::loading, "loading", false);
        SyncField(b, &VipRmlModel::hasStatus, "has_status", true);
        SyncField(b, &VipRmlModel::statusText, "status_text",
                  Tx("Not connected to game server.", "Chưa kết nối với server game."));
        return false;
    }

    nlohmann::json req{{"action", action}};
    if (!operationId.empty())
        req["operationId"] = operationId;
    if (action == "purchase")
    {
        req["levelId"] = levelId;
        req["days"] = days;
        req["offerToken"] = offerToken;
    }

    const std::string utf8 = req.dump();
    if (utf8.size() > 247)
    {
        auto& b = m_View.Binder();
        SyncField(b, &VipRmlModel::hasStatus, "has_status", true);
        SyncField(b, &VipRmlModel::statusText, "status_text",
                  Tx("VIP request exceeds size limit.", "Yêu cầu VIP vượt quá giới hạn."));
        return false;
    }

    do
    {
        ++m_NextRequestId;
    }
    while (m_NextRequestId == 0 || m_WaitingRequestIds.contains(m_NextRequestId));

    const std::uint32_t requestId = m_NextRequestId;
    if (m_WaitingRequestIds.size() >= 32)
        m_WaitingRequestIds.erase(m_WaitingRequestIds.begin());
    m_WaitingRequestIds.insert(requestId);
    m_Busy = true;
    m_RequestStartedAt = std::chrono::steady_clock::now();
    SyncInteractiveState();

    const std::u16string u16 = Utf8ToU16(utf8);
    if (m_RequestSenderForTesting)
        m_RequestSenderForTesting(requestId, u16.c_str());
    else
        SocketClient->ToGameServer()->SendHnmoVipRequest(requestId, u16.c_str());
    return true;
}

void CHnmoVipWindow::RequestState()
{
    const std::string& opId = !m_ServerPending.operationId.empty() ? m_ServerPending.operationId : m_ActiveOp.operationId;
    SendVipAction("state", opId);
}

void CHnmoVipWindow::RequestDaily()
{
    if (m_Busy || !m_Enabled || !m_DailyAvailable)
        return;
    SendVipAction("daily");
}

void CHnmoVipWindow::SelectOffer(int index)
{
    if (index < 0 || index >= static_cast<int>(m_Offers.size()))
        return;
    m_SelectedOffer = index;
    auto& b = m_View.Binder();
    std::vector<VipTierItem> tiers = b.GetModel().tiers;
    for (std::size_t i = 0; i < tiers.size(); ++i)
        tiers[i].selected = (static_cast<int>(i) == m_SelectedOffer);
    SyncField(b, &VipRmlModel::tiers, "tiers", std::move(tiers));
    SyncInteractiveState();
}

void CHnmoVipWindow::RequestPurchase()
{
    if (m_Busy || !m_Enabled || m_HasPending)
        return;
    if (m_SelectedOffer < 0 || m_SelectedOffer >= static_cast<int>(m_Offers.size()))
        return;

    const VipOfferData& offer = m_Offers[static_cast<std::size_t>(m_SelectedOffer)];
    if (!SameOffer(m_ActiveOp, offer) || m_ActiveOp.operationId.empty())
    {
        m_ActiveOp.operationId = GenerateUuidV4();
        m_ActiveOp.levelId = offer.levelId;
        m_ActiveOp.days = offer.days;
        m_ActiveOp.offerToken = offer.offerToken;
    }

    SendVipAction("purchase", m_ActiveOp.operationId, offer.levelId, offer.days, offer.offerToken);
}

void CHnmoVipWindow::RetryPendingPurchase()
{
    if (m_Busy || !m_Enabled || !m_HasPending || m_ServerPending.operationId.empty())
        return;
    SendVipAction("purchase", m_ServerPending.operationId, m_ServerPending.levelId, m_ServerPending.days,
                  m_ServerPending.offerToken);
}

void CHnmoVipWindow::SyncInteractiveState()
{
    auto& b = m_View.Binder();
    SyncField(b, &VipRmlModel::busy, "busy", m_Busy);
    SyncField(b, &VipRmlModel::enabled, "enabled", m_Enabled);
    SyncField(b, &VipRmlModel::hasActive, "has_active", m_HasActive);
    SyncField(b, &VipRmlModel::hasPending, "has_pending", m_HasPending);
    SyncField(b, &VipRmlModel::dailyAvailable, "daily_available", m_DailyAvailable);
    SyncField(b, &VipRmlModel::offersEmpty, "offers_empty", m_Offers.empty());
    const bool validOffer = m_SelectedOffer >= 0 && m_SelectedOffer < static_cast<int>(m_Offers.size());
    SyncField(b, &VipRmlModel::canBuy, "can_buy", m_Enabled && !m_Busy && !m_HasPending && validOffer);
}

void CHnmoVipWindow::BindModel(Rml::DataModelConstructor& c, VipRmlModel& model)
{
    auto tierStruct = c.RegisterStruct<VipTierItem>();
    tierStruct.RegisterMember("index", &VipTierItem::index);
    tierStruct.RegisterMember("level_id", &VipTierItem::levelId);
    tierStruct.RegisterMember("days", &VipTierItem::days);
    tierStruct.RegisterMember("price", &VipTierItem::price);
    tierStruct.RegisterMember("coin_type", &VipTierItem::coinType);
    tierStruct.RegisterMember("name", &VipTierItem::name);
    tierStruct.RegisterMember("perks", &VipTierItem::perks);
    tierStruct.RegisterMember("price_text", &VipTierItem::priceText);
    tierStruct.RegisterMember("selected", &VipTierItem::selected);
    c.RegisterArray<std::vector<VipTierItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("busy", &model.busy);
    c.Bind("enabled", &model.enabled);
    c.Bind("has_active", &model.hasActive);
    c.Bind("has_legacy", &model.hasLegacy);
    c.Bind("has_pending", &model.hasPending);
    c.Bind("has_status", &model.hasStatus);
    c.Bind("show_daily", &model.showDaily);
    c.Bind("daily_available", &model.dailyAvailable);
    c.Bind("offers_empty", &model.offersEmpty);
    c.Bind("can_buy", &model.canBuy);

    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("disabled_text", &model.disabledText);
    c.Bind("active_head", &model.activeHead);
    c.Bind("active_name", &model.activeName);
    c.Bind("active_perks", &model.activePerks);
    c.Bind("active_until", &model.activeUntil);
    c.Bind("legacy_text", &model.legacyText);
    c.Bind("pending_text", &model.pendingText);
    c.Bind("retry_label", &model.retryLabel);
    c.Bind("offers_head", &model.offersHead);
    c.Bind("empty_offers_label", &model.emptyOffersLabel);
    c.Bind("daily_head", &model.dailyHead);
    c.Bind("daily_text", &model.dailyText);
    c.Bind("daily_label", &model.dailyLabel);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("hotkey_hint", &model.hotkeyHint);
    c.Bind("tiers", &model.tiers);

    c.BindEventCallback("vp_select", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() == 1)
            SelectOffer(args[0].Get<int>(-1));
    });
    c.BindEventCallback("vp_buy", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        RequestPurchase();
    });
    c.BindEventCallback("vp_retry", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        RetryPendingPurchase();
    });
    c.BindEventCallback("vp_daily", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        RequestDaily();
    });
    c.BindEventCallback("vp_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        RequestState();
    });
    c.BindEventCallback("vp_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoVipWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &VipRmlModel::title, "title", Rml::String("VIP"));
    SyncField(b, &VipRmlModel::loadingLabel, "loading_label", Tx("Loading VIP status...", "Đang tải thông tin VIP..."));
    SyncField(b, &VipRmlModel::disabledText, "disabled_text",
              Tx("VIP system is currently disabled.", "Hệ thống VIP hiện đang tắt."));
    SyncField(b, &VipRmlModel::activeHead, "active_head", Tx("Active Membership", "Gói VIP đang hoạt động"));
    SyncField(b, &VipRmlModel::retryLabel, "retry_label", Tx("Retry Pending", "Hoàn tất giao dịch"));
    SyncField(b, &VipRmlModel::offersHead, "offers_head", Tx("Available VIP Packages", "Các gói VIP khả dụng"));
    SyncField(b, &VipRmlModel::emptyOffersLabel, "empty_offers_label",
              Tx("No VIP packages configured.", "Chưa có gói VIP nào."));
    SyncField(b, &VipRmlModel::dailyHead, "daily_head", Tx("Daily VIP Coins", "Xu VIP hằng ngày"));
    SyncField(b, &VipRmlModel::dailyLabel, "daily_label", Tx("Claim Daily", "Nhận thưởng ngày"));
    SyncField(b, &VipRmlModel::buyLabel, "buy_label", Tx("Purchase VIP", "Mua gói VIP"));
    SyncField(b, &VipRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &VipRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
    SyncField(b, &VipRmlModel::hotkeyHint, "hotkey_hint", Tx("Hotkey: Alt+U", "Phím tắt: Alt+U"));
}

void CHnmoVipWindow::Tick(std::optional<std::chrono::steady_clock::time_point> nowOverride)
{
    if (!m_Busy || m_WaitingRequestIds.empty() || m_RequestStartedAt == std::chrono::steady_clock::time_point{})
        return;

    const auto now = nowOverride.value_or(std::chrono::steady_clock::now());
    if (now < m_RequestStartedAt || (now - m_RequestStartedAt) < kRequestTimeout)
        return;

    m_Busy = false;
    m_WaitingRequestIds.clear();
    m_RequestStartedAt = {};
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &VipRmlModel::loading, "loading", false);
    SyncField(b, &VipRmlModel::hasStatus, "has_status", true);
    SyncField(b, &VipRmlModel::statusText, "status_text",
              Tx("VIP request timed out. Please try again.", "Hết thời gian chờ phản hồi VIP. Vui lòng thử lại."));
    SyncInteractiveState();
}

bool CHnmoVipWindow::ParseVipStatePacket(const std::uint8_t* data, std::size_t size, std::uint32_t& outRequestId,
                                         std::string& outJsonText)
{
    outRequestId = 0;
    outJsonText.clear();
    if (data == nullptr || size < 10 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x26)
        return false;

    outRequestId = static_cast<std::uint32_t>(data[5])
                 | (static_cast<std::uint32_t>(data[6]) << 8)
                 | (static_cast<std::uint32_t>(data[7]) << 16)
                 | (static_cast<std::uint32_t>(data[8]) << 24);
    if (outRequestId == 0)
        return false;

    const char* begin = reinterpret_cast<const char*>(data + 9);
    std::size_t len = size - 9;
    while (len > 0 && begin[len - 1] == '\0')
        --len;
    if (len == 0)
        return false;

    outJsonText.assign(begin, len);
    return true;
}

bool CHnmoVipWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    std::uint32_t requestId = 0;
    std::string jsonText;
    if (!ParseVipStatePacket(data, size, requestId, jsonText))
        return false;

    // Ignore replies whose requestId is not an in-flight request of the active session.
    if (m_WaitingRequestIds.erase(requestId) == 0)
        return true;

    const nlohmann::json j = nlohmann::json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (j.is_discarded() || !j.is_object() ||
        !j.contains("enabled") || !j["enabled"].is_boolean() ||
        !j.contains("offers") || !j["offers"].is_array() ||
        !j.contains("daily") || !j["daily"].is_object() ||
        !j.contains("accountKey") || !j["accountKey"].is_string() ||
        j["accountKey"].get<std::string>().size() > 10)
    {
        if (requestId == m_NextRequestId || m_WaitingRequestIds.empty())
        {
            m_Busy = false;
            m_RequestStartedAt = {};
        }
        SyncInteractiveState();
        return false;
    }

    m_Busy = false;
    m_RequestStartedAt = {};
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();

    m_AccountKey = j["accountKey"].get<std::string>();
    m_Enabled = j["enabled"].get<bool>();

    m_HasActive = j.contains("active") && j["active"].is_object();
    Rml::String activeName;
    Rml::String activePerks;
    Rml::String activeUntil;
    if (m_HasActive)
    {
        const auto& a = j["active"];
        activeName = JsonStr(a, vi ? "nameVi" : "nameEn", JsonStr(a, "nameEn"));
        const int expPct = JsonInt(a, "experiencePercent", 0);
        const int zenPct = JsonInt(a, "zenPercent", 0);
        const int dailyCoins = JsonInt(a, "dailyCoins", 0);
        const std::string dailyCoin = CoinName(JsonStr(a, "dailyCoinType"));
        activePerks = "EXP +" + std::to_string(expPct) + "% | Zen +" + std::to_string(zenPct)
                    + (vi ? "% | Hằng ngày: " : "% | Daily: ")
                    + std::to_string(dailyCoins) + " " + dailyCoin;
        const std::string until = FormatUtcSummary(JsonStr(a, "untilUtc"));
        activeUntil = (vi ? "Hiệu lực đến: " : "Valid until: ") + until;
    }

    bool hasLegacy = false;
    Rml::String legacyText;
    if (!m_HasActive && j.contains("legacyLevel") && j["legacyLevel"].is_number())
    {
        const int lvl = static_cast<int>(j["legacyLevel"].get<double>());
        if (lvl > 0)
        {
            hasLegacy = true;
            legacyText = (vi ? "VIP cũ: Cấp " : "Legacy VIP: Level ") + std::to_string(lvl);
        }
    }

    m_HasPending = j.contains("pending") && j["pending"].is_object();
    Rml::String pendingText;
    if (m_HasPending)
    {
        const auto& p = j["pending"];
        m_ServerPending.operationId = JsonStr(p, "operationId");
        m_ServerPending.levelId = JsonInt(p, "levelId", 0);
        m_ServerPending.days = JsonInt(p, "days", 0);
        m_ServerPending.offerToken = JsonStr(p, "offerToken");
        pendingText = vi
            ? ("Có giao dịch đang chờ (Cấp " + std::to_string(m_ServerPending.levelId) + ", "
               + std::to_string(m_ServerPending.days) + " ngày). Bấm Hoàn tất để xác nhận.")
            : ("Pending order (Level " + std::to_string(m_ServerPending.levelId) + ", "
               + std::to_string(m_ServerPending.days) + " days). Click Retry Pending to settle.");
    }
    else
    {
        m_ServerPending = {};
    }

    const std::string status = JsonStr(j, "status");
    const std::string rule = JsonStr(j, "rule");
    if (!m_HasPending && (status == "Applied" || status == "Refused" || status == "PriceChanged" || status == "Conflict"))
    {
        m_ActiveOp = {};
    }

    m_Offers.clear();
    std::vector<VipTierItem> tiers;
    int idx = 0;
    for (const auto& t : j["offers"])
    {
        if (!t.is_object())
            continue;
        VipOfferData dataItem;
        dataItem.levelId = JsonInt(t, "levelId", 0);
        dataItem.days = JsonInt(t, "days", 0);
        dataItem.price = JsonInt(t, "price", 0);
        dataItem.coinType = JsonStr(t, "coinType");
        dataItem.offerToken = JsonStr(t, "offerToken");
        dataItem.nameEn = JsonStr(t, "nameEn");
        dataItem.nameVi = JsonStr(t, "nameVi");
        dataItem.experiencePercent = JsonInt(t, "experiencePercent", 0);
        dataItem.zenPercent = JsonInt(t, "zenPercent", 0);
        dataItem.dailyCoins = JsonInt(t, "dailyCoins", 0);
        dataItem.dailyCoinType = JsonStr(t, "dailyCoinType");
        if (dataItem.levelId <= 0 || dataItem.days <= 0 || dataItem.offerToken.size() != 64)
            continue;

        VipTierItem row;
        row.index = idx++;
        row.levelId = dataItem.levelId;
        row.days = dataItem.days;
        row.price = dataItem.price;
        row.coinType = dataItem.coinType;
        const std::string localizedName = vi && !dataItem.nameVi.empty() ? dataItem.nameVi : dataItem.nameEn;
        row.name = FormatOfferTitle(localizedName, dataItem.days, vi);
        row.perks = "EXP +" + std::to_string(dataItem.experiencePercent)
                  + "% | Zen +" + std::to_string(dataItem.zenPercent)
                  + "% | +" + std::to_string(dataItem.dailyCoins) + " "
                  + CoinName(dataItem.dailyCoinType)
                  + (vi ? "/ngày" : "/day");
        row.priceText = std::to_string(dataItem.price) + " " + CoinName(dataItem.coinType);

        m_Offers.push_back(std::move(dataItem));
        tiers.push_back(std::move(row));
    }

    if (m_Offers.empty())
    {
        m_SelectedOffer = -1;
    }
    else if (m_SelectedOffer < 0 || m_SelectedOffer >= static_cast<int>(m_Offers.size()))
    {
        m_SelectedOffer = 0;
    }
    if (m_HasPending)
    {
        for (std::size_t i = 0; i < m_Offers.size(); ++i)
        {
            if (SameOffer(m_ServerPending, m_Offers[i]))
            {
                m_SelectedOffer = static_cast<int>(i);
                break;
            }
        }
    }
    for (std::size_t i = 0; i < tiers.size(); ++i)
        tiers[i].selected = (static_cast<int>(i) == m_SelectedOffer);

    const auto& daily = j["daily"];
    m_DailyAvailable = JsonBool(daily, "available", false);
    m_DailyClaimed = JsonBool(daily, "claimed", false);
    const bool showDaily = m_Enabled && (m_HasActive || m_DailyAvailable || m_DailyClaimed);
    Rml::String dailyText;
    if (m_DailyAvailable)
        dailyText = vi ? "Quà xu VIP hằng ngày đã sẵn sàng!" : "Daily VIP coins are ready to claim.";
    else if (m_DailyClaimed)
        dailyText = vi ? "Bạn đã nhận xu VIP hôm nay." : "Today's daily VIP reward is already claimed.";
    else
        dailyText = vi ? "Cần gói VIP có thưởng ngày." : "Requires an active VIP tier with daily coins.";

    const Rml::String localizedStatus = LocalizeVipStatus(status, rule, vi);

    SyncField(b, &VipRmlModel::loading, "loading", false);
    SyncField(b, &VipRmlModel::hasLegacy, "has_legacy", hasLegacy);
    SyncField(b, &VipRmlModel::activeName, "active_name", activeName);
    SyncField(b, &VipRmlModel::activePerks, "active_perks", activePerks);
    SyncField(b, &VipRmlModel::activeUntil, "active_until", activeUntil);
    SyncField(b, &VipRmlModel::legacyText, "legacy_text", legacyText);
    SyncField(b, &VipRmlModel::pendingText, "pending_text", pendingText);
    SyncField(b, &VipRmlModel::showDaily, "show_daily", showDaily);
    SyncField(b, &VipRmlModel::dailyText, "daily_text", dailyText);
    SyncField(b, &VipRmlModel::hasStatus, "has_status", !localizedStatus.empty());
    SyncField(b, &VipRmlModel::statusText, "status_text", localizedStatus);
    SyncField(b, &VipRmlModel::tiers, "tiers", std::move(tiers));
    SyncInteractiveState();
    return true;
}

namespace
{
constexpr std::size_t kShortestReport = 10;

std::string BugCategoryName(const std::string& id)
{
    if (id == "display")
        return Tx("Display", "Hiển thị");
    if (id == "skill")
        return Tx("Skill", "Kỹ năng");
    if (id == "item")
        return Tx("Item", "Vật phẩm");
    if (id == "quest")
        return Tx("Quest / event", "Nhiệm vụ / sự kiện");
    if (id == "connection")
        return Tx("Connection / lag", "Kết nối / giật lag");
    if (id == "cheating")
        return Tx("Suspected cheating", "Nghi gian lận");
    return Tx("Other", "Khác");
}

std::string BugStatusName(const nlohmann::json& report)
{
    const std::string status = JsonStr(report, "status");
    if (status == "Confirmed")
        return Tx("confirmed", "đã xác nhận");
    if (status == "Fixed")
        return Tx("fixed", "đã sửa");
    if (status == "NotABug")
        return Tx("not a bug", "không phải lỗi");
    if (status == "Duplicate")
        return Fill(Tx("same as %s", "trùng với %s"), {JsonStr(report, "duplicateOf")});
    return Tx("waiting", "đang chờ xem");
}
} // namespace

CHnmoBugReportWindow& CHnmoBugReportWindow::Instance()
{
    static CHnmoBugReportWindow s_instance;
    return s_instance;
}

void CHnmoBugReportWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    SyncField(m_View.Binder(), &BugReportRmlModel::statusText, "status_text", Rml::String());
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoBugReportCommand(0, u"");
}

void CHnmoBugReportWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoBugReportWindow::BindModel(Rml::DataModelConstructor& c, BugReportRmlModel& model)
{
    auto categoryStruct = c.RegisterStruct<BugCategoryItem>();
    categoryStruct.RegisterMember("id", &BugCategoryItem::id);
    categoryStruct.RegisterMember("name", &BugCategoryItem::name);
    categoryStruct.RegisterMember("chosen", &BugCategoryItem::chosen);
    c.RegisterArray<std::vector<BugCategoryItem>>();
    auto rowStruct = c.RegisterStruct<BugReportRowItem>();
    rowStruct.RegisterMember("title", &BugReportRowItem::title);
    rowStruct.RegisterMember("text", &BugReportRowItem::text);
    rowStruct.RegisterMember("reply", &BugReportRowItem::reply);
    c.RegisterArray<std::vector<BugReportRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("on", &model.on);
    c.Bind("can_send", &model.canSend);
    c.Bind("none_yet", &model.noneYet);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("prompt_text", &model.promptText);
    c.Bind("kind_label", &model.kindLabel);
    c.Bind("report_input", &model.reportInput);
    c.Bind("report_placeholder", &model.reportPlaceholder);
    c.Bind("left_text", &model.leftText);
    c.Bind("status_text", &model.statusText);
    c.Bind("submit_label", &model.submitLabel);
    c.Bind("mine_head", &model.mineHead);
    c.Bind("none_label", &model.noneLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("categories", &model.categories);
    c.Bind("mine", &model.mine);

    c.BindEventCallback("br_kind", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            ChooseCategory(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("br_submit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Submit(); });
    c.BindEventCallback("br_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoBugReportWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &BugReportRmlModel::title, "title", Tx("Report a bug", "Báo lỗi"));
    SyncField(b, &BugReportRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &BugReportRmlModel::promptText, "prompt_text",
              Tx("Tell the server's owner what went wrong: what you did, what you expected and what happened. The game adds "
                 "your map, window size and language; no password or login.",
                 "Báo cho chủ server điều bị lỗi: bạn đã làm gì, mong đợi gì và chuyện gì xảy ra. Game tự thêm bản đồ, cỡ cửa "
                 "sổ và ngôn ngữ; không có mật khẩu hay thông tin đăng nhập."));
    SyncField(b, &BugReportRmlModel::kindLabel, "kind_label", Tx("Kind of bug", "Loại lỗi"));
    SyncField(b, &BugReportRmlModel::reportPlaceholder, "report_placeholder",
              Tx("What happened? (at least 10 characters)", "Chuyện gì đã xảy ra? (ít nhất 10 ký tự)"));
    SyncField(b, &BugReportRmlModel::submitLabel, "submit_label", Tx("Send", "Gửi"));
    SyncField(b, &BugReportRmlModel::mineHead, "mine_head", Tx("Your reports", "Báo lỗi của bạn"));
    SyncField(b, &BugReportRmlModel::noneLabel, "none_label", Tx("None yet.", "Chưa có."));
    SyncField(b, &BugReportRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

void CHnmoBugReportWindow::ChooseCategory(const std::string& id)
{
    m_Category = id;
    std::vector<BugCategoryItem> categories = m_View.Binder().GetModel().categories;
    for (auto& category : categories)
        category.chosen = category.id == id;
    SyncField(m_View.Binder(), &BugReportRmlModel::categories, "categories", std::move(categories));
}

// The command the server reads: {category, text, info}, written in ASCII. A report about cheating carries no details.
std::string BugReportPayload(const std::string& category, const std::string& text, const std::string& info)
{
    const nlohmann::json payload{{"category", category}, {"text", text}, {"info", category == "cheating" ? "" : info}};
    return payload.dump(-1, ' ', true, nlohmann::json::error_handler_t::replace);
}

void CHnmoBugReportWindow::Submit()
{
    auto& b = m_View.Binder();
    const std::string text = b.GetModel().reportInput;
    const std::size_t length = Utf8ToU16(text).size();
    const std::size_t blanks = static_cast<std::size_t>(std::count_if(text.begin(), text.end(), [](unsigned char ch) { return ch <= ' '; }));
    if (length < blanks + kShortestReport)
    {
        SyncField(b, &BugReportRmlModel::statusText, "status_text",
                  Tx("Please describe the bug in at least 10 characters.", "Hãy mô tả lỗi ít nhất 10 ký tự."));
        return;
    }
    if (m_MaxLength > 0 && length > m_MaxLength)
    {
        SyncField(b, &BugReportRmlModel::statusText, "status_text",
                  Rml::String(Fill(Tx("The text is too long (%s of %s characters).", "Nội dung quá dài (%s / %s ký tự)."),
                                   {std::to_string(length), std::to_string(m_MaxLength)})));
        return;
    }
    if (SocketClient == nullptr || !b.GetModel().canSend)
        return;
    SyncField(b, &BugReportRmlModel::canSend, "can_send", false);
    const Core::Utilities::BugReportContextInput ctx{
        GameConfig::GetInstance().GetClientVersion().empty()
            ? std::string_view("desktop")
            : std::string_view(GameConfig::GetInstance().GetClientVersion()),
        static_cast<int>(WindowWidth),
        static_cast<int>(WindowHeight),
        GameConfig::GetInstance().GetTargetFps(),
        IsVietnamese() ? "vi" : "en",
        {},
    };
    const std::string info = Core::Utilities::CollectRedactedBugReportContext(ctx, 1024);
    const std::string safeText = Core::Utilities::RedactSensitiveDiagnostics(text);
    const std::u16string payload = Utf8ToU16(BugReportPayload(m_Category, safeText, info));
    SocketClient->ToGameServer()->SendHnmoBugReportCommand(1, payload.c_str());
}

bool CHnmoBugReportWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool on = j.contains("state") && j["state"].is_object();
    const nlohmann::json state = on ? j["state"] : nlohmann::json::object();
    SyncField(b, &BugReportRmlModel::loading, "loading", false);
    SyncField(b, &BugReportRmlModel::on, "on", on);
    if (const std::string message = JsonStr(j, "message"); !message.empty() || !on)
        SyncField(b, &BugReportRmlModel::statusText, "status_text",
                  message.empty() ? Tx("Bug reports are off on this server.", "Báo lỗi đang tắt trên server này.") : Rml::String(message));
    if (JsonBool(j, "sent"))
        SyncField(b, &BugReportRmlModel::reportInput, "report_input", Rml::String());

    const int left = JsonInt(state, "left");
    m_MaxLength = static_cast<std::size_t>((std::max)(0, JsonInt(state, "maxLength")));
    std::string leftText = left > 0
        ? Fill(Tx("You can send %s more today (Sydney time).", "Hôm nay bạn còn gửi được %s báo lỗi (giờ Sydney)."), {std::to_string(left)})
        : std::string(Tx("You sent today's reports. More tomorrow (Sydney time).",
                         "Bạn đã gửi hết lượt hôm nay. Ngày mai (giờ Sydney) gửi tiếp."));
    if (const std::string reward = JsonStr(state, "reward"); !reward.empty())
        leftText += Fill(Tx(" A confirmed bug earns %s.", " Lỗi được xác nhận được thưởng %s."), {reward});
    SyncField(b, &BugReportRmlModel::canSend, "can_send", on && left > 0);
    SyncField(b, &BugReportRmlModel::leftText, "left_text", Rml::String(leftText));

    std::vector<BugCategoryItem> categories;
    for (const auto& category : JsonList(state, "categories"))
        if (category.is_string())
            categories.push_back({category.get<std::string>(), BugCategoryName(category.get<std::string>()),
                                  category.get<std::string>() == m_Category});
    SyncField(b, &BugReportRmlModel::categories, "categories", std::move(categories));

    std::vector<BugReportRowItem> mine;
    for (const auto& report : JsonList(state, "mine"))
    {
        const std::string reply = JsonStr(report, "reply");
        std::string title = JsonStr(report, "id") + " - " + JsonStr(report, "sent") + " - "
                            + BugCategoryName(JsonStr(report, "category")) + " - " + BugStatusName(report);
        if (const int reward = JsonInt(report, "reward"); reward > 0)
            title += Fill(Tx(" (reward %s)", " (thưởng %s)"), {std::to_string(reward)});
        mine.push_back({title, JsonStr(report, "text"),
                        reply.empty() ? "" : Fill(Tx("Answer: %s", "Trả lời: %s"), {reply})});
    }
    SyncField(b, &BugReportRmlModel::noneYet, "none_yet", on && mine.empty());
    SyncField(b, &BugReportRmlModel::mine, "mine", std::move(mine));
    return true;
}

CHnmoNewsWindow& CHnmoNewsWindow::Instance()
{
    static CHnmoNewsWindow s_instance;
    return s_instance;
}

void CHnmoNewsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoNewsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoNewsWindow::BindModel(Rml::DataModelConstructor& c, NewsRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<NewsRowItem>();
    rowStruct.RegisterMember("title", &NewsRowItem::title);
    rowStruct.RegisterMember("body", &NewsRowItem::body);
    c.RegisterArray<std::vector<NewsRowItem>>();

    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);
    c.BindEventCallback("nw_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoNewsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &NewsRmlModel::title, "title", Tx("News & Notices", "Tin tức & Thông báo"));
    SyncField(b, &NewsRmlModel::emptyLabel, "empty_label", Tx("No announcements.", "Chưa có thông báo."));
    SyncField(b, &NewsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoNewsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    if (!j.contains("latest") || !j["latest"].is_object())
        return true;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const auto& post = j["latest"];
    const std::string headline = JsonBoth(post, "title");
    const std::string body = JsonBoth(post, "body");
    if (const std::string id = JsonStr(post, "id"); JsonBool(j, "fresh") || id != m_SeenId)
    {
        m_SeenId = id;
        std::string line = body;
        std::replace(line.begin(), line.end(), '\n', ' ');
        m_Notice = Tx("[News] ", "[Tin tức] ") + headline + (line.empty() ? "" : " - " + TruncateUtf8(line, 120));
    }
    std::vector<NewsRowItem> rows{{headline, body}};
    SyncField(b, &NewsRmlModel::isEmpty, "is_empty", false);
    SyncField(b, &NewsRmlModel::rows, "rows", std::move(rows));
    return true;
}

std::string CHnmoNewsWindow::TakeNotice()
{
    return std::exchange(m_Notice, {});
}

CHnmoSettingsWindow& CHnmoSettingsWindow::Instance()
{
    static CHnmoSettingsWindow s_instance;
    return s_instance;
}

void CHnmoSettingsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    SyncContent();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoSettingsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoSettingsWindow::BindModel(Rml::DataModelConstructor& c, SettingsRmlModel& model)
{
    c.Bind("title", &model.title);
    c.Bind("sound_text", &model.soundText);
    c.Bind("music_text", &model.musicText);
    c.Bind("toggle_label", &model.toggleLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("st_toggle_sound", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        auto& cfg = GameConfig::GetInstance();
        cfg.SetSoundVolume(cfg.GetSoundVolume() > 0 ? 0 : 10);
        SyncContent();
    });
    c.BindEventCallback("st_toggle_music", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        auto& cfg = GameConfig::GetInstance();
        cfg.SetMusicVolume(cfg.GetMusicVolume() > 0 ? 0 : 10);
        SyncContent();
    });
    c.BindEventCallback("st_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoSettingsWindow::SyncContent()
{
    auto& b = m_View.Binder();
    const auto& cfg = GameConfig::GetInstance();
    SyncField(b, &SettingsRmlModel::title, "title", Tx("Settings", "Cài đặt"));
    SyncField(b, &SettingsRmlModel::soundText, "sound_text",
              cfg.GetSoundVolume() > 0 ? Tx("Sound Effects: ON", "Âm thanh: BẬT") : Tx("Sound Effects: OFF", "Âm thanh: TẮT"));
    SyncField(b, &SettingsRmlModel::musicText, "music_text",
              cfg.GetMusicVolume() > 0 ? Tx("Background Music: ON", "Nhạc nền: BẬT") : Tx("Background Music: OFF", "Nhạc nền: TẮT"));
    SyncField(b, &SettingsRmlModel::toggleLabel, "toggle_label", Tx("Toggle", "Bật/Tắt"));
    SyncField(b, &SettingsRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}
} // namespace mu::ui::hnmo
