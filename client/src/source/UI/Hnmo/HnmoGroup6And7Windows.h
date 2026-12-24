#pragma once

#include "UI/Hnmo/HnmoMoneyAnswer.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <optional>
#include <set>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct SeasonPlanRowItem
{
    Rml::String title;
    Rml::String state;
    Rml::String summary;
    Rml::String needs;
    bool open = false;
    bool operator==(const SeasonPlanRowItem&) const = default;
};

struct SeasonPlanRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<SeasonPlanRowItem> rows;
};

class CHnmoSeasonPlanWindow
{
public:
    static CHnmoSeasonPlanWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const SeasonPlanRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoSeasonPlanWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, SeasonPlanRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<SeasonPlanRmlModel> m_View{
        "season_plan_window",
        [this](Rml::DataModelConstructor& c, SeasonPlanRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/season_plan_window.rml"}}};
};

struct MountChainRowItem
{
    Rml::String id;
    Rml::String name;
    Rml::String state;
    Rml::String cost;
    Rml::String bonus;
    bool canCraft = false;
    bool canActivate = false;
    bool canSalvage = false;
    bool operator==(const MountChainRowItem&) const = default;
};

struct MountChainRmlModel
{
    bool loading = true;
    bool ready = false;
    bool isOff = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String statusText;
    Rml::String shardsText;
    Rml::String helpText;
    Rml::String craftLabel;
    Rml::String activateLabel;
    Rml::String salvageLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<MountChainRowItem> rows;
};

class CHnmoMountChainWindow
{
public:
    using CommandSender = std::function<void(const IdCommand&)>;
    // The actions as the server reads them (HnmoMountChainCommandHandlerPlugIn).
    enum Action
    {
        Request = 0,
        Craft = 1,
        Activate = 2,
        Salvage = 3,
    };

    static CHnmoMountChainWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void Act(int action, const std::string& id);

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    const MountChainRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoMountChainWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MountChainRmlModel& model);
    void RefreshLabels();
    void Send(const IdCommand& command);

    bool m_Open = false;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<MountChainRmlModel> m_View{
        "mount_chain_window",
        [this](Rml::DataModelConstructor& c, MountChainRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/mount_chain_window.rml"}}};
};

struct VipTierItem
{
    int index = 0;
    int levelId = 0;
    int days = 0;
    int price = 0;
    Rml::String coinType;
    Rml::String name;
    Rml::String perks;
    Rml::String priceText;
    bool selected = false;
    bool operator==(const VipTierItem&) const = default;
};

struct VipOfferData
{
    int levelId = 0;
    int days = 0;
    int price = 0;
    std::string coinType;
    std::string offerToken;
    std::string nameEn;
    std::string nameVi;
    int experiencePercent = 0;
    int zenPercent = 0;
    int dailyCoins = 0;
    std::string dailyCoinType;
};

struct VipPendingData
{
    std::string operationId;
    int levelId = 0;
    int days = 0;
    std::string offerToken;
};

struct VipRmlModel
{
    bool loading = true;
    bool busy = false;
    bool enabled = true;
    bool hasActive = false;
    bool hasLegacy = false;
    bool hasPending = false;
    bool hasStatus = false;
    bool showDaily = false;
    bool dailyAvailable = false;
    bool offersEmpty = true;
    bool canBuy = false;

    Rml::String title;
    Rml::String loadingLabel;
    Rml::String disabledText;
    Rml::String activeHead;
    Rml::String activeName;
    Rml::String activePerks;
    Rml::String activeUntil;
    Rml::String legacyText;
    Rml::String pendingText;
    Rml::String retryLabel;
    Rml::String offersHead;
    Rml::String emptyOffersLabel;
    Rml::String dailyHead;
    Rml::String dailyText;
    Rml::String dailyLabel;
    Rml::String buyLabel;
    Rml::String statusText;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    Rml::String hotkeyHint;
    std::vector<VipTierItem> tiers;
};

class CHnmoVipWindow
{
public:
    using VipRequestSender = std::function<void(std::uint32_t requestId, const char16_t* json)>;
    static constexpr std::chrono::milliseconds kRequestTimeout{15000};

    static CHnmoVipWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    void ResetSession();
    void Tick(std::optional<std::chrono::steady_clock::time_point> nowOverride = std::nullopt);

    void RequestState();
    void RequestDaily();
    void RequestPurchase();
    void RetryPendingPurchase();
    void SelectOffer(int index);

    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    static bool ParseVipStatePacket(const std::uint8_t* data, std::size_t size, std::uint32_t& outRequestId,
                                    std::string& outJsonText);

    void SetRequestSenderForTesting(VipRequestSender sender);
    const std::string& LastAccountKey() const { return m_AccountKey; }
    const VipRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoVipWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, VipRmlModel& model);
    void RefreshLabels();
    void SyncInteractiveState();
    bool SendVipAction(const std::string& action, const std::string& operationId = {}, int levelId = 0, int days = 0,
                       const std::string& offerToken = {});

    bool m_Open = false;
    bool m_Busy = false;
    bool m_Enabled = true;
    bool m_HasActive = false;
    bool m_HasPending = false;
    bool m_DailyAvailable = false;
    bool m_DailyClaimed = false;
    int m_SelectedOffer = -1;
    std::uint32_t m_NextRequestId = 0;
    std::set<std::uint32_t> m_WaitingRequestIds;
    std::chrono::steady_clock::time_point m_RequestStartedAt{};
    std::string m_AccountKey;
    std::vector<VipOfferData> m_Offers;
    VipPendingData m_ActiveOp;
    VipPendingData m_ServerPending;
    VipRequestSender m_RequestSenderForTesting;
    UI::RmlBridge::ThemedView<VipRmlModel> m_View{
        "vip_window",
        [this](Rml::DataModelConstructor& c, VipRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/vip_window.rml"}}};
};

struct BugCategoryItem
{
    Rml::String id;
    Rml::String name;
    bool chosen = false;
    bool operator==(const BugCategoryItem&) const = default;
};

struct BugReportRowItem
{
    Rml::String title;
    Rml::String text;
    Rml::String reply;
    bool operator==(const BugReportRowItem&) const = default;
};

struct BugReportRmlModel
{
    bool loading = true;
    bool on = false;
    bool canSend = false;
    bool noneYet = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String promptText;
    Rml::String kindLabel;
    Rml::String reportInput;
    Rml::String reportPlaceholder;
    Rml::String leftText;
    Rml::String statusText;
    Rml::String submitLabel;
    Rml::String mineHead;
    Rml::String noneLabel;
    Rml::String closeLabel;
    std::vector<BugCategoryItem> categories;
    std::vector<BugReportRowItem> mine;
};

std::string BugReportPayload(const std::string& category, const std::string& text, const std::string& info);

class CHnmoBugReportWindow
{
public:
    static CHnmoBugReportWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const BugReportRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoBugReportWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, BugReportRmlModel& model);
    void RefreshLabels();
    void ChooseCategory(const std::string& id);
    void Submit();

    std::string m_Category = "other";
    std::size_t m_MaxLength = 0;

    bool m_Open = false;
    UI::RmlBridge::ThemedView<BugReportRmlModel> m_View{
        "bug_report_window",
        [this](Rml::DataModelConstructor& c, BugReportRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/bug_report_window.rml"}}};
};

struct NewsRowItem
{
    Rml::String title;
    Rml::String body;
    bool operator==(const NewsRowItem&) const = default;
};

struct NewsRmlModel
{
    bool isEmpty = true;
    Rml::String title;
    Rml::String emptyLabel;
    Rml::String closeLabel;
    std::vector<NewsRowItem> rows;
};

class CHnmoNewsWindow
{
public:
    static CHnmoNewsWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    /// The chat line about the newest post, once; empty when there is none to show.
    std::string TakeNotice();
    bool IsOpen() const { return m_Open; }
    const NewsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoNewsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, NewsRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    std::string m_SeenId;
    std::string m_Notice;
    UI::RmlBridge::ThemedView<NewsRmlModel> m_View{
        "news_window",
        [this](Rml::DataModelConstructor& c, NewsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/news_window.rml"}}};
};

struct SettingsRmlModel
{
    Rml::String title;
    Rml::String soundText;
    Rml::String musicText;
    Rml::String toggleLabel;
    Rml::String closeLabel;
};

class CHnmoSettingsWindow
{
public:
    static CHnmoSettingsWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }

private:
    CHnmoSettingsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, SettingsRmlModel& model);
    void SyncContent();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<SettingsRmlModel> m_View{
        "settings_window",
        [this](Rml::DataModelConstructor& c, SettingsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/settings_window.rml"}}};
};
} // namespace mu::ui::hnmo
