#include "stdafx.h"
#include "UI/Hnmo/HnmoWindowList.h"

#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "Render/Look/CustomRanksState.h"
#include "UI/Hnmo/HnmoDropGuideWindow.h"
#include "UI/Hnmo/HnmoGiftBoxWindow.h"
#include "UI/Hnmo/HnmoTeleportNpcWindow.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "UI/Hnmo/HnmoRankingWindow.h"
#include "UI/Hnmo/HnmoShortcuts.h"
#include "UI/Hnmo/HnmoStatWindows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/QoL/LiveEventsPortalFetcher.h"
#include "UI/QoL/LiveEventsWatchWindow.h"

namespace mu::ui::hnmo
{
namespace
{
constexpr const char* kOptions = "the game's own option window holds the sound and the music";

template <typename Window>
constexpr HnmoWindow Entry(const char* name, const char* document, const char* en, const char* vi, bool classic,
                           bool arena, const char* closed = nullptr)
{
    return {name, document, en, vi, classic, arena, closed, [] { Window::Instance().Open(); },
            [] { Window::Instance().Close(); }, [] { return Window::Instance().IsOpen(); }};
}

const HnmoWindow kWindows[] = {
    Entry<CHnmoMissionsWindow>("missions", "hnmo_missions", "Missions", "Nhiệm vụ ngày", true, false),
    Entry<CHnmoMountChainWindow>("mountChain", "mount_chain_window", "Mount chain", "Bộ sưu tập thú cưỡi", false, false),
    Entry<CHnmoGiftBoxWindow>("giftBox", "gift_box_window", "Mailbox", "Hộp thư", true, false),
    Entry<CHnmoCommunityWindow>("community", "hnmo_community", "Community", "Cộng đồng", true, false),
    Entry<CHnmoGuildLevelsWindow>("guildLevels", "hnmo_guild_levels", "Guild level", "Cấp bang hội", true, false),
    Entry<CHnmoPartyOptionsWindow>("partyOptions", "party_options_window", "Quick party", "Tổ đội nhanh", true, false),
    Entry<CHnmoMarriageWindow>("marriage", "marriage_window", "Marriage", "Kết hôn", false, false),
    Entry<CHnmoMarketWindow>("market", "market_window", "Market", "Chợ", false, false),
    Entry<CHnmoEscrowWindow>("escrow", "escrow_window", "Safe trades", "Giao dịch bảo đảm", false, false),
    Entry<CHnmoJewelBankWindow>("jewelBank", "jewel_bank_window", "Jewel bank", "Ngân hàng ngọc", false, false),
    Entry<CHnmoLeftoversWindow>("leftovers", "leftovers_window", "Leftovers", "Đổi đồ dư", false, false),
    Entry<CHnmoGiftCodesWindow>("giftCodes", "hnmo_gift_codes", "Gift code", "Mã quà", true, false),
    Entry<CHnmoVipWindow>("vip", "vip_window", "VIP", "VIP", false, false),
    Entry<CHnmoTimetableWindow>("timetable", "timetable_window", "Events", "Sự kiện", true, false),
    Entry<CHnmoWorldBossWindow>("worldBosses", "hnmo_world_bosses", "World bosses", "Boss thế giới", true, false),
    Entry<CHnmoLuckyNumberWindow>("luckyNumber", "lucky_number_window", "Lucky number", "Số may mắn", true, false),
    Entry<CHnmoTopRacesWindow>("topRaces", "hnmo_top_races", "Top races", "Đua top", true, false),
    Entry<CHnmoRankingWindow>("rankings", "ranking_window", "Rankings", "Bảng xếp hạng", true, false),
    Entry<CHnmoAddStatsWindow>("addStats", "add_stats_window", "Add stats", "Cộng điểm", true, false),
    Entry<CHnmoTopUpMilestonesWindow>("topUpMilestones", "topup_milestones_window", "Top-up milestones", "Thưởng mốc nạp", true, false),
    Entry<CHnmoSeasonPlanWindow>("seasonPlan", "season_plan_window", "Season plan", "Lộ trình mùa", false, false),
    Entry<CHnmoArenaWindow>("arena", "arena_window", "Arena", "Đấu trường", true, true),
    Entry<CHnmoNewsWindow>("news", "news_window", "News", "Tin tức", true, false),
    Entry<CHnmoGuideWindow>("guide", "guide_window", "Guide", "Cẩm nang", true, true),
    Entry<CHnmoOnboardingWindow>("onboarding", "hnmo_onboarding", "New-player guide", "Hướng dẫn tân thủ", true, false),
    Entry<CHnmoBugReportWindow>("bugReport", "bug_report_window", "Report a bug", "Báo lỗi", true, true),
    Entry<CHnmoSettingsWindow>("settings", "settings_window", "Settings", "Cài đặt", true, true, kOptions),
};
} // namespace

std::span<const HnmoWindow> HnmoWindows()
{
    return kWindows;
}

bool OffersNow(const HnmoWindow& window)
{
    using namespace GameLogic::SeasonNine;
    return Offers(window, RealmSessionCache::Instance().ActiveRealm(), ClientState().HnmoWindowOff(window.name));
}

std::string MenuLabel(const HnmoWindow& window)
{
    std::string label = Tx(window.en, window.vi);
    if (const std::string_view key = KeyOfWindow(window.name); !key.empty())
        label.append(" (").append(key).append(")");
    return label;
}

void ToggleHnmoWindow(const HnmoWindow& window)
{
    if (window.isOpen())
        window.close();
    else
        window.open();
}

bool CloseHnmoWindows()
{
    bool closed = false;
    for (const HnmoWindow& window : kWindows)
    {
        if (!window.isOpen())
            continue;
        window.close();
        closed = true;
    }
    if (CHnmoDropGuideWindow::Instance().IsOpen())
    {
        CHnmoDropGuideWindow::Instance().Close();
        closed = true;
    }
    if (CHnmoTeleportNpcWindow::Instance().IsOpen())
    {
        CHnmoTeleportNpcWindow::Instance().Close();
        closed = true;
    }
    return closed;
}

void ResetHnmoSessions()
{
    CHnmoVipWindow::Instance().ResetSession();
    CHnmoGiftBoxWindow::Instance().ResetSession();
    CHnmoCommunityWindow::Instance().ResetSession();
    CHnmoMarriageWindow::Instance().ResetSession();
    CHnmoPartyOptionsWindow::Instance().ResetSession();
    CHnmoMarketWindow::Instance().ResetSession();
    CHnmoEscrowWindow::Instance().ResetSession();
    UI::QoL::GlobalLiveEventsPortalFetcher().CancelAndClear();
    UI::QoL::CLiveEventsWatchWindow::Instance().Close(UI::QoL::LiveEventError::None);
    UI::QoL::GlobalLiveEvents3dState().ClearRooms();
    CHnmoDropGuideWindow::Instance().ResetSession();
    CHnmoTeleportNpcWindow::Instance().ResetSession();
    Render::Look::GlobalCustomRanksState().Clear();
}

void KeepOneHnmoWindow()
{
    static const void* s_Shown = nullptr;
    const void* newest = nullptr;
    for (const HnmoWindow& window : kWindows)
        if (window.isOpen() && (newest == nullptr || newest == s_Shown))
            newest = &window;
    const void* const dropGuideKey = &CHnmoDropGuideWindow::Instance();
    const void* const teleportNpcKey = &CHnmoTeleportNpcWindow::Instance();
    if (CHnmoDropGuideWindow::Instance().IsOpen() && (newest == nullptr || newest == s_Shown))
        newest = dropGuideKey;
    if (CHnmoTeleportNpcWindow::Instance().IsOpen() && (newest == nullptr || newest == s_Shown))
        newest = teleportNpcKey;
    for (const HnmoWindow& window : kWindows)
        if (&window != newest && window.isOpen())
            window.close();
    if (dropGuideKey != newest && CHnmoDropGuideWindow::Instance().IsOpen())
        CHnmoDropGuideWindow::Instance().Close();
    if (teleportNpcKey != newest && CHnmoTeleportNpcWindow::Instance().IsOpen())
        CHnmoTeleportNpcWindow::Instance().Close();
    s_Shown = newest;
}
} // namespace mu::ui::hnmo
