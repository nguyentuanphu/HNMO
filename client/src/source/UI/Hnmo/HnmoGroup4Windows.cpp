#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoMoneyAnswer.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <cmath>
#include <cstdlib>
#include <iterator>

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
    Refresh();
}

void CHnmoJewelBankWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoJewelBankWindow::Send(const JewelBankCommand& command)
{
    // One command at a time: the rows and slots on the screen are old until its answer comes.
    SyncField(m_View.Binder(), &JewelBankRmlModel::ready, "ready", false);
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(command);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoJewelBankCommand(command.action, command.slot, command.amount,
                                                               Utf8ToU16(command.key).c_str());
}

const JewelBankRowItem* CHnmoJewelBankWindow::FindRow(const std::string& key) const
{
    const auto& model = m_View.GetModel();
    if (!model.ready)
        return nullptr;
    const auto row = std::find_if(model.rows.begin(), model.rows.end(), [&key](const auto& item) { return item.key == key; });
    return row == model.rows.end() ? nullptr : &*row;
}

void CHnmoJewelBankWindow::Refresh()
{
    Send({JewelBankCommand::Request});
}

void CHnmoJewelBankWindow::Deposit(const std::string& key)
{
    const auto* row = FindRow(key);
    if (row != nullptr && row->bagSlot >= 0)
        Send({JewelBankCommand::DepositSlot, static_cast<std::uint8_t>(row->bagSlot), 1, key});
}

void CHnmoJewelBankWindow::DepositAll()
{
    if (m_View.GetModel().ready && m_View.GetModel().canDepositAll)
        Send({JewelBankCommand::DepositAll});
}

void CHnmoJewelBankWindow::Withdraw(const std::string& key, bool bound)
{
    const auto* row = FindRow(key);
    if (row == nullptr || !(bound ? row->canWithdrawBound : row->canWithdraw))
        return;
    const auto amount = TypedNumber(m_View.GetModel().amountInput, 1, kMostAtOnce);
    if (!amount)
    {
        SyncField(m_View.Binder(), &JewelBankRmlModel::statusText, "status_text",
                  Rml::String(Fill(Tx("Enter an amount from 1 to %s.", "Hãy nhập số lượng từ 1 đến %s."),
                                   {std::to_string(kMostAtOnce)})));
        return;
    }
    Send({JewelBankCommand::Withdraw, 0, static_cast<std::uint32_t>(*amount), bound ? row->boundKey : row->key});
}

void CHnmoJewelBankWindow::ClearMaster()
{
    if (m_View.GetModel().ready && m_View.GetModel().canClearMaster)
        Send({JewelBankCommand::ClearMaster});
}

void CHnmoJewelBankWindow::BindModel(Rml::DataModelConstructor& c, JewelBankRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<JewelBankRowItem>();
    rowStruct.RegisterMember("key", &JewelBankRowItem::key);
    rowStruct.RegisterMember("name", &JewelBankRowItem::name);
    rowStruct.RegisterMember("balance", &JewelBankRowItem::balance);
    rowStruct.RegisterMember("bound_balance", &JewelBankRowItem::boundBalance);
    rowStruct.RegisterMember("deposit_label", &JewelBankRowItem::depositLabel);
    rowStruct.RegisterMember("bag_slot", &JewelBankRowItem::bagSlot);
    rowStruct.RegisterMember("can_withdraw", &JewelBankRowItem::canWithdraw);
    rowStruct.RegisterMember("can_withdraw_bound", &JewelBankRowItem::canWithdrawBound);
    c.RegisterArray<std::vector<JewelBankRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("ready", &model.ready);
    c.Bind("is_off", &model.isOff);
    c.Bind("has_rows", &model.hasRows);
    c.Bind("can_deposit_all", &model.canDepositAll);
    c.Bind("offers_master", &model.offersMaster);
    c.Bind("can_clear_master", &model.canClearMaster);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("fee_text", &model.feeText);
    c.Bind("amount_label", &model.amountLabel);
    c.Bind("amount_input", &model.amountInput);
    c.Bind("deposit_all_label", &model.depositAllLabel);
    c.Bind("withdraw_label", &model.withdrawLabel);
    c.Bind("withdraw_bound_label", &model.withdrawBoundLabel);
    c.Bind("master_head", &model.masterHead);
    c.Bind("master_text", &model.masterText);
    c.Bind("clear_master_label", &model.clearMasterLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("jb_deposit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Deposit(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("jb_withdraw", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Withdraw(args[0].Get<Rml::String>(), false);
    });
    c.BindEventCallback("jb_withdraw_bound", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Withdraw(args[0].Get<Rml::String>(), true);
    });
    c.BindEventCallback("jb_deposit_all", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { DepositAll(); });
    c.BindEventCallback("jb_clear_master", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ClearMaster(); });
    c.BindEventCallback("jb_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("jb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoJewelBankWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &JewelBankRmlModel::title, "title", Tx("Jewel Bank", "Ngân hàng ngọc"));
    SyncField(b, &JewelBankRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &JewelBankRmlModel::offLabel, "off_label",
              Tx("The jewel bank is off on this server.", "Ngân hàng ngọc đang tắt trên máy chủ này."));
    SyncField(b, &JewelBankRmlModel::amountLabel, "amount_label", Tx("Jewels to withdraw at once:", "Số ngọc rút mỗi lần:"));
    SyncField(b, &JewelBankRmlModel::withdrawLabel, "withdraw_label", Tx("Withdraw", "Rút"));
    SyncField(b, &JewelBankRmlModel::withdrawBoundLabel, "withdraw_bound_label", Tx("Withdraw bound", "Rút ngọc khóa"));
    SyncField(b, &JewelBankRmlModel::masterHead, "master_head", Tx("Clear the master skills", "Tẩy điểm kỹ năng Master"));
    SyncField(b, &JewelBankRmlModel::clearMasterLabel, "clear_master_label", Tx("Clear", "Tẩy điểm"));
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

    MoneyAnswer read;
    const bool enabled = read.Flag(j, "enabled");
    std::vector<JewelBankRowItem> rows;
    std::string fees, masterText;
    std::size_t inBag = 0, boundInBag = 0;
    bool offersMaster = false;
    std::int64_t spentPoints = 0;
    if (enabled)
    {
        struct BagJewel
        {
            int slot;
            std::string key;
            bool bound;
        };
        std::vector<BagJewel> bag;
        for (const auto& jewel : read.List(j, "bagJewels"))
        {
            bag.push_back({static_cast<int>(read.Number(jewel, "slot")), read.Text(jewel, "key"), read.Flag(jewel, "bound")});
            boundInBag += bag.back().bound ? 1 : 0;
        }
        inBag = bag.size();
        for (const auto& jewel : read.List(j, "jewels"))
        {
            JewelBankRowItem row;
            row.key = read.Text(jewel, "key");
            row.boundKey = read.Text(jewel, "boundKey");
            row.name = read.Both(jewel, "name");
            const std::int64_t balance = read.Number(jewel, "balance");
            const std::int64_t bound = read.Number(jewel, "boundBalance");
            const std::string most = " / " + Grouped(read.Number(jewel, "maxCapacity"));
            row.balance = Tx("In the bank: ", "Trong kho: ") + Grouped(balance) + most;
            row.boundBalance = bound > 0 ? Tx("Bound: ", "Đã khóa: ") + Grouped(bound) + most : std::string();
            row.canWithdraw = balance > 0;
            row.canWithdrawBound = bound > 0;
            // Free jewels go first; a bound one says so, because it goes to the bound balance.
            row.depositLabel = Tx("Deposit 1", "Gửi 1");
            for (const auto& own : bag)
            {
                if (own.key != row.key || (row.bagSlot >= 0 && own.bound))
                    continue;
                row.bagSlot = own.slot;
                row.depositLabel = own.bound ? Tx("Deposit 1 (bound)", "Gửi 1 (đã khóa)") : Tx("Deposit 1", "Gửi 1");
                if (!own.bound)
                    break;
            }
            if (read.Flag(jewel, "enabled"))
                rows.push_back(std::move(row));
        }
        const auto& rules = read.Object(j, "rules");
        fees = Fill(Tx("Deposit fee: %s Zen. Withdrawal fee: %s Zen.", "Phí gửi: %s Zen. Phí rút: %s Zen."),
                    {Grouped(read.Number(rules, "depositZenFee")), Grouped(read.Number(rules, "withdrawZenFee"))});
        const auto& master = read.Object(j, "master");
        spentPoints = read.Number(master, "spentPoints");
        const std::int64_t coins = read.Number(rules, "clearMasterCoins");
        std::string cost = Grouped(read.Number(rules, "clearMasterZen")) + " Zen";
        if (coins > 0)
            cost += " + " + Grouped(coins) + " " + read.Text(rules, "clearMasterCoinType");
        masterText = Fill(Tx("Spent: %s. Free: %s. Price: %s.", "Đã cộng: %s. Chưa cộng: %s. Phí: %s."),
                          {Grouped(spentPoints), Grouped(read.Number(master, "freePoints")), cost});
        offersMaster = read.Flag(rules, "allowClearMasterSkills");
    }

    const bool readable = read.Readable();
    if (!readable)
        rows.clear();
    const std::string all = boundInBag > 0
                                ? Fill(Tx("Deposit all jewels of the bag (%s, %s bound)", "Gửi mọi ngọc trong túi (%s, %s đã khóa)"),
                                       {std::to_string(inBag), std::to_string(boundInBag)})
                                : Fill(Tx("Deposit all jewels of the bag (%s)", "Gửi mọi ngọc trong túi (%s)"), {std::to_string(inBag)});
    SyncField(b, &JewelBankRmlModel::loading, "loading", false);
    SyncField(b, &JewelBankRmlModel::ready, "ready", readable && enabled);
    SyncField(b, &JewelBankRmlModel::isOff, "is_off", readable && !enabled);
    SyncField(b, &JewelBankRmlModel::hasRows, "has_rows", !rows.empty());
    SyncField(b, &JewelBankRmlModel::canDepositAll, "can_deposit_all", readable && inBag > 0);
    SyncField(b, &JewelBankRmlModel::offersMaster, "offers_master", readable && offersMaster);
    SyncField(b, &JewelBankRmlModel::canClearMaster, "can_clear_master", readable && offersMaster && spentPoints > 0);
    SyncField(b, &JewelBankRmlModel::feeText, "fee_text", Rml::String(readable ? fees : ""));
    SyncField(b, &JewelBankRmlModel::masterText, "master_text", Rml::String(masterText));
    SyncField(b, &JewelBankRmlModel::depositAllLabel, "deposit_all_label", Rml::String(all));
    SyncField(b, &JewelBankRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &JewelBankRmlModel::statusText, "status_text", readable ? EventText(j) : UnreadableAnswer());
    return true;
}

namespace
{
// The market's currencies by their number on the server (MarketCurrency).
constexpr const char* kMarketCurrencies[] = {"Zen", "WCoinC", "WCoinP", "GoblinPoints"};

std::string MarketAmount(std::int64_t amount, int currency)
{
    return Grouped(amount) + " " + (currency == 0 ? std::string("Zen") : CoinName(kMarketCurrencies[currency]));
}

std::string MarketCurrencyName(int currency)
{
    return currency < 0 ? Tx("All", "Tất cả") : currency == 0 ? "Zen" : CoinName(kMarketCurrencies[currency]);
}

// The next allowed currency after this one; back to the first at the end.
int NextCurrency(const std::vector<int>& allowed, int current, int first)
{
    const auto next = std::upper_bound(allowed.begin(), allowed.end(), current);
    return next == allowed.end() ? first : *next;
}
} // namespace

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
    Refresh();
}

void CHnmoMarketWindow::Close()
{
    m_Open = false;
    m_BuyingId.clear();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMarketWindow::Send(const MarketCommand& command)
{
    // One command at a time: the listings and slots on the screen are old until its answer comes.
    SyncField(m_View.Binder(), &MarketRmlModel::ready, "ready", false);
    m_BuyingId.clear();
    ShowRows();
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(command);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMarketCommand(command.action, command.slot, command.currency, command.price,
                                                            Utf8ToU16(command.listingId).c_str());
}

const CHnmoMarketWindow::Listing* CHnmoMarketWindow::FindListing(const std::string& id) const
{
    const auto listing = std::find_if(m_Listings.begin(), m_Listings.end(), [&id](const Listing& entry) { return entry.id == id; });
    return listing == m_Listings.end() ? nullptr : &*listing;
}

void CHnmoMarketWindow::Refresh()
{
    Send({HnmoMarketActionType::Request});
}

void CHnmoMarketWindow::ShowTab(Tab tab)
{
    m_Tab = tab;
    m_BuyingId.clear();
    ShowRows();
}

void CHnmoMarketWindow::NextFilter()
{
    m_Filter = NextCurrency(m_Currencies, m_Filter, -1);
    ShowRows();
}

void CHnmoMarketWindow::NextSellCurrency()
{
    if (!m_Currencies.empty())
        m_SellCurrency = NextCurrency(m_Currencies, m_SellCurrency, m_Currencies.front());
    ShowRows();
}

void CHnmoMarketWindow::TextChanged()
{
    ShowRows();
}

void CHnmoMarketWindow::Press(const std::string& listingId)
{
    const Listing* listing = FindListing(listingId);
    if (!IsReady() || listing == nullptr)
        return;
    if (listing->mine)
    {
        Send({HnmoMarketActionType::Cancel, 0, 0, 0, listing->id});
    }
    else if (m_CanBuy)
    {
        m_BuyingId = listing->id;
        ShowRows();
    }
}

void CHnmoMarketWindow::Confirm()
{
    const Listing* listing = FindListing(m_BuyingId);
    if (IsReady() && m_CanBuy && listing != nullptr && !listing->mine)
        Send({HnmoMarketActionType::Buy, 0, 0, 0, listing->id});
}

void CHnmoMarketWindow::Back()
{
    m_BuyingId.clear();
    ShowRows();
}

void CHnmoMarketWindow::Claim()
{
    if (IsReady() && m_View.GetModel().hasClaim)
        Send({HnmoMarketActionType::Claim});
}

void CHnmoMarketWindow::PayAccess(bool selling)
{
    const auto& model = m_View.GetModel();
    if (IsReady() && (selling ? model.offersSelling : model.offersBuying))
        Send({selling ? HnmoMarketActionType::PayAccess : HnmoMarketActionType::PayBuyerAccess});
}

void CHnmoMarketWindow::ChooseItem(int slot)
{
    m_ChosenSlot = slot;
    ShowRows();
}

void CHnmoMarketWindow::List()
{
    const auto price = TypedNumber(m_View.GetModel().priceInput, 1, kHighestPrice);
    if (!IsReady() || !m_View.GetModel().canList || !price)
        return;
    const MarketCommand command{HnmoMarketActionType::List, static_cast<std::uint8_t>(m_ChosenSlot),
                                static_cast<std::uint8_t>(m_SellCurrency), static_cast<std::uint32_t>(*price)};
    m_ChosenSlot = -1;
    Send(command);
}

void CHnmoMarketWindow::BindModel(Rml::DataModelConstructor& c, MarketRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MarketRowItem>();
    rowStruct.RegisterMember("id", &MarketRowItem::id);
    rowStruct.RegisterMember("name", &MarketRowItem::name);
    rowStruct.RegisterMember("price", &MarketRowItem::price);
    rowStruct.RegisterMember("details", &MarketRowItem::details);
    rowStruct.RegisterMember("button", &MarketRowItem::button);
    rowStruct.RegisterMember("enabled", &MarketRowItem::enabled);
    c.RegisterArray<std::vector<MarketRowItem>>();
    auto bagStruct = c.RegisterStruct<MarketBagRowItem>();
    bagStruct.RegisterMember("slot", &MarketBagRowItem::slot);
    bagStruct.RegisterMember("name", &MarketBagRowItem::name);
    bagStruct.RegisterMember("selected", &MarketBagRowItem::selected);
    c.RegisterArray<std::vector<MarketBagRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("ready", &model.ready);
    c.Bind("is_off", &model.isOff);
    c.Bind("is_browse", &model.isBrowse);
    c.Bind("is_sell", &model.isSell);
    c.Bind("is_mine", &model.isMine);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("has_access_bar", &model.hasAccessBar);
    c.Bind("offers_selling", &model.offersSelling);
    c.Bind("offers_buying", &model.offersBuying);
    c.Bind("has_claim", &model.hasClaim);
    c.Bind("confirming", &model.confirming);
    c.Bind("can_list", &model.canList);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("browse_tab", &model.browseTab);
    c.Bind("sell_tab", &model.sellTab);
    c.Bind("mine_tab", &model.mineTab);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("search_label", &model.searchLabel);
    c.Bind("search_input", &model.searchInput);
    c.Bind("currency_label", &model.currencyLabel);
    c.Bind("access_text", &model.accessText);
    c.Bind("pay_selling_label", &model.paySellingLabel);
    c.Bind("pay_buying_label", &model.payBuyingLabel);
    c.Bind("claim_text", &model.claimText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("confirm_text", &model.confirmText);
    c.Bind("confirm_label", &model.confirmLabel);
    c.Bind("back_label", &model.backLabel);
    c.Bind("price_label", &model.priceLabel);
    c.Bind("price_input", &model.priceInput);
    c.Bind("sell_currency_label", &model.sellCurrencyLabel);
    c.Bind("preview_text", &model.previewText);
    c.Bind("list_label", &model.listLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);
    c.Bind("bag", &model.bag);

    c.BindEventCallback("mk_press", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Press(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("mk_choose", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            ChooseItem(args[0].Get<int>(-1));
    });
    c.BindEventCallback("mk_browse", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::Browse); });
    c.BindEventCallback("mk_sell", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::Sell); });
    c.BindEventCallback("mk_mine", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::Mine); });
    c.BindEventCallback("mk_filter", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextFilter(); });
    c.BindEventCallback("mk_typed", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { TextChanged(); });
    c.BindEventCallback("mk_confirm", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Confirm(); });
    c.BindEventCallback("mk_back", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Back(); });
    c.BindEventCallback("mk_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Claim(); });
    c.BindEventCallback("mk_pay_selling", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { PayAccess(true); });
    c.BindEventCallback("mk_pay_buying", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { PayAccess(false); });
    c.BindEventCallback("mk_currency", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextSellCurrency(); });
    c.BindEventCallback("mk_list", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { List(); });
    c.BindEventCallback("mk_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("mk_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMarketWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MarketRmlModel::title, "title", Tx("Player Market", "Chợ người chơi"));
    SyncField(b, &MarketRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &MarketRmlModel::offLabel, "off_label", Tx("The player market is off on this server.", "Chợ người chơi đang tắt trên máy chủ này."));
    SyncField(b, &MarketRmlModel::browseTab, "browse_tab", Tx("Buy", "Mua"));
    SyncField(b, &MarketRmlModel::sellTab, "sell_tab", Tx("Sell", "Bán"));
    SyncField(b, &MarketRmlModel::mineTab, "mine_tab", Tx("Mine", "Của tôi"));
    SyncField(b, &MarketRmlModel::searchLabel, "search_label", Tx("Search:", "Tìm:"));
    SyncField(b, &MarketRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &MarketRmlModel::confirmLabel, "confirm_label", Tx("Buy now", "Mua ngay"));
    SyncField(b, &MarketRmlModel::backLabel, "back_label", Tx("Back", "Quay lại"));
    SyncField(b, &MarketRmlModel::priceLabel, "price_label", Tx("Price:", "Giá:"));
    SyncField(b, &MarketRmlModel::listLabel, "list_label", Tx("List item", "Đăng bán"));
    SyncField(b, &MarketRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &MarketRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

// The rows of the chosen tab from the last answer; without a readable one there are none.
void CHnmoMarketWindow::ShowRows()
{
    auto& b = m_View.Binder();
    const auto& model = m_View.GetModel();
    std::vector<MarketRowItem> rows;
    const std::string search = Rml::StringUtilities::ToLower(model.searchInput);
    for (const Listing& listing : m_Listings)
    {
        const bool shown = m_Tab == Tab::Mine ? listing.mine
                                              : m_Tab == Tab::Browse && (m_Filter < 0 || listing.currency == m_Filter)
                                                    && (Rml::StringUtilities::ToLower(listing.name).find(search) != std::string::npos
                                                        || Rml::StringUtilities::ToLower(listing.seller).find(search) != std::string::npos);
        if (!shown)
            continue;
        rows.push_back({listing.id, listing.name, MarketAmount(listing.price, listing.currency),
                        Fill(Tx("Seller: %s. Until %s.", "Người bán: %s. Đến %s."), {listing.seller, LocalTimeOf(listing.expiresAt)}),
                        listing.mine ? Tx("Take back", "Hủy bán") : Tx("Buy", "Mua"), model.ready && (listing.mine || m_CanBuy)});
    }
    std::vector<MarketBagRowItem> bag;
    std::string chosen;
    for (const BagItem& item : m_Bag)
    {
        bag.push_back({item.slot, item.name, item.slot == m_ChosenSlot});
        if (item.slot == m_ChosenSlot)
            chosen = item.name;
    }

    const Listing* buying = FindListing(m_BuyingId);
    const std::string confirm = buying == nullptr ? std::string()
                                                  : Fill(Tx("Buy %s for %s from %s?", "Mua %s với giá %s của %s?"),
                                                         {buying->name, MarketAmount(buying->price, buying->currency), buying->seller});
    const auto price = TypedNumber(model.priceInput, 1, kHighestPrice);
    std::string preview;
    if (chosen.empty())
        preview = Tx("Choose an item of your bag.", "Hãy chọn một vật phẩm trong túi.");
    else if (!price)
        preview = Fill(Tx("Enter a price from 1 to %s.", "Hãy nhập giá từ 1 đến %s."), {Grouped(kHighestPrice)});
    else
    {
        // As the server counts it (MarketEngine.CalculateFee).
        const auto fee = static_cast<std::int64_t>(std::floor(static_cast<double>(*price) * (std::min(m_FeePercent, 50.0) / 100.0)));
        preview = Fill(Tx("%s: you get %s when it is sold (fee %s). Listing costs %s Zen.",
                          "%s: bạn nhận %s khi bán được (phí %s). Phí đăng bán %s Zen."),
                       {chosen, MarketAmount(*price - fee, m_SellCurrency), Grouped(fee), Grouped(m_ListingFee)});
    }

    SyncField(b, &MarketRmlModel::isBrowse, "is_browse", m_Tab == Tab::Browse);
    SyncField(b, &MarketRmlModel::isSell, "is_sell", m_Tab == Tab::Sell);
    SyncField(b, &MarketRmlModel::isMine, "is_mine", m_Tab == Tab::Mine);
    SyncField(b, &MarketRmlModel::isEmpty, "is_empty", m_Tab == Tab::Sell ? bag.empty() : rows.empty());
    SyncField(b, &MarketRmlModel::emptyLabel, "empty_label", m_Tab == Tab::Sell ? Tx("No item of your bag can be sold here.", "Không có vật phẩm nào trong túi bán được ở đây.")
                             : m_Tab == Tab::Mine ? Tx("You sell nothing now.", "Bạn chưa đăng bán vật phẩm nào.")
                                                  : Tx("No listings.", "Chưa có vật phẩm."));
    SyncField(b, &MarketRmlModel::confirming, "confirming", buying != nullptr);
    SyncField(b, &MarketRmlModel::confirmText, "confirm_text", Rml::String(confirm));
    SyncField(b, &MarketRmlModel::currencyLabel, "currency_label", Rml::String(MarketCurrencyName(m_Filter)));
    SyncField(b, &MarketRmlModel::sellCurrencyLabel, "sell_currency_label", Rml::String(MarketCurrencyName(m_SellCurrency)));
    SyncField(b, &MarketRmlModel::previewText, "preview_text", Rml::String(preview));
    SyncField(b, &MarketRmlModel::canList, "can_list", m_CanSell && !m_Currencies.empty() && !chosen.empty() && price.has_value());
    SyncField(b, &MarketRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &MarketRmlModel::bag, "bag", std::move(bag));
}

bool CHnmoMarketWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    MoneyAnswer read;
    const bool enabled = read.Flag(j, "enabled");
    // Skill, luck and options are part of what is bought, so they have to be readable too.
    const auto itemName = [&read](const nlohmann::json& item) {
        std::string name = read.Both(item, "Name");
        if (const auto level = read.Number(item, "Level"); level > 0)
            name += " +" + std::to_string(level);
        if (read.Flag(item, "Skill"))
            name += Tx(" +Skill", " +Kỹ năng");
        if (read.Flag(item, "Luck"))
            name += Tx(" +Luck", " +May mắn");
        if (const auto option = read.Number(item, "OptionLevel"); option > 0)
            name += " +" + std::to_string(option * 4);
        if (read.Number(item, "ExcellentOptions") > 0)
            name += Tx(" (Excellent)", " (Hoàn hảo)");
        return name;
    };
    m_Listings.clear();
    m_Bag.clear();
    m_Currencies.clear();
    m_BuyingId.clear();
    m_CanBuy = m_CanSell = false;
    bool offersSelling = false, offersBuying = false;
    std::int64_t waitingItems = 0, waitingZen = 0, sellingFee = 0, buyingFee = 0;
    std::string coin;
    if (enabled)
    {
        const auto& rules = read.Object(j, "rules");
        const char* const allowed[] = {"allowZen", "allowWCoinC", "allowWCoinP", "allowGoblinPoints"};
        for (int currency = 0; currency < 4; ++currency)
        {
            if (read.Flag(rules, allowed[currency]))
                m_Currencies.push_back(currency);
        }
        m_FeePercent = read.Percent(rules, "feePercent");
        m_ListingFee = read.Number(rules, "listingZenFee");
        sellingFee = read.Number(rules, "accessFee");
        buyingFee = read.Number(rules, "buyerAccessFee");
        coin = CoinName(read.Text(rules, "accessCoin"));
        // Who paid for selling may buy too.
        m_CanSell = read.Flag(j, "accessPaid") || sellingFee == 0;
        m_CanBuy = read.Flag(j, "buyerAccessPaid") || buyingFee == 0 || m_CanSell;
        offersSelling = !m_CanSell;
        offersBuying = !m_CanBuy;
        for (const auto& entry : read.List(j, "listings"))
        {
            Listing listing;
            listing.id = read.Text(entry, "id");
            listing.name = itemName(read.Object(entry, "item"));
            listing.seller = read.Text(entry, "sellerName");
            listing.currency = static_cast<int>(read.Number(entry, "currencyCode"));
            listing.price = read.Number(entry, "price", 1);
            listing.expiresAt = read.Number(entry, "expiresAt", 1);
            listing.mine = read.Flag(entry, "isMine");
            // The number and the name have to mean the same currency.
            if (listing.currency > 3 || read.Text(entry, "currency") != kMarketCurrencies[listing.currency])
            {
                read.Refuse();
                break;
            }
            m_Listings.push_back(std::move(listing));
        }
        for (const auto& entry : read.List(j, "bagItems"))
        {
            BagItem item{static_cast<int>(read.Number(entry, "slot")), read.Both(entry, "name")};
            if (const auto level = read.Number(entry, "level"); level > 0)
                item.name += " +" + std::to_string(level);
            if (!read.Flag(entry, "banned"))
                m_Bag.push_back(std::move(item));
        }
        waitingItems = static_cast<std::int64_t>(read.List(j, "deliveries").size());
        waitingZen = read.Number(j, "pendingZen");
    }

    const bool readable = read.Readable();
    if (!readable)
    {
        m_Listings.clear();
        m_Bag.clear();
    }
    if (std::none_of(m_Bag.begin(), m_Bag.end(), [this](const BagItem& item) { return item.slot == m_ChosenSlot; }))
        m_ChosenSlot = -1;
    if (std::find(m_Currencies.begin(), m_Currencies.end(), m_SellCurrency) == m_Currencies.end())
        m_SellCurrency = m_Currencies.empty() ? 0 : m_Currencies.front();
    if (m_Filter >= 0 && std::find(m_Currencies.begin(), m_Currencies.end(), m_Filter) == m_Currencies.end())
        m_Filter = -1;

    const bool works = readable && enabled;
    SyncField(b, &MarketRmlModel::loading, "loading", false);
    SyncField(b, &MarketRmlModel::ready, "ready", works);
    SyncField(b, &MarketRmlModel::isOff, "is_off", readable && !enabled);
    SyncField(b, &MarketRmlModel::offersSelling, "offers_selling", works && offersSelling);
    SyncField(b, &MarketRmlModel::offersBuying, "offers_buying", works && offersBuying);
    SyncField(b, &MarketRmlModel::hasAccessBar, "has_access_bar", works && (offersSelling || offersBuying));
    SyncField(b, &MarketRmlModel::accessText, "access_text", offersBuying ? Tx("Pay once to use this market.", "Trả phí một lần để dùng chợ này.")
                               : Tx("Pay once to sell here.", "Trả phí một lần để bán ở đây."));
    SyncField(b, &MarketRmlModel::paySellingLabel, "pay_selling_label", Rml::String(Fill(Tx("Sell and buy: %s", "Bán và mua: %s"), {Grouped(sellingFee) + " " + coin})));
    SyncField(b, &MarketRmlModel::payBuyingLabel, "pay_buying_label", Rml::String(Fill(Tx("Buy only: %s", "Chỉ mua: %s"), {Grouped(buyingFee) + " " + coin})));
    SyncField(b, &MarketRmlModel::hasClaim, "has_claim", works && (waitingItems > 0 || waitingZen > 0));
    SyncField(b, &MarketRmlModel::claimText, "claim_text", Rml::String(Fill(Tx("Waiting for you: %s items, %s Zen.", "Đang chờ bạn nhận: %s vật phẩm, %s Zen."),
                               {Grouped(waitingItems), Grouped(waitingZen)})));
    SyncField(b, &MarketRmlModel::statusText, "status_text", readable ? EventText(j) : UnreadableAnswer());
    ShowRows();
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
    Refresh();
}

void CHnmoLeftoversWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoLeftoversWindow::Send(const IdCommand& command)
{
    // One command at a time: what the rows say about the bag is old until its answer comes.
    SyncField(m_View.Binder(), &LeftoversRmlModel::ready, "ready", false);
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(command);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoLeftoversCommand(command.action, Utf8ToU16(command.id).c_str());
}

void CHnmoLeftoversWindow::Refresh()
{
    Send({Request});
}

void CHnmoLeftoversWindow::BindModel(Rml::DataModelConstructor& c, LeftoversRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<LeftoversRowItem>();
    rowStruct.RegisterMember("id", &LeftoversRowItem::id);
    rowStruct.RegisterMember("action", &LeftoversRowItem::action);
    rowStruct.RegisterMember("name", &LeftoversRowItem::name);
    rowStruct.RegisterMember("needs", &LeftoversRowItem::needs);
    rowStruct.RegisterMember("reason", &LeftoversRowItem::reason);
    rowStruct.RegisterMember("button", &LeftoversRowItem::button);
    rowStruct.RegisterMember("enabled", &LeftoversRowItem::enabled);
    c.RegisterArray<std::vector<LeftoversRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("ready", &model.ready);
    c.Bind("is_off", &model.isOff);
    c.Bind("is_combine", &model.isCombine);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("combine_tab", &model.combineTab);
    c.Bind("exchange_tab", &model.exchangeTab);
    c.Bind("cap_text", &model.capText);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("lo_act", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() == 2)
            Act(args[0].Get<int>(0), args[1].Get<Rml::String>());
    });
    c.BindEventCallback("lo_combine_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(true); });
    c.BindEventCallback("lo_exchange_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(false); });
    c.BindEventCallback("lo_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("lo_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoLeftoversWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &LeftoversRmlModel::title, "title", Tx("Leftovers", "Đổi đồ dư"));
    SyncField(b, &LeftoversRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &LeftoversRmlModel::offLabel, "off_label", Tx("Combining leftovers is off on this server.", "Đổi đồ dư đang tắt trên máy chủ này."));
    SyncField(b, &LeftoversRmlModel::combineTab, "combine_tab", Tx("Boxes", "Nâng hộp"));
    SyncField(b, &LeftoversRmlModel::exchangeTab, "exchange_tab", Tx("Exchange", "Đổi đồ"));
    SyncField(b, &LeftoversRmlModel::emptyLabel, "empty_label", Tx("Nothing is offered here.", "Chưa có gì để đổi."));
    SyncField(b, &LeftoversRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &LeftoversRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

void CHnmoLeftoversWindow::Act(int action, const std::string& id)
{
    const auto row = std::find_if(m_Rows.begin(), m_Rows.end(),
                                  [&](const LeftoversRowItem& item) { return item.action == action && item.id == id; });
    if (m_View.GetModel().ready && row != m_Rows.end() && row->enabled)
        Send({static_cast<std::uint8_t>(action), id});
}

void CHnmoLeftoversWindow::ShowTab(bool combine)
{
    SyncField(m_View.Binder(), &LeftoversRmlModel::isCombine, "is_combine", combine);
    ShowRows();
}

void CHnmoLeftoversWindow::ShowRows()
{
    auto& b = m_View.Binder();
    std::vector<LeftoversRowItem> rows;
    const int shown = m_View.GetModel().isCombine ? Combine : Exchange;
    std::copy_if(m_Rows.begin(), m_Rows.end(), std::back_inserter(rows),
                 [shown](const LeftoversRowItem& item) { return item.action == shown; });
    SyncField(b, &LeftoversRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &LeftoversRmlModel::rows, "rows", std::move(rows));
}

bool CHnmoLeftoversWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    MoneyAnswer read;
    const bool enabled = read.Flag(j, "enabled");
    m_Rows.clear();
    std::string cap;
    if (enabled)
    {
        cap = Fill(Tx("Highest box now: +%s", "Hộp cao nhất hiện nay: +%s"), {std::to_string(read.Number(j, "effectiveMaxBoxLevel"))});
        for (const auto& recipe : read.List(j, "recipes"))
        {
            LeftoversRowItem row;
            row.id = read.Text(recipe, "id");
            row.action = Combine;
            row.name = read.Both(recipe, "name") + " (" + std::to_string(read.Number(recipe, "successRatePercent")) + "%)";
            for (const auto& input : read.List(recipe, "inputs"))
                row.needs += read.Both(input, "name") + " " + std::to_string(read.Number(input, "have")) + "/"
                             + std::to_string(read.Number(input, "count", 1)) + ", ";
            row.needs += Grouped(read.Number(recipe, "zenCost")) + " Zen";
            row.button = Tx("Combine", "Ghép");
            row.enabled = read.Flag(recipe, "canCombine");
            const std::string box = std::to_string(read.Number(recipe, "requiredStageBoxLevel"));
            const std::string reason = JsonStr(recipe, "playerBlockReason");
            row.reason = reason == "recipeDisabled" ? Tx("Switched off by the server.", "Máy chủ đang tắt công thức này.")
                         : reason == "adminCap"     ? Fill(Tx("Box +%s is not allowed on this server.", "Máy chủ chưa cho phép hộp +%s."), {box})
                         : reason == "seasonCap"    ? Fill(Tx("Opens with box +%s of the season.", "Mở khi mùa tới mốc hộp +%s."), {box})
                         : reason == "zen"          ? Tx("Not enough Zen.", "Không đủ Zen.")
                         : reason == "materials"    ? Tx("Materials are missing.", "Thiếu nguyên liệu.")
                         : reason.empty()           ? std::string()
                                                    : Tx("Not possible right now.", "Hiện chưa thể ghép.");
            m_Rows.push_back(std::move(row));
        }
        for (const auto& offer : read.List(j, "offers"))
        {
            LeftoversRowItem row;
            row.id = read.Text(offer, "id");
            row.action = Exchange;
            row.name = read.Both(offer, "name");
            row.needs = Fill(Tx("In your bag: %s/%s", "Trong túi: %s/%s"),
                             {std::to_string(read.Number(offer, "have")), std::to_string(read.Number(offer, "inputCount", 1))});
            row.button = Tx("Exchange", "Đổi");
            row.enabled = read.Flag(offer, "canExchange");
            if (read.Flag(offer, "enabled"))
                m_Rows.push_back(std::move(row));
        }
    }

    const bool readable = read.Readable();
    if (!readable)
        m_Rows.clear();
    SyncField(b, &LeftoversRmlModel::loading, "loading", false);
    SyncField(b, &LeftoversRmlModel::ready, "ready", readable && enabled);
    SyncField(b, &LeftoversRmlModel::isOff, "is_off", readable && !enabled);
    SyncField(b, &LeftoversRmlModel::capText, "cap_text", Rml::String(cap));
    SyncField(b, &LeftoversRmlModel::statusText, "status_text", readable ? NoticeText(j) : UnreadableAnswer());
    ShowRows();
    return true;
}
} // namespace mu::ui::hnmo
