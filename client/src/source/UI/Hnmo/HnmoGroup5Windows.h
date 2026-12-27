#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include "json.hpp"

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <utility>
#include <vector>

namespace mu::ui::hnmo
{
struct CommunityEventItem
{
    Rml::String title;
    Rml::String description;
    Rml::String when;
    Rml::String status;
    bool done = false;
    bool operator==(const CommunityEventItem&) const = default;
};

struct CommunityLineItem
{
    Rml::String line;
    bool operator==(const CommunityLineItem&) const = default;
};

struct CommunityRmlModel
{
    bool loading = true;
    bool inGuild = false;
    bool discordOn = false;
    bool canLink = false;
    bool canClaimDiscord = false;
    bool hasDiscordUrl = false;
    bool discordDone = false;
    bool off = false;
    bool canZalo = false;
    bool hasZaloUrl = false;
    bool zaloDone = false;
    bool zaloOn = false;
    bool noEvents = true;
    bool hasCodeEvents = false;
    bool hasOwed = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String discordHead;
    Rml::String discordText;
    Rml::String linkLabel;
    Rml::String takeLabel;
    Rml::String openDiscordLabel;
    Rml::String zaloHead;
    Rml::String zaloText;
    Rml::String zaloNote;
    Rml::String offLabel;
    Rml::String discordCode;
    Rml::String zaloCode;
    Rml::String zaloInput;
    Rml::String zaloPlaceholder;
    Rml::String claimLabel;
    Rml::String openZaloLabel;
    Rml::String eventsHead;
    Rml::String noEventsLabel;
    Rml::String codeInput;
    Rml::String codePlaceholder;
    Rml::String enterLabel;
    Rml::String owedHead;
    Rml::String giftLabel;
    Rml::String shareLabel;
    Rml::String closeLabel;
    Rml::String hintText;
    std::vector<CommunityEventItem> events;
    std::vector<CommunityLineItem> owed;
};

class CHnmoCommunityWindow
{
public:
    static CHnmoCommunityWindow& Instance();
    void Open();
    void Close();
    void ResetSession();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    /// The one-time code for linking the account to Discord (C1 F5 05).
    bool HandleLinkCode(const std::uint8_t* data, std::size_t size);
    const CommunityRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoCommunityWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, CommunityRmlModel& model);
    void RefreshLabels();
    void Fill();

    bool m_Open = false;
    bool m_DiscordClaimSent = false;
    std::string m_LinkCode;
    std::string m_Note;
    nlohmann::json m_State = nlohmann::json::object();
    UI::RmlBridge::ThemedView<CommunityRmlModel> m_View{
        "hnmo_community",
        [this](Rml::DataModelConstructor& c, CommunityRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_community.rml"}}};
};

struct GuildLadderItem
{
    Rml::String line;
    bool mine = false;
    bool operator==(const GuildLadderItem&) const = default;
};

struct GuildLevelsRmlModel
{
    bool loading = true;
    bool inGuild = false;
    bool hasLadder = false;
    bool hasOwed = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String noneLabel;
    Rml::String guildName;
    Rml::String levelText;
    Rml::String barWidth{"0%"};
    Rml::String xpText;
    Rml::String rankText;
    Rml::String mineText;
    Rml::String buffHead;
    Rml::String buffText;
    Rml::String nextText;
    Rml::String ladderHead;
    Rml::String rewardsText;
    Rml::String owedHead;
    Rml::String claimLabel;
    Rml::String closeLabel;
    Rml::String hintText;
    std::vector<GuildLadderItem> ladder;
    std::vector<CommunityLineItem> owed;
};

class CHnmoGuildLevelsWindow
{
public:
    static CHnmoGuildLevelsWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const GuildLevelsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoGuildLevelsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GuildLevelsRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<GuildLevelsRmlModel> m_View{
        "hnmo_guild_levels",
        [this](Rml::DataModelConstructor& c, GuildLevelsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_guild_levels.rml"}}};
};

struct MarriageRmlModel
{
    bool loading = true;
    bool on = false;
    bool married = false;
    bool single = false;
    bool hasProposal = false;
    bool canTitle = false;
    bool canWarp = false;
    bool hasCouples = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String answerText;
    Rml::String rulesText;
    Rml::String bonusRulesText;
    Rml::String statusText;
    Rml::String bonusText;
    Rml::String proposalText;
    Rml::String waitingText;
    Rml::String partnerInput;
    Rml::String partnerPlaceholder;
    Rml::String titleInput;
    Rml::String titlePlaceholder;
    Rml::String titleLabel;
    Rml::String proposeLabel;
    Rml::String acceptLabel;
    Rml::String declineLabel;
    Rml::String warpLabel;
    Rml::String divorceLabel;
    Rml::String couplesHead;
    Rml::String closeLabel;
    std::vector<CommunityLineItem> couples;
};

class CHnmoMarriageWindow
{
public:
    static CHnmoMarriageWindow& Instance();
    void Open();
    void Close();
    void ResetSession();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const MarriageRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoMarriageWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MarriageRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    bool m_DivorceAsked = false; // a divorce costs Zen and can't be taken back, so it takes a second press
    UI::RmlBridge::ThemedView<MarriageRmlModel> m_View{
        "marriage_window",
        [this](Rml::DataModelConstructor& c, MarriageRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/marriage_window.rml"}}};
};

struct PartyAdItem
{
    Rml::String leader;
    Rml::String spot;
    Rml::String detail;
    bool canJoin = false;
    bool operator==(const PartyAdItem&) const = default;
};

struct PartyOptionsRmlModel
{
    bool loading = true;
    bool on = false;
    bool canPassword = false;
    bool isLeader = false;
    bool hasOwnAd = false;
    bool noAds = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String answerText;
    Rml::String passwordInput;
    Rml::String passwordPlaceholder;
    Rml::String passwordLabel;
    Rml::String spotInput;
    Rml::String spotPlaceholder;
    Rml::String adPasswordInput;
    Rml::String adPasswordPlaceholder;
    Rml::String advertiseLabel;
    Rml::String stopLabel;
    Rml::String adsHead;
    Rml::String noAdsLabel;
    Rml::String joinLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<PartyAdItem> ads;
};

class CHnmoPartyOptionsWindow
{
public:
    static CHnmoPartyOptionsWindow& Instance();
    void Open();
    void Close();
    void ResetSession();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const PartyOptionsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoPartyOptionsWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, PartyOptionsRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<PartyOptionsRmlModel> m_View{
        "party_options_window",
        [this](Rml::DataModelConstructor& c, PartyOptionsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/party_options_window.rml"}}};
};

// One kind of battle: its rules, how it stands, and the button which joins or leaves it.
struct ArenaSectionItem
{
    Rml::String head;
    Rml::String rules;
    Rml::String status;
    Rml::String button;
    int action = 0;
    bool enabled = false;
    std::vector<CommunityLineItem> lines;
    bool operator==(const ArenaSectionItem&) const = default;
};

// An item of the Arena points shop.
struct ArenaShopRowItem
{
    int index = -1;
    Rml::String name;
    Rml::String price;
    bool enabled = false;
    bool operator==(const ArenaShopRowItem&) const = default;
};

struct ArenaRmlModel
{
    bool loading = true;
    bool confirming = false;
    Rml::String confirmText;
    Rml::String buyLabel;
    Rml::String backLabel;
    std::vector<ArenaShopRowItem> shop;
    Rml::String title;
    Rml::String introText;
    Rml::String loadingLabel;
    Rml::String answerText;
    Rml::String travelText;
    Rml::String closeLabel;
    std::vector<ArenaSectionItem> sections;
};

class CHnmoArenaWindow
{
public:
    static CHnmoArenaWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    /// Asks for the state again every two seconds while the window is open in the Arena: the battles change by themselves.
    void Tick(std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now());
    bool IsOpen() const { return m_Open; }
    // Buys only after Confirm.
    void PressShopItem(int index);
    void Confirm();
    void Back();

    using CommandSender = std::function<void(std::uint8_t action, std::uint8_t index)>;
    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    const ArenaRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    struct ShopItem
    {
        std::string name;
        std::int64_t price = 0;
    };

    CHnmoArenaWindow() = default;
    void Send(std::uint8_t action, std::uint8_t index = 0);
    bool ReadShop(const nlohmann::json& shop);
    void ShowShop();
    void BindModel(Rml::DataModelConstructor& c, ArenaRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    bool m_InArena = false;
    bool m_ShopReady = false; // false from a purchase until its answer
    int m_Buying = -1;
    std::int64_t m_Points = 0;
    std::vector<ShopItem> m_Shop; // in the server's order: the index is what a purchase sends
    CommandSender m_CommandSenderForTesting;
    std::chrono::steady_clock::time_point m_AskedAt{};
    UI::RmlBridge::ThemedView<ArenaRmlModel> m_View{
        "arena_window",
        [this](Rml::DataModelConstructor& c, ArenaRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/arena_window.rml"}}};
};
} // namespace mu::ui::hnmo
