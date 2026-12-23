#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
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
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoCommunityWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, CommunityRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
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
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String statusText;
    Rml::String partnerInput;
    Rml::String proposeLabel;
    Rml::String acceptLabel;
    Rml::String divorceLabel;
    Rml::String closeLabel;
};

class CHnmoMarriageWindow
{
public:
    static CHnmoMarriageWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoMarriageWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MarriageRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<MarriageRmlModel> m_View{
        "marriage_window",
        [this](Rml::DataModelConstructor& c, MarriageRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/marriage_window.rml"}}};
};

struct PartyOptionsRmlModel
{
    bool loading = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String statusText;
    Rml::String autoAcceptLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
};

class CHnmoPartyOptionsWindow
{
public:
    static CHnmoPartyOptionsWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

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

struct ArenaQueueItem
{
    Rml::String mode;
    Rml::String name;
    Rml::String waiting;
    bool operator==(const ArenaQueueItem&) const = default;
};

struct ArenaRmlModel
{
    bool loading = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String statusText;
    Rml::String joinLabel;
    Rml::String closeLabel;
    std::vector<ArenaQueueItem> queues;
};

class CHnmoArenaWindow
{
public:
    static CHnmoArenaWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoArenaWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, ArenaRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<ArenaRmlModel> m_View{
        "arena_window",
        [this](Rml::DataModelConstructor& c, ArenaRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/arena_window.rml"}}};
};
} // namespace mu::ui::hnmo
