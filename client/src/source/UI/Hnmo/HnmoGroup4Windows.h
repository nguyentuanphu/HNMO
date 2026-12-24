#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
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

struct JewelBankRowItem
{
    Rml::String id;
    Rml::String name;
    int count = 0;
    bool operator==(const JewelBankRowItem&) const = default;
};

struct JewelBankRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String depositLabel;
    Rml::String withdrawLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    Rml::String statusText;
    std::vector<JewelBankRowItem> rows;
};

class CHnmoJewelBankWindow
{
public:
    static CHnmoJewelBankWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoJewelBankWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, JewelBankRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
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

struct GiftBoxRowItem
{
    Rml::String id;
    Rml::String title;
    Rml::String reward;
    bool operator==(const GiftBoxRowItem&) const = default;
};

struct GiftBoxRmlModel
{
    bool loading = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String emptyLabel;
    Rml::String claimLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<GiftBoxRowItem> rows;
};

class CHnmoGiftBoxWindow
{
public:
    static CHnmoGiftBoxWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoGiftBoxWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GiftBoxRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<GiftBoxRmlModel> m_View{
        "gift_box_window",
        [this](Rml::DataModelConstructor& c, GiftBoxRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/gift_box_window.rml"}}};
};
} // namespace mu::ui::hnmo
