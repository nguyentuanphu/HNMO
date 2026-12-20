#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"

#include "Data/GameConfig/GameConfig.h"
#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <array>
#include <cstdio>
#include <random>
#include <string_view>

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

std::string FormatCoinName(const std::string& raw, bool vi)
{
    if (raw == "WCoinC" || raw == "WCOIN_C")
        return "WCoinC";
    if (raw == "WCoinP" || raw == "WCOIN_P")
        return "WCoinP";
    if (raw == "GoblinPoint" || raw == "GOBLIN_POINT")
        return vi ? "Điểm Goblin" : "Goblin Points";
    return raw.empty() ? "WCoinC" : raw;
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
    rowStruct.RegisterMember("summary", &SeasonPlanRowItem::summary);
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
    const bool vi = IsVietnamese();
    std::vector<SeasonPlanRowItem> rows;
    if (j.contains("milestones") && j["milestones"].is_array())
    {
        for (const auto& m : j["milestones"])
            rows.push_back({JsonStr(m, vi ? "titleVi" : "titleEn", JsonStr(m, "titleEn")), JsonStr(m, "summary")});
    }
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
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMountChainCommand(0, u"");
}

void CHnmoMountChainWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMountChainWindow::BindModel(Rml::DataModelConstructor& c, MountChainRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MountChainRowItem>();
    rowStruct.RegisterMember("name", &MountChainRowItem::name);
    rowStruct.RegisterMember("state", &MountChainRowItem::state);
    c.RegisterArray<std::vector<MountChainRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("mc_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMountChainCommand(1, u"");
    });
    c.BindEventCallback("mc_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMountChainWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MountChainRmlModel::title, "title", Tx("Mount Chain", "Chuỗi thú cưỡi"));
    SyncField(b, &MountChainRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MountChainRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &MountChainRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoMountChainWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<MountChainRowItem> rows;
    if (j.contains("mounts") && j["mounts"].is_array())
    {
        for (const auto& m : j["mounts"])
            rows.push_back({JsonStr(m, "name"), JsonBool(m, "owned", false) ? Tx("Owned", "Đã sở hữu") : Tx("Locked", "Chưa mở")});
    }
    SyncField(b, &MountChainRmlModel::loading, "loading", false);
    SyncField(b, &MountChainRmlModel::statusText, "status_text", JsonStr(j, "statusText"));
    SyncField(b, &MountChainRmlModel::rows, "rows", std::move(rows));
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
                  Tx("Not connected to game server.", "Chưa kết nối với máy chủ game."));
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
    SyncField(b, &VipRmlModel::title, "title", Tx("HNMO VIP", "HNMO VIP"));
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
        const std::string dailyCoin = FormatCoinName(JsonStr(a, "dailyCoinType"), vi);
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
                  + FormatCoinName(dataItem.dailyCoinType, vi)
                  + (vi ? "/ngày" : "/day");
        row.priceText = std::to_string(dataItem.price) + " " + FormatCoinName(dataItem.coinType, vi);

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
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoBugReportWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoBugReportWindow::BindModel(Rml::DataModelConstructor& c, BugReportRmlModel& model)
{
    c.Bind("title", &model.title);
    c.Bind("prompt_text", &model.promptText);
    c.Bind("report_input", &model.reportInput);
    c.Bind("status_text", &model.statusText);
    c.Bind("submit_label", &model.submitLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("br_submit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::u16string msg = Utf8ToU16(m_View.Binder().GetModel().reportInput);
            SocketClient->ToGameServer()->SendHnmoBugReportCommand(1, msg.c_str());
        }
    });
    c.BindEventCallback("br_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoBugReportWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &BugReportRmlModel::title, "title", Tx("Bug Report", "Báo lỗi"));
    SyncField(b, &BugReportRmlModel::promptText, "prompt_text", Tx("Describe the issue you encountered:", "Mô tả lỗi bạn gặp phải:"));
    SyncField(b, &BugReportRmlModel::submitLabel, "submit_label", Tx("Send", "Gửi"));
    SyncField(b, &BugReportRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoBugReportWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &BugReportRmlModel::statusText, "status_text", JsonStr(j, "message"));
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
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<NewsRowItem> rows;
    if (j.contains("items") && j["items"].is_array())
    {
        for (const auto& item : j["items"])
            rows.push_back({JsonStr(item, vi ? "titleVi" : "titleEn", JsonStr(item, "titleEn")),
                            JsonStr(item, vi ? "bodyVi" : "bodyEn", JsonStr(item, "bodyEn"))});
    }
    SyncField(b, &NewsRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &NewsRmlModel::rows, "rows", std::move(rows));
    return true;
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
