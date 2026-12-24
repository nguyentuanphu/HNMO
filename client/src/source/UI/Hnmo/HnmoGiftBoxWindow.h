#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <optional>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct GiftBoxRowItem
{
    Rml::String id;
    Rml::String title;
    Rml::String state;
    Rml::String sent;
    bool chosen = false;
    bool operator==(const GiftBoxRowItem&) const = default;
};

struct GiftBoxRewardItem
{
    Rml::String line;
    bool operator==(const GiftBoxRewardItem&) const = default;
};

struct GiftBoxRmlModel
{
    bool loading = true;
    bool isEmpty = false;
    bool busy = false;
    bool hasDetail = false;
    bool hasStatus = false;
    bool canClaim = false;
    bool hasPrevious = false;
    bool hasNext = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String detailTitle;
    Rml::String detailTimes;
    Rml::String detailMessage;
    Rml::String statusText;
    Rml::String claimLabel;
    Rml::String previousLabel;
    Rml::String nextLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<GiftBoxRowItem> rows;
    std::vector<GiftBoxRewardItem> rewards;
};

// The mailbox (Alt+G, F5 27 / F5 28): the letters the host sent, the chosen letter and its gifts. A request carries a
// number and the server answers with the same one; the server decides what is collected.
class CHnmoGiftBoxWindow
{
public:
    using RequestSender = std::function<void(std::uint32_t requestId, const std::string& json)>;
    static constexpr std::chrono::seconds kRequestTimeout{30};
    static constexpr int kPageSize = 20;

    static CHnmoGiftBoxWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    // Another account or character comes: nothing of the last one's mailbox stays.
    void ResetSession();
    void Tick(std::optional<std::chrono::steady_clock::time_point> nowOverride = std::nullopt);

    void Refresh();
    void Choose(const std::string& letterId);
    void Claim();
    void ShowPage(int step);

    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void SetRequestSenderForTesting(RequestSender sender) { m_RequestSenderForTesting = std::move(sender); }
    const GiftBoxRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoGiftBoxWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GiftBoxRmlModel& model);
    void RefreshLabels();
    void ShowStatus(const Rml::String& text);
    void SyncButtons();
    bool Send(const char* action, int offset, const std::string& letterId);

    bool m_Open = false;
    bool m_Claiming = false;
    bool m_HasMore = false;
    bool m_Claimable = false;
    int m_Offset = 0;
    std::string m_LetterId; // the letter whose text is shown
    std::uint32_t m_LastRequestId = 0;
    std::uint32_t m_WaitingRequestId = 0; // 0: no request is under way
    std::chrono::steady_clock::time_point m_RequestStartedAt{};
    RequestSender m_RequestSenderForTesting;
    UI::RmlBridge::ThemedView<GiftBoxRmlModel> m_View{
        "gift_box_window",
        [this](Rml::DataModelConstructor& c, GiftBoxRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/gift_box_window.rml"}}};
};
} // namespace mu::ui::hnmo
