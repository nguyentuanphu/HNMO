#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <cstdlib>

namespace mu::ui::hnmo
{
CHnmoGiftCodesWindow& CHnmoGiftCodesWindow::Instance()
{
    static CHnmoGiftCodesWindow s_instance;
    return s_instance;
}

void CHnmoGiftCodesWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoGiftCodesRequest();
}

void CHnmoGiftCodesWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoGiftCodesWindow::BindModel(Rml::DataModelConstructor& c, GiftCodesRmlModel& model)
{
    auto lineStruct = c.RegisterStruct<GiftCodeLineItem>();
    lineStruct.RegisterMember("line", &GiftCodeLineItem::line);
    c.RegisterArray<std::vector<GiftCodeLineItem>>();

    c.Bind("title", &model.title);
    c.Bind("has_owed", &model.hasOwed);
    c.Bind("has_recent", &model.hasRecent);
    c.Bind("result_ok", &model.resultOk);
    c.Bind("intro_text", &model.introText);
    c.Bind("code_input", &model.codeInput);
    c.Bind("code_placeholder", &model.codePlaceholder);
    c.Bind("enter_label", &model.enterLabel);
    c.Bind("result_text", &model.resultText);
    c.Bind("owed_head", &model.owedHead);
    c.Bind("take_label", &model.takeLabel);
    c.Bind("recent_head", &model.recentHead);
    c.Bind("hint_text", &model.hintText);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("owed", &model.owed);
    c.Bind("recent", &model.recent);

    c.BindEventCallback("gc_send", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::u16string code = Utf8ToU16(m_View.Binder().GetModel().codeInput);
            SocketClient->ToGameServer()->SendHnmoGiftCodesAction(HnmoGiftCodesActionType::Redeem, code.c_str());
        }
    });
    c.BindEventCallback("gc_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoGiftCodesAction(HnmoGiftCodesActionType::ClaimRewards, u"");
    });
    c.BindEventCallback("gc_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoGiftCodesWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &GiftCodesRmlModel::title, "title", Tx("Gift code", "Mã quà"));
    SyncField(b, &GiftCodesRmlModel::introText, "intro_text", Tx("Enter a gift code to redeem.", "Nhập mã quà tặng để nhận."));
    SyncField(b, &GiftCodesRmlModel::codePlaceholder, "code_placeholder", Tx("Gift code", "Mã quà"));
    SyncField(b, &GiftCodesRmlModel::enterLabel, "enter_label", Tx("Redeem", "Nhận"));
    SyncField(b, &GiftCodesRmlModel::owedHead, "owed_head", Tx("Pending rewards", "Quà chờ nhận"));
    SyncField(b, &GiftCodesRmlModel::takeLabel, "take_label", Tx("Claim", "Nhận"));
    SyncField(b, &GiftCodesRmlModel::recentHead, "recent_head", Tx("Recent", "Gần đây"));
    SyncField(b, &GiftCodesRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoGiftCodesWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &GiftCodesRmlModel::resultOk, "result_ok", JsonBool(j, "ok", false));
    SyncField(b, &GiftCodesRmlModel::resultText, "result_text", JsonStr(j, "message"));
    return true;
}

CHnmoJewelBankWindow& CHnmoJewelBankWindow::Instance()
{
    static CHnmoJewelBankWindow s_instance;
    return s_instance;
}

void CHnmoJewelBankWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoJewelBankCommand(0, 0, 0, u"");
}

void CHnmoJewelBankWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoJewelBankWindow::BindModel(Rml::DataModelConstructor& c, JewelBankRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<JewelBankRowItem>();
    rowStruct.RegisterMember("id", &JewelBankRowItem::id);
    rowStruct.RegisterMember("name", &JewelBankRowItem::name);
    rowStruct.RegisterMember("count", &JewelBankRowItem::count);
    c.RegisterArray<std::vector<JewelBankRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("deposit_label", &model.depositLabel);
    c.Bind("withdraw_label", &model.withdrawLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("jb_deposit", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::uint8_t kind = static_cast<std::uint8_t>(std::strtoul(args[0].Get<Rml::String>().c_str(), nullptr, 10));
            SocketClient->ToGameServer()->SendHnmoJewelBankCommand(1, kind, 1, u"");
        }
    });
    c.BindEventCallback("jb_withdraw", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::uint8_t kind = static_cast<std::uint8_t>(std::strtoul(args[0].Get<Rml::String>().c_str(), nullptr, 10));
            SocketClient->ToGameServer()->SendHnmoJewelBankCommand(2, kind, 1, u"");
        }
    });
    c.BindEventCallback("jb_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoJewelBankCommand(0, 0, 0, u"");
    });
    c.BindEventCallback("jb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoJewelBankWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &JewelBankRmlModel::title, "title", Tx("Jewel Bank", "Ngân hàng Ngọc"));
    SyncField(b, &JewelBankRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &JewelBankRmlModel::emptyLabel, "empty_label", Tx("No jewels stored.", "Chưa có ngọc."));
    SyncField(b, &JewelBankRmlModel::depositLabel, "deposit_label", Tx("Deposit 1", "Gửi 1"));
    SyncField(b, &JewelBankRmlModel::withdrawLabel, "withdraw_label", Tx("Withdraw 1", "Rút 1"));
    SyncField(b, &JewelBankRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &JewelBankRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoJewelBankWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<JewelBankRowItem> rows;
    if (j.contains("jewels") && j["jewels"].is_array())
    {
        for (const auto& item : j["jewels"])
            rows.push_back({std::to_string(JsonInt(item, "kind")), JsonStr(item, "name"), JsonInt(item, "count")});
    }
    SyncField(b, &JewelBankRmlModel::loading, "loading", false);
    SyncField(b, &JewelBankRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &JewelBankRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &JewelBankRmlModel::statusText, "status_text", JsonStr(j, "message"));
    return true;
}

CHnmoMarketWindow& CHnmoMarketWindow::Instance()
{
    static CHnmoMarketWindow s_instance;
    return s_instance;
}

void CHnmoMarketWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMarketCommand(HnmoMarketActionType::Request, 0, 0, 0, u"");
}

void CHnmoMarketWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMarketWindow::BindModel(Rml::DataModelConstructor& c, MarketRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MarketRowItem>();
    rowStruct.RegisterMember("id", &MarketRowItem::id);
    rowStruct.RegisterMember("name", &MarketRowItem::name);
    rowStruct.RegisterMember("price", &MarketRowItem::price);
    rowStruct.RegisterMember("seller", &MarketRowItem::seller);
    c.RegisterArray<std::vector<MarketRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("mk_buy", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::u16string id = Utf8ToU16(args[0].Get<Rml::String>());
            SocketClient->ToGameServer()->SendHnmoMarketCommand(HnmoMarketActionType::Buy, 0, 0, 0, id.c_str());
        }
    });
    c.BindEventCallback("mk_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarketCommand(HnmoMarketActionType::Claim, 0, 0, 0, u"");
    });
    c.BindEventCallback("mk_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMarketCommand(HnmoMarketActionType::Request, 0, 0, 0, u"");
    });
    c.BindEventCallback("mk_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMarketWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MarketRmlModel::title, "title", Tx("Player Market", "Chợ người chơi"));
    SyncField(b, &MarketRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MarketRmlModel::emptyLabel, "empty_label", Tx("No listings.", "Chưa có vật phẩm."));
    SyncField(b, &MarketRmlModel::buyLabel, "buy_label", Tx("Buy", "Mua"));
    SyncField(b, &MarketRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &MarketRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &MarketRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoMarketWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<MarketRowItem> rows;
    if (j.contains("listings") && j["listings"].is_array())
    {
        for (const auto& item : j["listings"])
            rows.push_back({JsonStr(item, "id"), JsonStr(item, "itemName"), JsonStr(item, "priceText"), JsonStr(item, "seller")});
    }
    SyncField(b, &MarketRmlModel::loading, "loading", false);
    SyncField(b, &MarketRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &MarketRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoEscrowWindow& CHnmoEscrowWindow::Instance()
{
    static CHnmoEscrowWindow s_instance;
    return s_instance;
}

void CHnmoEscrowWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoEscrowCommand(0, u"");
}

void CHnmoEscrowWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoEscrowWindow::BindModel(Rml::DataModelConstructor& c, EscrowRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<EscrowRowItem>();
    rowStruct.RegisterMember("summary", &EscrowRowItem::summary);
    rowStruct.RegisterMember("state", &EscrowRowItem::state);
    c.RegisterArray<std::vector<EscrowRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("es_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoEscrowCommand(0, u"");
    });
    c.BindEventCallback("es_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoEscrowWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &EscrowRmlModel::title, "title", Tx("Escrow", "Giao dịch trung gian"));
    SyncField(b, &EscrowRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &EscrowRmlModel::emptyLabel, "empty_label", Tx("No escrow offers.", "Chưa có giao dịch."));
    SyncField(b, &EscrowRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &EscrowRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoEscrowWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<EscrowRowItem> rows;
    if (j.contains("offers") && j["offers"].is_array())
    {
        for (const auto& o : j["offers"])
            rows.push_back({JsonStr(o, "summary"), JsonStr(o, "state")});
    }
    SyncField(b, &EscrowRmlModel::loading, "loading", false);
    SyncField(b, &EscrowRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &EscrowRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoLeftoversWindow& CHnmoLeftoversWindow::Instance()
{
    static CHnmoLeftoversWindow s_instance;
    return s_instance;
}

void CHnmoLeftoversWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoLeftoversCommand(0, u"");
}

void CHnmoLeftoversWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoLeftoversWindow::BindModel(Rml::DataModelConstructor& c, LeftoversRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<LeftoversRowItem>();
    rowStruct.RegisterMember("id", &LeftoversRowItem::id);
    rowStruct.RegisterMember("name", &LeftoversRowItem::name);
    rowStruct.RegisterMember("reason", &LeftoversRowItem::reason);
    c.RegisterArray<std::vector<LeftoversRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("claim_all_label", &model.claimAllLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("lo_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::u16string id = Utf8ToU16(args[0].Get<Rml::String>());
            SocketClient->ToGameServer()->SendHnmoLeftoversCommand(1, id.c_str());
        }
    });
    c.BindEventCallback("lo_claim_all", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoLeftoversCommand(2, u"");
    });
    c.BindEventCallback("lo_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoLeftoversWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &LeftoversRmlModel::title, "title", Tx("Leftovers", "Vật phẩm chờ nhận"));
    SyncField(b, &LeftoversRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &LeftoversRmlModel::emptyLabel, "empty_label", Tx("No leftover items.", "Không có vật phẩm."));
    SyncField(b, &LeftoversRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &LeftoversRmlModel::claimAllLabel, "claim_all_label", Tx("Claim All", "Nhận tất cả"));
    SyncField(b, &LeftoversRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoLeftoversWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<LeftoversRowItem> rows;
    if (j.contains("items") && j["items"].is_array())
    {
        for (const auto& item : j["items"])
            rows.push_back({JsonStr(item, "id"), JsonStr(item, "name"), JsonStr(item, "reason")});
    }
    SyncField(b, &LeftoversRmlModel::loading, "loading", false);
    SyncField(b, &LeftoversRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &LeftoversRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoGiftBoxWindow& CHnmoGiftBoxWindow::Instance()
{
    static CHnmoGiftBoxWindow s_instance;
    return s_instance;
}

void CHnmoGiftBoxWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoGiftBoxRequest(0, u"");
}

void CHnmoGiftBoxWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoGiftBoxWindow::BindModel(Rml::DataModelConstructor& c, GiftBoxRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<GiftBoxRowItem>();
    rowStruct.RegisterMember("id", &GiftBoxRowItem::id);
    rowStruct.RegisterMember("title", &GiftBoxRowItem::title);
    rowStruct.RegisterMember("reward", &GiftBoxRowItem::reward);
    c.RegisterArray<std::vector<GiftBoxRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("gb_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (SocketClient != nullptr && !args.empty())
        {
            const std::u16string id = Utf8ToU16(args[0].Get<Rml::String>());
            SocketClient->ToGameServer()->SendHnmoGiftBoxRequest(1, id.c_str());
        }
    });
    c.BindEventCallback("gb_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoGiftBoxRequest(0, u"");
    });
    c.BindEventCallback("gb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoGiftBoxWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &GiftBoxRmlModel::title, "title", Tx("Gift Box", "Hộp quà"));
    SyncField(b, &GiftBoxRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &GiftBoxRmlModel::emptyLabel, "empty_label", Tx("No gifts waiting.", "Không có quà."));
    SyncField(b, &GiftBoxRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &GiftBoxRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &GiftBoxRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoGiftBoxWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<GiftBoxRowItem> rows;
    if (j.contains("gifts") && j["gifts"].is_array())
    {
        for (const auto& g : j["gifts"])
            rows.push_back({JsonStr(g, "id"), JsonStr(g, vi ? "titleVi" : "titleEn", JsonStr(g, "titleEn")), JsonStr(g, "summary")});
    }
    SyncField(b, &GiftBoxRmlModel::loading, "loading", false);
    SyncField(b, &GiftBoxRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &GiftBoxRmlModel::rows, "rows", std::move(rows));
    return true;
}
} // namespace mu::ui::hnmo
