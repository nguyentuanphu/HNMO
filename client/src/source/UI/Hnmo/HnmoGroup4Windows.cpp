#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <cstdlib>

namespace mu::ui::hnmo
{
namespace
{
// What the server says about an entered code; empty for a result this game doesn't know.
std::string GiftCodeResultText(const nlohmann::json& event)
{
    const std::string result = JsonStr(event, "result");
    const nlohmann::json details = event.contains("details") ? event["details"] : nlohmann::json::object();
    const auto number = [&details](const char* key) { return std::to_string(JsonInt(details, key)); };
    if (result == "Ok")
    {
        const std::string reward = event.contains("reward") ? RewardText(event["reward"], true) : std::string();
        std::string text = Fill(Tx("Gift code %s accepted: %s.", "Đã nhận gift code %s: %s."), {JsonStr(event, "code"), reward});
        if (JsonBool(event, "waiting"))
            text += Tx(" Your bag is full: the items wait. Make room, then take them here.",
                       " Túi đồ đã đầy: vật phẩm đang chờ. Hãy dọn chỗ trống rồi nhận tại đây.");
        return text;
    }
    if (result == "Invalid")
        return Fill(Tx("That gift code doesn't exist (%s tries left).", "Gift code không đúng (còn %s lần thử)."),
                    {std::to_string(JsonInt(event, "triesLeft"))});
    if (result == "TooManyTries")
        return Fill(Tx("Too many wrong codes. Try again after %s (your time).",
                       "Bạn đã nhập sai quá nhiều lần. Hãy thử lại sau %s (giờ của bạn)."),
                    {LocalTimeOf(JsonLong(event, "retryAt"))});
    if (result == "Disabled")
        return Tx("This gift code is switched off.", "Gift code này đang tạm khóa.");
    if (result == "NotStarted")
        return Fill(Tx("This gift code works from %s (your time).", "Gift code này dùng được từ %s (giờ của bạn)."),
                    {LocalTimeOf(JsonLong(details, "start"))});
    if (result == "Ended")
        return Tx("This gift code has expired.", "Gift code này đã hết hạn.");
    if (result == "UsedUp")
        return Tx("This gift code has been used up.", "Gift code này đã hết lượt dùng.");
    if (result == "AlreadyUsedAccount")
        return Tx("Your account already used this gift code.", "Tài khoản của bạn đã dùng gift code này rồi.");
    if (result == "AlreadyUsedCharacter")
        return Tx("This character already used this gift code.", "Nhân vật này đã dùng gift code này rồi.");
    if (result == "BatchCodeUsed")
        return Tx("This gift code was already used.", "Gift code này đã được dùng.");
    if (result == "LevelTooLow")
        return Fill(Tx("This gift code needs level %s.", "Gift code này cần cấp %s."), {number("minLevel")});
    if (result == "LevelTooHigh")
        return Fill(Tx("This gift code is for level %s or lower.", "Gift code này dành cho cấp %s trở xuống."),
                    {number("maxLevel")});
    if (result == "ResetsTooLow")
        return Fill(Tx("This gift code needs %s resets.", "Gift code này cần %s lần reset."), {number("minResets")});
    if (result == "ResetsTooHigh")
        return Fill(Tx("This gift code is for characters with %s resets or fewer.",
                       "Gift code này dành cho nhân vật có tối đa %s lần reset."),
                    {number("maxResets")});
    if (result == "WrongClass")
        return Tx("This gift code is not for your class.", "Gift code này không dành cho lớp nhân vật của bạn.");
    if (result == "AlreadyUsedNetwork")
        return Tx("This code was already used from this network.", "Gift code này đã được dùng từ mạng này.");
    if (result == "AlreadyUsedDevice")
        return Tx("This code was already used on this device.", "Gift code này đã được dùng trên thiết bị này.");
    if (result == "NetworkAddressUnknown")
        return Tx("Your network address is unavailable. Reconnect and try again.",
                  "Chưa xác định được địa chỉ mạng. Hãy kết nối lại rồi thử lại.");
    return {};
}

std::string GiftCodeClaimText(const std::string& result)
{
    if (result == "Ok")
        return Tx("The waiting gift code rewards are in your bag.", "Đã nhận phần thưởng gift code đang chờ.");
    if (result == "BagFull")
        return Tx("Your bag is full: the gift code rewards wait. Make room, then take them here.",
                  "Túi đồ đã đầy: phần thưởng gift code đang chờ. Hãy dọn chỗ trống rồi nhận tại đây.");
    return Tx("No gift code rewards are waiting.", "Không có phần thưởng gift code nào đang chờ.");
}
} // namespace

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
            if (code.empty())
                return;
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
    SyncField(b, &GiftCodesRmlModel::introText, "intro_text",
              ShowsCoins() ? Tx("Enter a gift code: the coins go to your account, zen and items to this character.",
                                "Nhập gift code: coin vào tài khoản, zen và vật phẩm vào nhân vật này.")
                           : Tx("Enter a gift code: zen and items go to this character.",
                                "Nhập gift code: zen và vật phẩm vào nhân vật này."));
    SyncField(b, &GiftCodesRmlModel::codePlaceholder, "code_placeholder", Tx("Gift code", "Mã quà"));
    SyncField(b, &GiftCodesRmlModel::enterLabel, "enter_label", Tx("Use code", "Nhập mã"));
    SyncField(b, &GiftCodesRmlModel::owedHead, "owed_head", Tx("Rewards waiting for room in your bag", "Phần thưởng đang chờ chỗ trống trong túi"));
    SyncField(b, &GiftCodesRmlModel::takeLabel, "take_label", Tx("Take", "Nhận"));
    SyncField(b, &GiftCodesRmlModel::recentHead, "recent_head", Tx("Your last codes", "Mã bạn đã dùng gần đây"));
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
    if (j.contains("event") && j["event"].is_object())
    {
        const auto& event = j["event"];
        const std::string type = JsonStr(event, "type");
        const std::string result = JsonStr(event, "result");
        const bool entered = type == "redeem" || type == "command";
        const std::string text = entered ? GiftCodeResultText(event) : type == "claim" || result == "BagFull" ? GiftCodeClaimText(result) : "";
        if (!text.empty())
        {
            SyncField(b, &GiftCodesRmlModel::resultOk, "result_ok", result == "Ok");
            SyncField(b, &GiftCodesRmlModel::resultText, "result_text", Rml::String(text));
        }
        if (entered && result == "Ok")
            SyncField(b, &GiftCodesRmlModel::codeInput, "code_input", Rml::String());
    }
    std::vector<GiftCodeLineItem> owed, recent;
    for (const auto& reward : JsonList(j, "owed"))
        owed.push_back({JsonStr(reward, "code") + " - " + RewardText(reward, false)});
    for (const auto& entry : JsonList(j, "recent"))
    {
        const std::string character = JsonStr(entry, "character");
        recent.push_back({JsonStr(entry, "code") + " - " + LocalTimeOf(JsonLong(entry, "at")) + " - "
                          + (JsonStr(entry, "source") == "website" ? "website: " + character : character)});
    }
    SyncField(b, &GiftCodesRmlModel::hasOwed, "has_owed", !owed.empty());
    SyncField(b, &GiftCodesRmlModel::hasRecent, "has_recent", !recent.empty());
    SyncField(b, &GiftCodesRmlModel::owed, "owed", std::move(owed));
    SyncField(b, &GiftCodesRmlModel::recent, "recent", std::move(recent));
    SyncField(b, &GiftCodesRmlModel::hintText, "hint_text",
              JsonBool(j, "website", true)
                  ? Tx("You can also type /code CODE in the chat, or enter codes on the website's account page.",
                       "Bạn cũng có thể gõ /code MÃ trong khung chat, hoặc nhập mã trên trang tài khoản của website.")
                  : Tx("You can also type /code CODE in the chat.", "Bạn cũng có thể gõ /code MÃ trong khung chat."));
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
} // namespace mu::ui::hnmo
