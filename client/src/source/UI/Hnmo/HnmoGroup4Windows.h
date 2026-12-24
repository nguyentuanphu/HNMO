#pragma once

#include "UI/RmlBridge/RmlThemedView.h"
#include "json.hpp"

#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <utility>
#include <vector>

namespace mu::ui::hnmo
{
struct GiftCodeLineItem
{
    Rml::String line;
    bool operator==(const GiftCodeLineItem&) const = default;
};

struct GiftCodesRmlModel
{
    bool hasOwed = false;
    bool hasRecent = false;
    bool resultOk = false;
    Rml::String title;
    Rml::String introText;
    Rml::String codeInput;
    Rml::String codePlaceholder;
    Rml::String enterLabel;
    Rml::String resultText;
    Rml::String owedHead;
    Rml::String takeLabel;
    Rml::String recentHead;
    Rml::String hintText;
    Rml::String closeLabel;
    std::vector<GiftCodeLineItem> owed;
    std::vector<GiftCodeLineItem> recent;
};

class CHnmoGiftCodesWindow
{
public:
    static CHnmoGiftCodesWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const GiftCodesRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoGiftCodesWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GiftCodesRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<GiftCodesRmlModel> m_View{
        "hnmo_gift_codes",
        [this](Rml::DataModelConstructor& c, GiftCodesRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_gift_codes.rml"}}};
};

// A command to the jewel bank as the server reads it (HnmoJewelBankCommandHandlerPlugIn).
struct JewelBankCommand
{
    enum Action : std::uint8_t
    {
        Request = 1,
        DepositSlot = 2,
        DepositAll = 3,
        Withdraw = 4,
        ClearMaster = 5,
    };
    std::uint8_t action = Request;
    std::uint8_t slot = 0;
    std::uint32_t amount = 0;
    std::string key;
    bool operator==(const JewelBankCommand&) const = default;
};

struct JewelBankRowItem
{
    Rml::String key;
    Rml::String boundKey;
    Rml::String name;
    Rml::String balance;
    Rml::String boundBalance;
    Rml::String depositLabel;
    int bagSlot = -1; // the jewel in the bag which the next deposit takes; -1: none
    bool canWithdraw = false;
    bool canWithdrawBound = false;
    bool operator==(const JewelBankRowItem&) const = default;
};

struct JewelBankRmlModel
{
    bool loading = true;
    bool ready = false; // the answer was read completely and no command waits for one
    bool isOff = false;
    bool hasRows = false;
    bool canDepositAll = false;
    bool offersMaster = false;
    bool canClearMaster = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String feeText;
    Rml::String amountLabel;
    Rml::String amountInput = "1";
    Rml::String depositAllLabel;
    Rml::String withdrawLabel;
    Rml::String withdrawBoundLabel;
    Rml::String masterHead;
    Rml::String masterText;
    Rml::String clearMasterLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    Rml::String statusText;
    std::vector<JewelBankRowItem> rows;
};

class CHnmoJewelBankWindow
{
public:
    using CommandSender = std::function<void(const JewelBankCommand&)>;
    static constexpr int kMostAtOnce = 50;

    static CHnmoJewelBankWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void Deposit(const std::string& key);
    void DepositAll();
    void Withdraw(const std::string& key, bool bound);
    void ClearMaster();

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    void TypeAmountForTesting(const Rml::String& text) { m_View.Binder().GetModel().amountInput = text; }
    const JewelBankRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoJewelBankWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, JewelBankRmlModel& model);
    void RefreshLabels();
    void Send(const JewelBankCommand& command);
    const JewelBankRowItem* FindRow(const std::string& key) const;

    bool m_Open = false;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<JewelBankRmlModel> m_View{
        "jewel_bank_window",
        [this](Rml::DataModelConstructor& c, JewelBankRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/jewel_bank_window.rml"}}};
};

struct MarketRowItem
{
    Rml::String id;
    Rml::String name;
    Rml::String price;
    Rml::String seller;
    bool operator==(const MarketRowItem&) const = default;
};

struct MarketRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String buyLabel;
    Rml::String claimLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<MarketRowItem> rows;
};

class CHnmoMarketWindow
{
public:
    static CHnmoMarketWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoMarketWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MarketRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<MarketRmlModel> m_View{
        "market_window",
        [this](Rml::DataModelConstructor& c, MarketRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/market_window.rml"}}};
};

struct EscrowRowItem
{
    Rml::String summary;
    Rml::String state;
    bool operator==(const EscrowRowItem&) const = default;
};

struct EscrowRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<EscrowRowItem> rows;
};

class CHnmoEscrowWindow
{
public:
    static CHnmoEscrowWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoEscrowWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, EscrowRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<EscrowRmlModel> m_View{
        "escrow_window",
        [this](Rml::DataModelConstructor& c, EscrowRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/escrow_window.rml"}}};
};

struct LeftoversRowItem
{
    Rml::String id;
    Rml::String name;
    Rml::String reason;
    bool operator==(const LeftoversRowItem&) const = default;
};

struct LeftoversRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String claimLabel;
    Rml::String claimAllLabel;
    Rml::String closeLabel;
    std::vector<LeftoversRowItem> rows;
};

class CHnmoLeftoversWindow
{
public:
    static CHnmoLeftoversWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoLeftoversWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, LeftoversRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<LeftoversRmlModel> m_View{
        "leftovers_window",
        [this](Rml::DataModelConstructor& c, LeftoversRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/leftovers_window.rml"}}};
};
} // namespace mu::ui::hnmo
