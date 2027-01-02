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
#include <cstdio>
#include <cstdlib>
#include <iterator>
#include <random>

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
        if (JsonBool(event, "coinsLeftOut"))
            text += Tx(" Coins aren't available right now, so the code's coins weren't given.",
                       " Hiện chưa thể phát coin nên phần coin của mã không được trao.");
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
    if (result == "CoinsNotAvailable")
        return Tx("This gift code gives only coins, and coins aren't available right now. The code wasn't used.",
                  "Gift code này chỉ tặng coin, mà hiện chưa thể phát coin. Mã chưa bị tính là đã dùng.");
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
              Tx("The jewel bank is off on this server.", "Ngân hàng ngọc đang tắt trên server này."));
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
                                ? Fill(Tx("Deposit all (%s, %s bound)", "Gửi hết (%s, %s đã khóa)"),
                                       {std::to_string(inBag), std::to_string(boundInBag)})
                                : Fill(Tx("Deposit all (%s)", "Gửi hết (%s)"), {std::to_string(inBag)});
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

void CHnmoMarketWindow::ResetSession()
{
    if (m_Open)
        Close();
    m_CanBuy = false;
    m_CanSell = false;
    m_Tab = Tab::Browse;
    m_Filter = -1;
    m_SellCurrency = 0;
    m_ChosenSlot = -1;
    m_FeePercent = 0.0;
    m_ListingFee = 0;
    m_BuyingId.clear();
    m_Currencies.clear();
    m_Listings.clear();
    m_Bag.clear();
    auto& b = m_View.Binder();
    SyncField(b, &MarketRmlModel::loading, "loading", true);
    SyncField(b, &MarketRmlModel::ready, "ready", false);
    SyncField(b, &MarketRmlModel::isOff, "is_off", false);
    SyncField(b, &MarketRmlModel::isBrowse, "is_browse", true);
    SyncField(b, &MarketRmlModel::isSell, "is_sell", false);
    SyncField(b, &MarketRmlModel::isMine, "is_mine", false);
    SyncField(b, &MarketRmlModel::isEmpty, "is_empty", true);
    SyncField(b, &MarketRmlModel::hasAccessBar, "has_access_bar", false);
    SyncField(b, &MarketRmlModel::offersSelling, "offers_selling", false);
    SyncField(b, &MarketRmlModel::offersBuying, "offers_buying", false);
    SyncField(b, &MarketRmlModel::hasClaim, "has_claim", false);
    SyncField(b, &MarketRmlModel::confirming, "confirming", false);
    SyncField(b, &MarketRmlModel::canList, "can_list", false);
    SyncField(b, &MarketRmlModel::statusText, "status_text", Rml::String());
    SyncField(b, &MarketRmlModel::searchInput, "search_input", Rml::String());
    SyncField(b, &MarketRmlModel::accessText, "access_text", Rml::String());
    SyncField(b, &MarketRmlModel::claimText, "claim_text", Rml::String());
    SyncField(b, &MarketRmlModel::confirmText, "confirm_text", Rml::String());
    SyncField(b, &MarketRmlModel::priceInput, "price_input", Rml::String());
    SyncField(b, &MarketRmlModel::previewText, "preview_text", Rml::String());
    SyncField(b, &MarketRmlModel::rows, "rows", std::vector<MarketRowItem>{});
    SyncField(b, &MarketRmlModel::bag, "bag", std::vector<MarketBagRowItem>{});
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

void CHnmoMarketWindow::TextChanged(const Rml::String& field, const Rml::String& text)
{
    auto& model = m_View.Binder().GetModel();
    if (field == "search")
        model.searchInput = text;
    else if (field == "price")
        model.priceInput = text;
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
    c.BindEventCallback("mk_typed", [this](Rml::DataModelHandle, Rml::Event& event, const Rml::VariantList& args) {
        if (!args.empty())
            TextChanged(args[0].Get<Rml::String>(), event.GetParameter<Rml::String>("value", ""));
    });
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
    SyncField(b, &MarketRmlModel::offLabel, "off_label", Tx("The player market is off on this server.", "Chợ người chơi đang tắt trên server này."));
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

namespace
{
constexpr const char* kEscrowCurrencies[] = {"Zen",        "WCoinC",        "WCoinP",    "GoblinPoints", "JewelBless", "JewelSoul",
                                             "JewelChaos", "JewelCreation", "JewelLife", "TradeCredit"};
constexpr const char* kEscrowJewels[] = {"JewelBless", "JewelSoul", "JewelChaos", "JewelCreation", "JewelLife"};
constexpr const char* kEscrowStatuses[] = {"Open", "Completed", "Cancelled", "Expired", "Frozen", "ReservedForPayment", "BuyerMarkedPaid", "Disputed"};

// The jewel of a currency (JewelBless) or of a Jewel Bank key (bless); another key of the host's bank as it is.
std::string EscrowJewelName(const std::string& key)
{
    const std::string name = Rml::StringUtilities::ToLower(key);
    const auto is = [&name](const char* jewel) { return name == jewel || name == std::string("jewel") + jewel; };
    return is("bless")      ? Tx("Jewel of Bless", "Ngọc Ước Nguyện")
           : is("soul")     ? Tx("Jewel of Soul", "Ngọc Tâm Linh")
           : is("chaos")    ? Tx("Jewel of Chaos", "Ngọc Hỗn Nguyên")
           : is("creation") ? Tx("Jewel of Creation", "Ngọc Sáng Tạo")
           : is("life")     ? Tx("Jewel of Life", "Ngọc Sinh Mệnh")
                            : key;
}

std::string EscrowCurrencyName(const std::string& currency)
{
    if (currency.empty() || currency == "Zen")
        return currency;
    if (currency == "TradeCredit")
        return Tx("Trade Credit", "Tín dụng giao dịch");
    return currency.starts_with("Jewel") ? EscrowJewelName(currency) : CoinName(currency);
}

std::string EscrowAmount(std::int64_t amount, const std::string& currency)
{
    return Grouped(amount) + " " + EscrowCurrencyName(currency);
}

std::string EscrowStatusName(int status)
{
    switch (status)
    {
    case 0: return Tx("Open", "Đang mở");
    case 1: return Tx("Completed", "Hoàn tất");
    case 2: return Tx("Cancelled", "Đã hủy");
    case 3: return Tx("Expired", "Hết hạn");
    case 4: return Tx("Frozen by the host", "Bị chủ server tạm khóa");
    case 5: return Tx("Waiting for the payment", "Chờ thanh toán");
    case 6: return Tx("Marked as paid", "Đã báo thanh toán");
    default: return Tx("Disputed", "Đang tranh chấp");
    }
}

std::string TradeCreditCashOutStatusName(const std::string& status)
{
    if (status == "Queued")
        return Tx("Queued", "Chờ xử lý");
    if (status == "Pending")
        return Tx("Pending", "Đang chờ");
    if (status == "Paid")
        return Tx("Paid", "Đã chi trả");
    if (status == "Refused")
        return Tx("Refused", "Từ chối");
    return status;
}

std::string TradeCreditLedgerKindName(const std::string& kind)
{
    if (kind == "TopUp")
        return Tx("Top-up", "Nạp");
    if (kind == "CashSaleSpend")
        return Tx("Contract payment", "Thanh toán hợp đồng");
    if (kind == "CashSaleProceeds" || kind == "EscrowProceeds")
        return Tx("Sale proceeds", "Tiền bán hàng");
    if (kind == "ConvertToCoins")
        return Tx("Convert to coins", "Đổi sang xu");
    if (kind == "CashOutRequest")
        return Tx("Cash-out request", "Yêu cầu rút tiền");
    if (kind == "CashOutPaid")
        return Tx("Cash-out paid", "Đã chi trả rút tiền");
    if (kind == "CashOutRefused")
        return Tx("Cash-out refused", "Từ chối rút tiền");
    if (kind == "Fee")
        return Tx("Fee", "Phí");
    return kind;
}

std::string JoinGoods(const std::vector<std::string>& goods)
{
    std::string text;
    for (const std::string& part : goods)
        text += (text.empty() ? "" : ", ") + part;
    return text;
}

std::string NewRequestId()
{
    static thread_local std::mt19937_64 random(std::random_device{}());
    char id[17];
    std::snprintf(id, sizeof(id), "%016llx", static_cast<unsigned long long>(random()));
    return id;
}

std::string Trimmed(const std::string& text)
{
    return Rml::StringUtilities::StripWhitespace(text);
}

std::string BankDisplayLabel(std::size_t index)
{
    const auto& preset = vietqr::kBankPresets[index % vietqr::kBankPresets.size()];
    return std::string(preset.name) + " (" + preset.bin + ")";
}

bool IsSixDigitBin(const std::string& bin)
{
    if (bin.size() < 6 || bin.size() > 10)
        return false;
    return std::all_of(bin.begin(), bin.end(), [](unsigned char c) { return c >= '0' && c <= '9'; });
}
} // namespace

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
    Refresh();
}

void CHnmoEscrowWindow::Close()
{
    m_Open = false;
    Leave();
    SyncField(m_View.Binder(), &EscrowRmlModel::pinInput, "pin_input", Rml::String());
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoEscrowWindow::ResetSession()
{
    if (m_Open)
        Close();
    Leave();
    m_Tab = Tab::Open;
    m_CreateMode = CreateMode::InGame;
    m_Jewel = 0;
    m_BankIndex = 0;
    m_QrIndex = 0;
    m_Currency.clear();
    m_FeePayer.clear();
    m_FeePercent = 0.0;
    m_LowestFee = 0;
    m_HighestFee = 0;
    m_DirectVndEnabled = false;
    m_DirectVndServiceFeeCurrency = "WCoinC";
    m_DirectVndServiceFeeCoins = 0;
    m_DirectVndServiceFeePercent = 0.0;
    m_DirectVndFeePayer = "Seller";
    m_DirectVndMaxSellerBondCoins = 0;
    m_HostVndEnabled = false;
    m_HostVndFeePercent = 0.0;
    m_HostVndMinFeeVnd = 0;
    m_HostVndMaxFeeVnd = 0;
    m_HostVndPayoutDays = 3;
    m_TradeCreditEnabled = false;
    m_TradeCreditVndPerUnit = 1000;
    m_TradeCreditToCoinRate = 1;
    m_TradeCreditHoldHours = 72;
    m_TradeCreditFeePercent = 0.0;
    m_TradeCreditMinFeeUnits = 0;
    m_TcSpendableUnits = 0;
    m_TcGeneralUnits = 0;
    m_TcEligibleCashOutUnits = 0;
    m_TcLockedCashOutUnits = 0;
    m_TcBankLocked = false;
    m_TcVerifiedBankName.clear();
    m_TcVerifiedBankAccountNumber.clear();
    m_TcVerifiedBankAccountName.clear();
    m_UnansweredCommand.clear();
    m_UnansweredId.clear();
    m_CreateSent = false;
    m_ChosenSlots.clear();
    m_Currencies.clear();
    m_JewelBalances.clear();
    m_Contracts.clear();
    m_Lapsed.clear();
    m_History.clear();
    m_TcCashOuts.clear();
    m_TcLedger.clear();
    m_Bag.clear();
    m_LastQrKey.clear();
    m_QrImage.Set({}, {});

    auto& b = m_View.Binder();
    SyncField(b, &EscrowRmlModel::loading, "loading", true);
    SyncField(b, &EscrowRmlModel::ready, "ready", false);
    SyncField(b, &EscrowRmlModel::isOff, "is_off", false);
    SyncField(b, &EscrowRmlModel::isOpenTab, "is_open_tab", true);
    SyncField(b, &EscrowRmlModel::isCreate, "is_create", false);
    SyncField(b, &EscrowRmlModel::isHistory, "is_history", false);
    SyncField(b, &EscrowRmlModel::isEmpty, "is_empty", true);
    SyncField(b, &EscrowRmlModel::needsPin, "needs_pin", false);
    SyncField(b, &EscrowRmlModel::hasClaim, "has_claim", false);
    SyncField(b, &EscrowRmlModel::hasWebNote, "has_web_note", false);
    SyncField(b, &EscrowRmlModel::confirming, "confirming", false);
    SyncField(b, &EscrowRmlModel::canCreate, "can_create", false);
    SyncField(b, &EscrowRmlModel::hasQr, "has_qr", false);
    SyncField(b, &EscrowRmlModel::hasMultiQr, "has_multi_qr", false);
    SyncField(b, &EscrowRmlModel::hasNoteRow, "has_note_row", false);
    SyncField(b, &EscrowRmlModel::showModeButton, "show_mode_button", false);
    SyncField(b, &EscrowRmlModel::isInGameMode, "is_in_game_mode", true);
    SyncField(b, &EscrowRmlModel::isVndMode, "is_vnd_mode", false);
    SyncField(b, &EscrowRmlModel::isDirectVndMode, "is_direct_vnd_mode", false);
    SyncField(b, &EscrowRmlModel::hasTradeCredit, "has_trade_credit", false);
    SyncField(b, &EscrowRmlModel::tcBankLocked, "tc_bank_locked", false);
    SyncField(b, &EscrowRmlModel::statusText, "status_text", Rml::String());
    SyncField(b, &EscrowRmlModel::searchInput, "search_input", Rml::String());
    SyncField(b, &EscrowRmlModel::pinInput, "pin_input", Rml::String());
    SyncField(b, &EscrowRmlModel::claimText, "claim_text", Rml::String());
    SyncField(b, &EscrowRmlModel::confirmText, "confirm_text", Rml::String());
    SyncField(b, &EscrowRmlModel::qrSrc, "qr_src", Rml::String());
    SyncField(b, &EscrowRmlModel::qrTitleText, "qr_title_text", Rml::String());
    SyncField(b, &EscrowRmlModel::qrDetailsText, "qr_details_text", Rml::String());
    SyncField(b, &EscrowRmlModel::noteInput, "note_input", Rml::String());
    SyncField(b, &EscrowRmlModel::binInput, "bin_input", Rml::String("970436"));
    SyncField(b, &EscrowRmlModel::bankAcctInput, "bank_acct_input", Rml::String());
    SyncField(b, &EscrowRmlModel::bankHolderInput, "bank_holder_input", Rml::String());
    SyncField(b, &EscrowRmlModel::bondInput, "bond_input", Rml::String());
    SyncField(b, &EscrowRmlModel::webhookInput, "webhook_input", Rml::String());
    SyncField(b, &EscrowRmlModel::zenInput, "zen_input", Rml::String());
    SyncField(b, &EscrowRmlModel::jewelInput, "jewel_input", Rml::String());
    SyncField(b, &EscrowRmlModel::buyerInput, "buyer_input", Rml::String());
    SyncField(b, &EscrowRmlModel::priceInput, "price_input", Rml::String());
    SyncField(b, &EscrowRmlModel::hoursInput, "hours_input", Rml::String("24"));
    SyncField(b, &EscrowRmlModel::previewText, "preview_text", Rml::String());
    SyncField(b, &EscrowRmlModel::tcSummaryText, "tc_summary_text", Rml::String());
    SyncField(b, &EscrowRmlModel::tcLockedText, "tc_locked_text", Rml::String());
    SyncField(b, &EscrowRmlModel::tcUnitsInput, "tc_units_input", Rml::String("10"));
    SyncField(b, &EscrowRmlModel::rows, "rows", std::vector<EscrowRowItem>{});
    SyncField(b, &EscrowRmlModel::bag, "bag", std::vector<EscrowBagRowItem>{});
}

void CHnmoEscrowWindow::Leave()
{
    m_ConfirmKind = ConfirmKind::None;
    m_ConfirmContractId.clear();
    m_ConfirmUnits = 0;
}

void CHnmoEscrowWindow::Send(const EscrowCommand& command)
{
    if (command.payload.size() > kLongestPayload)
    {
        // A longer one would reach the server with a wrong length and close the connection.
        Leave();
        SyncField(m_View.Binder(), &EscrowRmlModel::statusText, "status_text",
                  Tx("This contract is too long to send. Choose fewer items or lock the Zen and the jewels in a second contract.",
                     "Hợp đồng này quá dài để gửi. Hãy chọn ít vật phẩm hơn, hoặc ký gửi Zen và ngọc trong một hợp đồng khác."));
        ShowRows();
        return;
    }
    // One command at a time: the contracts and slots on the screen are old until its answer comes.
    SyncField(m_View.Binder(), &EscrowRmlModel::ready, "ready", false);
    if (command.action != EscrowAction::Request)
        m_CreateSent = command.action == EscrowAction::Create || command.action == EscrowAction::CreateDirectVnd
                       || command.action == EscrowAction::CreateHostVnd;
    Leave();
    ShowRows();
    if (m_CommandSenderForTesting)
        m_CommandSenderForTesting(command);
    else if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoEscrowCommand(static_cast<BYTE>(command.action), Utf8ToU16(command.payload).c_str());
}

void CHnmoEscrowWindow::SendOnce(EscrowAction action, nlohmann::json payload)
{
    const std::string command = payload.dump();
    if (command != m_UnansweredCommand)
    {
        m_UnansweredCommand = command;
        m_UnansweredId = NewRequestId();
    }
    payload["clientRequestId"] = m_UnansweredId;
    SendWithPin(action, std::move(payload));
}

void CHnmoEscrowWindow::SendWithPin(EscrowAction action, nlohmann::json payload)
{
    if (const auto& model = m_View.GetModel(); model.needsPin && !model.pinInput.empty())
        payload["pin"] = model.pinInput;
    Send({action, payload.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace)});
}

const CHnmoEscrowWindow::Contract* CHnmoEscrowWindow::FindContract(const std::string& id) const
{
    const auto contract = std::find_if(m_Contracts.begin(), m_Contracts.end(), [&id](const Contract& entry) { return entry.id == id; });
    return contract == m_Contracts.end() ? nullptr : &*contract;
}

const CHnmoEscrowWindow::LapsedReservation* CHnmoEscrowWindow::FindLapsed(const std::string& id) const
{
    const auto entry = std::find_if(m_Lapsed.begin(), m_Lapsed.end(), [&id](const LapsedReservation& item) { return item.contractId == id; });
    return entry == m_Lapsed.end() ? nullptr : &*entry;
}

std::vector<const CHnmoEscrowWindow::Contract*> CHnmoEscrowWindow::ActiveQrContracts() const
{
    std::vector<const Contract*> out;
    for (const Contract& contract : m_Contracts)
    {
        if (contract.mine || contract.statusCode != 5)
            continue;
        if ((contract.directVnd || contract.hostVnd) && !contract.bankBin.empty() && !contract.bankAccountNumber.empty())
            out.push_back(&contract);
    }
    return out;
}

void CHnmoEscrowWindow::Refresh()
{
    Send({EscrowAction::Request});
}

void CHnmoEscrowWindow::ShowTab(Tab tab)
{
    m_Tab = tab;
    Leave();
    ShowRows();
}

void CHnmoEscrowWindow::Press(const std::string& contractId)
{
    const Contract* contract = FindContract(contractId);
    if (!IsReady() || contract == nullptr)
        return;
    if (contract->inGame)
    {
        if (!contract->open)
            return;
        if (contract->mine)
        {
            Send({EscrowAction::Cancel, nlohmann::json{{"contractId", contract->id}}.dump()});
            return;
        }
        m_ConfirmKind = ConfirmKind::AcceptInGame;
        m_ConfirmContractId = contract->id;
        ShowRows();
        return;
    }
    if (contract->directVnd)
    {
        if (contract->mine && contract->statusCode == 0 && !contract->frozen)
        {
            Send({EscrowAction::Cancel, nlohmann::json{{"contractId", contract->id}}.dump()});
        }
        else if (!contract->mine && contract->statusCode == 0 && !contract->frozen)
        {
            m_ConfirmKind = ConfirmKind::ReserveDirectVnd;
            m_ConfirmContractId = contract->id;
            ShowRows();
        }
        else if (!contract->mine && contract->statusCode == 5)
        {
            nlohmann::json payload{{"contractId", contract->id}};
            const std::string note = Trimmed(m_View.GetModel().noteInput);
            if (!note.empty())
                payload["note"] = note;
            Send({EscrowAction::BuyerMarkPaid, payload.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace)});
        }
        else if (contract->mine && (contract->statusCode == 5 || contract->statusCode == 6))
        {
            m_ConfirmKind = ConfirmKind::SellerConfirmPaid;
            m_ConfirmContractId = contract->id;
            ShowRows();
        }
        return;
    }
    if (contract->hostVnd)
    {
        if (contract->mine && contract->statusCode == 0 && !contract->frozen)
        {
            Send({EscrowAction::Cancel, nlohmann::json{{"contractId", contract->id}}.dump()});
        }
        else if (!contract->mine && contract->statusCode == 0 && !contract->frozen)
        {
            m_ConfirmKind = ConfirmKind::ReserveHostVnd;
            m_ConfirmContractId = contract->id;
            ShowRows();
        }
    }
}

void CHnmoEscrowWindow::PressExtra(const std::string& contractId)
{
    const Contract* contract = FindContract(contractId);
    if (!IsReady() || contract == nullptr || !contract->directVnd || contract->mine || contract->statusCode != 5 || contract->extendedOnce)
        return;
    Send({EscrowAction::ExtendDirectVnd, nlohmann::json{{"contractId", contract->id}}.dump()});
}

void CHnmoEscrowWindow::Dispute(const std::string& contractId)
{
    if (!IsReady())
        return;
    if (const Contract* contract = FindContract(contractId); contract != nullptr)
    {
        const bool canDirect = contract->directVnd && (contract->statusCode == 5 || contract->statusCode == 6);
        const bool canHost = contract->hostVnd && contract->statusCode == 5;
        if (!canDirect && !canHost)
            return;
        m_ConfirmKind = ConfirmKind::OpenDispute;
        m_ConfirmContractId = contract->id;
        ShowRows();
        return;
    }
    if (const LapsedReservation* lapsed = FindLapsed(contractId); lapsed != nullptr && !lapsed->isNoted)
    {
        m_ConfirmKind = ConfirmKind::OpenDispute;
        m_ConfirmContractId = lapsed->contractId;
        ShowRows();
    }
}

void CHnmoEscrowWindow::Create()
{
    if (!IsReady() || !m_View.GetModel().canCreate)
        return;
    m_ConfirmKind = ConfirmKind::CreateContract;
    m_ConfirmContractId.clear();
    ShowRows();
}

void CHnmoEscrowWindow::Confirm()
{
    const auto& model = m_View.GetModel();
    if (!IsReady())
        return;
    if (m_ConfirmKind == ConfirmKind::AcceptInGame)
    {
        if (const Contract* contract = FindContract(m_ConfirmContractId); contract != nullptr)
            SendOnce(EscrowAction::Accept, {{"contractId", contract->id}, {"confirmHighValue", true}});
        return;
    }
    if (m_ConfirmKind == ConfirmKind::ReserveDirectVnd)
    {
        if (const Contract* contract = FindContract(m_ConfirmContractId); contract != nullptr)
            SendOnce(EscrowAction::ReserveDirectVnd, {{"contractId", contract->id}});
        return;
    }
    if (m_ConfirmKind == ConfirmKind::ReserveHostVnd)
    {
        if (const Contract* contract = FindContract(m_ConfirmContractId); contract != nullptr)
            SendOnce(EscrowAction::ReserveHostVnd, {{"contractId", contract->id}});
        return;
    }
    if (m_ConfirmKind == ConfirmKind::SellerConfirmPaid)
    {
        if (const Contract* contract = FindContract(m_ConfirmContractId); contract != nullptr)
            Send({EscrowAction::SellerConfirmPaid, nlohmann::json{{"contractId", contract->id}}.dump()});
        return;
    }
    if (m_ConfirmKind == ConfirmKind::OpenDispute)
    {
        const std::string fallback = FindLapsed(m_ConfirmContractId) != nullptr ? "Money sent, reservation ended"
                                   : (FindContract(m_ConfirmContractId) != nullptr && FindContract(m_ConfirmContractId)->hostVnd)
                                       ? "Host VND dispute"
                                       : "Participant dispute";
        std::string reason = Trimmed(model.noteInput);
        if (reason.empty())
            reason = fallback;
        Send({EscrowAction::OpenDispute,
              nlohmann::json{{"contractId", m_ConfirmContractId}, {"reason", reason}}.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace)});
        return;
    }
    if (m_ConfirmKind == ConfirmKind::CashOutTradeCredit)
    {
        if (m_ConfirmUnits > 0)
            SendWithPin(EscrowAction::RequestTradeCreditCashOut, {{"units", m_ConfirmUnits}});
        return;
    }
    if (m_ConfirmKind != ConfirmKind::CreateContract || !model.canCreate)
        return;
    // Empty fields are left out: the packet is short.
    const std::int64_t minPrice = m_CreateMode == CreateMode::InGame ? 1 : 1000;
    const auto price = TypedNumber(model.priceInput, minPrice, CHnmoMarketWindow::kHighestPrice);
    const auto hours = TypedNumber(model.hoursInput, 1, 9999);
    if (!price || !hours)
        return;
    nlohmann::json payload{{"priceAmount", *price}, {"deadlineHours", *hours}};
    if (m_CreateMode == CreateMode::InGame || *price >= 1000000)
        payload["confirmHighValue"] = true;
    if (m_CreateMode == CreateMode::InGame)
        payload["priceCurrency"] = m_Currency;
    if (!m_ChosenSlots.empty())
        payload["slots"] = m_ChosenSlots;
    if (const auto zen = TypedNumber(model.zenInput, 1, CHnmoMarketWindow::kHighestPrice))
        payload["escrowedZen"] = *zen;
    if (const auto jewels = TypedNumber(model.jewelInput, 1, m_JewelBalances.empty() ? 0 : m_JewelBalances[m_Jewel]))
    {
        payload["escrowedJewelKey"] = kEscrowJewels[m_Jewel];
        payload["escrowedJewelQty"] = *jewels;
    }
    if (const std::string buyer = Trimmed(model.buyerInput); !buyer.empty())
        payload["targetBuyer"] = buyer;
    if (m_CreateMode != CreateMode::InGame)
    {
        const std::string bin = Trimmed(model.binInput);
        const std::string acct = Trimmed(model.bankAcctInput);
        const std::string holder = Trimmed(model.bankHolderInput);
        payload["bankBin"] = bin;
        if (vietqr::PresetBankName(bin).empty())
            payload["bankName"] = bin;
        payload["bankAccountNumber"] = acct;
        payload["bankAccountName"] = holder;
        if (m_CreateMode == CreateMode::DirectVnd)
        {
            if (const auto bond = TypedNumber(model.bondInput, 1, m_DirectVndMaxSellerBondCoins); bond && *bond > 0)
                payload["sellerBondCoins"] = *bond;
            if (const std::string secret = Trimmed(model.webhookInput); !secret.empty())
                payload["webhookSecret"] = secret;
        }
    }
    const EscrowAction action = m_CreateMode == CreateMode::DirectVnd ? EscrowAction::CreateDirectVnd
                              : m_CreateMode == CreateMode::HostVnd   ? EscrowAction::CreateHostVnd
                                                                      : EscrowAction::Create;
    SendOnce(action, std::move(payload));
}

void CHnmoEscrowWindow::Back()
{
    Leave();
    ShowRows();
}

void CHnmoEscrowWindow::Claim()
{
    if (IsReady() && m_View.GetModel().hasClaim)
        Send({EscrowAction::Claim, "{}"});
}

void CHnmoEscrowWindow::ChooseItem(int slot)
{
    if (m_ConfirmKind != ConfirmKind::None)
        return;
    if (const auto chosen = std::find(m_ChosenSlots.begin(), m_ChosenSlots.end(), slot); chosen != m_ChosenSlots.end())
        m_ChosenSlots.erase(chosen);
    else if (m_ChosenSlots.size() < kMostItems && std::any_of(m_Bag.begin(), m_Bag.end(), [slot](const BagItem& item) { return item.slot == slot; }))
        m_ChosenSlots.push_back(slot);
    ShowRows();
}

void CHnmoEscrowWindow::NextJewel()
{
    m_Jewel = (m_Jewel + 1) % std::size(kEscrowJewels);
    ShowRows();
}

void CHnmoEscrowWindow::NextCurrency()
{
    if (const auto now = std::find(m_Currencies.begin(), m_Currencies.end(), m_Currency); now != m_Currencies.end())
        m_Currency = std::next(now) == m_Currencies.end() ? m_Currencies.front() : *std::next(now);
    ShowRows();
}

void CHnmoEscrowWindow::NextMode()
{
    std::vector<CreateMode> modes{CreateMode::InGame};
    if (m_DirectVndEnabled)
        modes.push_back(CreateMode::DirectVnd);
    if (m_HostVndEnabled)
        modes.push_back(CreateMode::HostVnd);
    const auto it = std::find(modes.begin(), modes.end(), m_CreateMode);
    m_CreateMode = (it == modes.end() || std::next(it) == modes.end()) ? modes.front() : *std::next(it);
    Leave();
    ShowRows();
}

void CHnmoEscrowWindow::NextBank()
{
    m_BankIndex = (m_BankIndex + 1) % vietqr::kBankPresets.size();
    SyncField(m_View.Binder(), &EscrowRmlModel::binInput, "bin_input", Rml::String(vietqr::kBankPresets[m_BankIndex].bin));
    ShowRows();
}

void CHnmoEscrowWindow::NextQr()
{
    const auto qrs = ActiveQrContracts();
    if (qrs.size() <= 1)
        return;
    m_QrIndex = (m_QrIndex + 1) % qrs.size();
    ShowRows();
}

void CHnmoEscrowWindow::RegisterTradeCreditBank()
{
    if (!IsReady() || !m_TradeCreditEnabled || m_TcBankLocked)
        return;
    const auto& model = m_View.GetModel();
    const std::string bin = Trimmed(model.binInput);
    const std::string acct = Trimmed(model.bankAcctInput);
    const std::string holder = Trimmed(model.bankHolderInput);
    if (!IsSixDigitBin(bin) || acct.empty() || holder.empty())
    {
        SyncField(m_View.Binder(), &EscrowRmlModel::statusText, "status_text",
                  Tx("Enter a 6-digit bank BIN, account number, and holder name.",
                     "Hãy nhập mã BIN ngân hàng (6 số), số tài khoản và tên chủ TK."));
        return;
    }
    nlohmann::json payload{{"bankBin", bin}, {"bankAccountNumber", acct}, {"bankAccountName", holder}};
    if (vietqr::PresetBankName(bin).empty())
        payload["bankName"] = bin;
    Send({EscrowAction::RegisterTradeCreditBank, payload.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace)});
}

void CHnmoEscrowWindow::ConvertTradeCredit()
{
    if (!IsReady() || !m_TradeCreditEnabled)
        return;
    const auto units = TypedNumber(m_View.GetModel().tcUnitsInput, 1, CHnmoMarketWindow::kHighestPrice);
    if (!units)
    {
        SyncField(m_View.Binder(), &EscrowRmlModel::statusText, "status_text",
                  Tx("Enter positive Trade Credit units.", "Hãy nhập số đơn vị Tín dụng hợp lệ."));
        return;
    }
    SendWithPin(EscrowAction::ConvertTradeCreditToCoins, {{"units", *units}});
}

void CHnmoEscrowWindow::RequestTradeCreditCashOut()
{
    if (!IsReady() || !m_TradeCreditEnabled)
        return;
    const auto units = TypedNumber(m_View.GetModel().tcUnitsInput, 1, CHnmoMarketWindow::kHighestPrice);
    if (!units)
    {
        SyncField(m_View.Binder(), &EscrowRmlModel::statusText, "status_text",
                  Tx("Enter positive Trade Credit units.", "Hãy nhập số đơn vị Tín dụng hợp lệ."));
        return;
    }
    m_ConfirmKind = ConfirmKind::CashOutTradeCredit;
    m_ConfirmContractId.clear();
    m_ConfirmUnits = *units;
    ShowRows();
}

void CHnmoEscrowWindow::TextChanged(const Rml::String& field, const Rml::String& text)
{
    auto& model = m_View.Binder().GetModel();
    if (field == "search")
        model.searchInput = text;
    else if (field == "pin")
        model.pinInput = text;
    else if (field == "price")
        model.priceInput = text;
    else if (field == "zen")
        model.zenInput = text;
    else if (field == "jewel")
        model.jewelInput = text;
    else if (field == "buyer")
        model.buyerInput = text;
    else if (field == "hours")
        model.hoursInput = text;
    else if (field == "note")
        model.noteInput = text;
    else if (field == "bin")
        model.binInput = text;
    else if (field == "bank_acct")
        model.bankAcctInput = text;
    else if (field == "bank_holder")
        model.bankHolderInput = text;
    else if (field == "bond")
        model.bondInput = text;
    else if (field == "webhook")
        model.webhookInput = text;
    else if (field == "tc_units")
        model.tcUnitsInput = text;
    ShowRows();
}

void CHnmoEscrowWindow::TypeForTesting(const Typed& typed)
{
    auto& model = m_View.Binder().GetModel();
    model.searchInput = typed.search;
    model.pinInput = typed.pin;
    model.zenInput = typed.zen;
    model.jewelInput = typed.jewels;
    model.buyerInput = typed.buyer;
    model.priceInput = typed.price;
    model.hoursInput = typed.hours;
    model.noteInput = typed.note;
    model.binInput = typed.bin;
    model.bankAcctInput = typed.bankAcct;
    model.bankHolderInput = typed.bankHolder;
    model.bondInput = typed.bond;
    model.webhookInput = typed.webhook;
    model.tcUnitsInput = typed.tcUnits;
    ShowRows();
}

void CHnmoEscrowWindow::BindModel(Rml::DataModelConstructor& c, EscrowRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<EscrowRowItem>();
    rowStruct.RegisterMember("id", &EscrowRowItem::id);
    rowStruct.RegisterMember("goods", &EscrowRowItem::goods);
    rowStruct.RegisterMember("price", &EscrowRowItem::price);
    rowStruct.RegisterMember("details", &EscrowRowItem::details);
    rowStruct.RegisterMember("button", &EscrowRowItem::button);
    rowStruct.RegisterMember("has_button", &EscrowRowItem::hasButton);
    rowStruct.RegisterMember("enabled", &EscrowRowItem::enabled);
    rowStruct.RegisterMember("extra_button", &EscrowRowItem::extraButton);
    rowStruct.RegisterMember("has_extra", &EscrowRowItem::hasExtra);
    rowStruct.RegisterMember("extra_enabled", &EscrowRowItem::extraEnabled);
    rowStruct.RegisterMember("dispute_button", &EscrowRowItem::disputeButton);
    rowStruct.RegisterMember("has_dispute", &EscrowRowItem::hasDispute);
    rowStruct.RegisterMember("dispute_enabled", &EscrowRowItem::disputeEnabled);
    c.RegisterArray<std::vector<EscrowRowItem>>();
    auto bagStruct = c.RegisterStruct<EscrowBagRowItem>();
    bagStruct.RegisterMember("slot", &EscrowBagRowItem::slot);
    bagStruct.RegisterMember("name", &EscrowBagRowItem::name);
    bagStruct.RegisterMember("selected", &EscrowBagRowItem::selected);
    c.RegisterArray<std::vector<EscrowBagRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("ready", &model.ready);
    c.Bind("is_off", &model.isOff);
    c.Bind("is_open_tab", &model.isOpenTab);
    c.Bind("is_create", &model.isCreate);
    c.Bind("is_history", &model.isHistory);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("needs_pin", &model.needsPin);
    c.Bind("has_claim", &model.hasClaim);
    c.Bind("has_web_note", &model.hasWebNote);
    c.Bind("confirming", &model.confirming);
    c.Bind("can_create", &model.canCreate);
    c.Bind("has_qr", &model.hasQr);
    c.Bind("has_multi_qr", &model.hasMultiQr);
    c.Bind("has_note_row", &model.hasNoteRow);
    c.Bind("show_mode_button", &model.showModeButton);
    c.Bind("is_in_game_mode", &model.isInGameMode);
    c.Bind("is_vnd_mode", &model.isVndMode);
    c.Bind("is_direct_vnd_mode", &model.isDirectVndMode);
    c.Bind("has_trade_credit", &model.hasTradeCredit);
    c.Bind("tc_bank_locked", &model.tcBankLocked);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("off_label", &model.offLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("open_tab", &model.openTab);
    c.Bind("create_tab", &model.createTab);
    c.Bind("history_tab", &model.historyTab);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("web_note", &model.webNote);
    c.Bind("search_label", &model.searchLabel);
    c.Bind("search_input", &model.searchInput);
    c.Bind("pin_label", &model.pinLabel);
    c.Bind("pin_input", &model.pinInput);
    c.Bind("claim_text", &model.claimText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("confirm_text", &model.confirmText);
    c.Bind("confirm_label", &model.confirmLabel);
    c.Bind("back_label", &model.backLabel);
    c.Bind("qr_src", &model.qrSrc);
    c.Bind("qr_title_text", &model.qrTitleText);
    c.Bind("qr_details_text", &model.qrDetailsText);
    c.Bind("qr_next_label", &model.qrNextLabel);
    c.Bind("note_label", &model.noteLabel);
    c.Bind("note_input", &model.noteInput);
    c.Bind("mode_label", &model.modeLabel);
    c.Bind("mode_button", &model.modeButton);
    c.Bind("bank_label", &model.bankLabel);
    c.Bind("bank_button", &model.bankButton);
    c.Bind("bin_label", &model.binLabel);
    c.Bind("bin_input", &model.binInput);
    c.Bind("bank_acct_label", &model.bankAcctLabel);
    c.Bind("bank_acct_input", &model.bankAcctInput);
    c.Bind("bank_holder_label", &model.bankHolderLabel);
    c.Bind("bank_holder_input", &model.bankHolderInput);
    c.Bind("bond_label", &model.bondLabel);
    c.Bind("bond_input", &model.bondInput);
    c.Bind("webhook_label", &model.webhookLabel);
    c.Bind("webhook_input", &model.webhookInput);
    c.Bind("zen_label", &model.zenLabel);
    c.Bind("zen_input", &model.zenInput);
    c.Bind("jewel_label", &model.jewelLabel);
    c.Bind("jewel_button", &model.jewelButton);
    c.Bind("jewel_input", &model.jewelInput);
    c.Bind("buyer_label", &model.buyerLabel);
    c.Bind("buyer_input", &model.buyerInput);
    c.Bind("price_label", &model.priceLabel);
    c.Bind("price_input", &model.priceInput);
    c.Bind("currency_button", &model.currencyButton);
    c.Bind("hours_label", &model.hoursLabel);
    c.Bind("hours_input", &model.hoursInput);
    c.Bind("preview_text", &model.previewText);
    c.Bind("create_label", &model.createLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("tc_summary_text", &model.tcSummaryText);
    c.Bind("tc_locked_text", &model.tcLockedText);
    c.Bind("tc_units_label", &model.tcUnitsLabel);
    c.Bind("tc_units_input", &model.tcUnitsInput);
    c.Bind("tc_save_bank_label", &model.tcSaveBankLabel);
    c.Bind("tc_convert_label", &model.tcConvertLabel);
    c.Bind("tc_cash_out_label", &model.tcCashOutLabel);
    c.Bind("rows", &model.rows);
    c.Bind("bag", &model.bag);

    c.BindEventCallback("es_press", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Press(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("es_press_extra", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            PressExtra(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("es_dispute", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            Dispute(args[0].Get<Rml::String>());
    });
    c.BindEventCallback("es_choose", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (!args.empty())
            ChooseItem(args[0].Get<int>(-1));
    });
    c.BindEventCallback("es_open", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::Open); });
    c.BindEventCallback("es_create_tab", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::Create); });
    c.BindEventCallback("es_history", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ShowTab(Tab::History); });
    c.BindEventCallback("es_typed", [this](Rml::DataModelHandle, Rml::Event& event, const Rml::VariantList& args) {
        if (!args.empty())
            TextChanged(args[0].Get<Rml::String>(), event.GetParameter<Rml::String>("value", ""));
    });
    c.BindEventCallback("es_confirm", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Confirm(); });
    c.BindEventCallback("es_back", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Back(); });
    c.BindEventCallback("es_claim", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Claim(); });
    c.BindEventCallback("es_jewel", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextJewel(); });
    c.BindEventCallback("es_currency", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextCurrency(); });
    c.BindEventCallback("es_mode", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextMode(); });
    c.BindEventCallback("es_bank", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextBank(); });
    c.BindEventCallback("es_qr_next", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { NextQr(); });
    c.BindEventCallback("es_tc_bank", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { RegisterTradeCreditBank(); });
    c.BindEventCallback("es_tc_convert", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ConvertTradeCredit(); });
    c.BindEventCallback("es_tc_cashout", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { RequestTradeCreditCashOut(); });
    c.BindEventCallback("es_create", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Create(); });
    c.BindEventCallback("es_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Refresh(); });
    c.BindEventCallback("es_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoEscrowWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &EscrowRmlModel::title, "title", Tx("Safe trades", "Giao dịch bảo đảm"));
    SyncField(b, &EscrowRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Đang tải..."));
    SyncField(b, &EscrowRmlModel::offLabel, "off_label", Tx("Safe trades are off on this server.", "Giao dịch bảo đảm đang tắt trên server này."));
    SyncField(b, &EscrowRmlModel::openTab, "open_tab", Tx("Open", "Đang mở"));
    SyncField(b, &EscrowRmlModel::createTab, "create_tab", Tx("New", "Tạo mới"));
    SyncField(b, &EscrowRmlModel::historyTab, "history_tab", Tx("History", "Lịch sử"));
    SyncField(b, &EscrowRmlModel::webNote, "web_note", Rml::String());
    SyncField(b, &EscrowRmlModel::searchLabel, "search_label", Tx("Search:", "Tìm:"));
    SyncField(b, &EscrowRmlModel::pinLabel, "pin_label", Tx("Second password:", "Mật khẩu cấp 2:"));
    SyncField(b, &EscrowRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhận"));
    SyncField(b, &EscrowRmlModel::backLabel, "back_label", Tx("Back", "Quay lại"));
    SyncField(b, &EscrowRmlModel::qrNextLabel, "qr_next_label", Tx("Next VietQR", "VietQR khác"));
    SyncField(b, &EscrowRmlModel::noteLabel, "note_label", Tx("Note / Dispute reason:", "Ghi chú / Lý do:"));
    SyncField(b, &EscrowRmlModel::modeLabel, "mode_label", Tx("Contract mode:", "Loại hợp đồng:"));
    SyncField(b, &EscrowRmlModel::bankLabel, "bank_label", Tx("Bank preset:", "Ngân hàng:"));
    SyncField(b, &EscrowRmlModel::binLabel, "bin_label", Tx("Bank BIN:", "Mã BIN:"));
    SyncField(b, &EscrowRmlModel::bankAcctLabel, "bank_acct_label", Tx("Account number:", "Số tài khoản:"));
    SyncField(b, &EscrowRmlModel::bankHolderLabel, "bank_holder_label", Tx("Account holder:", "Chủ tài khoản:"));
    SyncField(b, &EscrowRmlModel::webhookLabel, "webhook_label", Tx("Webhook secret:", "Khóa Webhook:"));
    SyncField(b, &EscrowRmlModel::zenLabel, "zen_label", Tx("Zen:", "Zen:"));
    SyncField(b, &EscrowRmlModel::jewelLabel, "jewel_label", Tx("Jewels of the bank:", "Ngọc trong ngân hàng:"));
    SyncField(b, &EscrowRmlModel::buyerLabel, "buyer_label", Tx("Only for (empty: anyone):", "Chỉ dành cho (để trống: mọi người):"));
    SyncField(b, &EscrowRmlModel::priceLabel, "price_label", Tx("Price:", "Giá:"));
    SyncField(b, &EscrowRmlModel::hoursLabel, "hours_label", Tx("Open for (hours):", "Thời hạn (giờ):"));
    SyncField(b, &EscrowRmlModel::createLabel, "create_label", Tx("Create contract", "Tạo hợp đồng"));
    SyncField(b, &EscrowRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &EscrowRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
    SyncField(b, &EscrowRmlModel::tcUnitsLabel, "tc_units_label", Tx("Units:", "Số đơn vị:"));
    SyncField(b, &EscrowRmlModel::tcSaveBankLabel, "tc_save_bank_label", Tx("Verify & Lock Bank", "Lưu & Khóa Ngân hàng"));
    SyncField(b, &EscrowRmlModel::tcConvertLabel, "tc_convert_label",
              Rml::String(Fill(Tx("Convert to %s (1->%s)", "Đổi %s (1->%s)"),
                               {CoinName("WCoinC"), std::to_string(std::max<std::int64_t>(1, m_TradeCreditToCoinRate))})));
    SyncField(b, &EscrowRmlModel::tcCashOutLabel, "tc_cash_out_label", Tx("Cash Out (VND)", "Rút tiền (VNĐ)"));
}

// The goods chosen in the create tab; nothing when a field can't be sent.
std::string CHnmoEscrowWindow::ChosenGoods() const
{
    const auto& model = m_View.GetModel();
    std::vector<std::string> goods;
    for (const BagItem& item : m_Bag)
    {
        if (std::find(m_ChosenSlots.begin(), m_ChosenSlots.end(), item.slot) != m_ChosenSlots.end())
            goods.push_back(item.name);
    }
    if (!model.zenInput.empty())
    {
        const auto zen = TypedNumber(model.zenInput, 0, CHnmoMarketWindow::kHighestPrice);
        if (!zen)
            return {};
        if (*zen > 0)
            goods.push_back(Grouped(*zen) + " Zen");
    }
    if (!model.jewelInput.empty())
    {
        const auto jewels = TypedNumber(model.jewelInput, 0, m_JewelBalances.empty() ? 0 : m_JewelBalances[m_Jewel]);
        if (!jewels)
            return {};
        if (*jewels > 0)
            goods.push_back(Grouped(*jewels) + " " + EscrowJewelName(kEscrowJewels[m_Jewel]));
    }
    return JoinGoods(goods);
}

// The rows of the chosen tab from the last answer; without a readable one there are none.
void CHnmoEscrowWindow::ShowRows()
{
    auto& b = m_View.Binder();
    const auto& model = m_View.GetModel();
    std::vector<EscrowRowItem> rows;
    const std::string search = Rml::StringUtilities::ToLower(model.searchInput);
    const auto found = [&search](const std::string& text) { return Rml::StringUtilities::ToLower(text).find(search) != std::string::npos; };
    bool hasNoteRow = false;

    if (m_Tab == Tab::Open)
    {
        for (const LapsedReservation& lapsed : m_Lapsed)
        {
            if (!lapsed.isNoted)
                hasNoteRow = true;
            if (!found(lapsed.contractId) && !found(lapsed.sellerCharacter) && !found(lapsed.paymentReference))
                continue;
            EscrowRowItem item;
            item.id = lapsed.contractId;
            item.goods = lapsed.contractId + " (" + lapsed.sellerCharacter + ")";
            item.price = Fill(Tx("Price: %s VND.", "Giá: %s VNĐ."), {Grouped(lapsed.priceAmount)});
            item.details = lapsed.isNoted
                ? Fill(Tx("Dispute noted; admin will review. Transfer ref: %s.", "Đã ghi nhận tranh chấp; QTV sẽ xem xét. Nội dung CK: %s."),
                       {lapsed.paymentReference})
                : Fill(Tx("Payment time ended. If you sent with ref %s, dispute before %s.",
                          "Đã hết thời gian trả tiền. Nếu đã chuyển nội dung %s, mở tranh chấp trước %s."),
                       {lapsed.paymentReference, lapsed.disputeUntilSydney});
            item.hasDispute = !lapsed.isNoted;
            item.disputeButton = Tx("Dispute", "Khiếu nại");
            item.disputeEnabled = model.ready && !lapsed.isNoted;
            rows.push_back(std::move(item));
        }
        for (const Contract& contract : m_Contracts)
        {
            if (!found(contract.goods) && !found(contract.seller) && !found(contract.id))
                continue;
            std::string details = Fill(Tx("%s. Seller: %s. Until %s.", "%s. Người bán: %s. Đến %s."),
                                       {contract.status, contract.seller, contract.until});
            if (!contract.buyer.empty())
                details += Fill(Tx(" Only for %s.", " Chỉ dành cho %s."), {contract.buyer});
            EscrowRowItem item;
            item.id = contract.id;
            item.goods = contract.goods;
            if (contract.inGame)
            {
                item.price = contract.mine ? Fill(Tx("Price: %s. You get %s.", "Giá: %s. Bạn nhận %s."), {contract.price, contract.gets})
                                           : Fill(Tx("Price: %s. The buyer pays %s.", "Giá: %s. Người mua trả %s."), {contract.price, contract.pays});
                item.button = contract.mine ? Tx("Take back", "Hủy hợp đồng") : Tx("Accept", "Chấp nhận");
                item.hasButton = true;
                item.enabled = model.ready && contract.open;
            }
            else if (contract.directVnd)
            {
                item.price = Fill(Tx("Price: %s [P2P VND].", "Giá: %s [VND trực tiếp]."), {contract.price});
                if (contract.sellerBondCoins > 0)
                    item.price += Fill(Tx(" Bond: %s.", " Cọc: %s."), {EscrowAmount(contract.sellerBondCoins, m_DirectVndServiceFeeCurrency)});
                if (contract.statusCode != 0 && !contract.paymentReference.empty())
                {
                    details += Fill(Tx(" Ref: %s.", " ND CK: %s."), {contract.paymentReference});
                    if (!contract.bankAccountNumber.empty())
                        details += " " + contract.bankName + " " + contract.bankAccountNumber + " (" + contract.bankAccountName + ").";
                    if (!contract.paymentDeadlineSydney.empty())
                        details += Fill(Tx(" Pay by %s.", " Hạn CK %s."), {contract.paymentDeadlineSydney});
                }
                if (contract.mine && contract.statusCode == 0)
                {
                    item.button = Tx("Take back", "Hủy hợp đồng");
                    item.hasButton = true;
                    item.enabled = model.ready && !contract.frozen;
                }
                else if (!contract.mine && contract.statusCode == 0)
                {
                    item.button = Tx("Accept & VietQR", "Nhận & VietQR");
                    item.hasButton = true;
                    item.enabled = model.ready && !contract.frozen;
                }
                else if (!contract.mine && contract.statusCode == 5)
                {
                    hasNoteRow = true;
                    item.button = Tx("I've Paid", "Tôi đã CK");
                    item.hasButton = true;
                    item.enabled = model.ready;
                    if (!contract.extendedOnce)
                    {
                        item.extraButton = Tx("Extend", "Gia hạn");
                        item.hasExtra = true;
                        item.extraEnabled = model.ready;
                    }
                    item.disputeButton = Tx("Dispute", "Khiếu nại");
                    item.hasDispute = true;
                    item.disputeEnabled = model.ready;
                }
                else if (contract.mine && (contract.statusCode == 5 || contract.statusCode == 6))
                {
                    hasNoteRow = true;
                    item.button = Tx("Money Received", "Đã nhận tiền");
                    item.hasButton = true;
                    item.enabled = model.ready;
                    item.disputeButton = Tx("Dispute", "Khiếu nại");
                    item.hasDispute = true;
                    item.disputeEnabled = model.ready;
                }
                else if (!contract.mine && contract.statusCode == 6)
                {
                    hasNoteRow = true;
                    item.disputeButton = Tx("Dispute", "Khiếu nại");
                    item.hasDispute = true;
                    item.disputeEnabled = model.ready;
                }
            }
            else if (contract.hostVnd)
            {
                item.price = Fill(Tx("Price: %s [Host VND]. Host fee: %s VND.", "Giá: %s [VND chủ server]. Phí hệ thống: %s VNĐ."),
                                  {contract.price, Grouped(contract.hostFeeVnd)});
                if (contract.statusCode == 5 && !contract.paymentReference.empty())
                {
                    hasNoteRow = true;
                    details += Fill(Tx(" Host Bank: %s %s (%s). Ref: %s.", " TK Chủ server: %s %s (%s). ND: %s."),
                                    {contract.bankName, contract.bankAccountNumber, contract.bankAccountName, contract.paymentReference});
                    if (!contract.paymentDeadlineSydney.empty())
                        details += Fill(Tx(" Pay by %s.", " Hạn CK %s."), {contract.paymentDeadlineSydney});
                }
                if (contract.mine && contract.statusCode == 0)
                {
                    item.button = Tx("Take back", "Hủy hợp đồng");
                    item.hasButton = true;
                    item.enabled = model.ready && !contract.frozen;
                }
                else if (!contract.mine && contract.statusCode == 0)
                {
                    item.button = Tx("Buy Host VietQR", "Mua VietQR Chủ");
                    item.hasButton = true;
                    item.enabled = model.ready && !contract.frozen;
                }
                else if (contract.statusCode == 5)
                {
                    hasNoteRow = true;
                    item.disputeButton = Tx("Dispute", "Khiếu nại");
                    item.hasDispute = true;
                    item.disputeEnabled = model.ready;
                }
            }
            item.details = std::move(details);
            rows.push_back(std::move(item));
        }
    }
    else if (m_Tab == Tab::History)
    {
        for (const TradeCreditCashOut& req : m_TcCashOuts)
        {
            rows.push_back({req.requestId,
                            Fill(Tx("Cash-Out [%s]", "Rút tiền [%s]"), {TradeCreditCashOutStatusName(req.status)}),
                            Fill(Tx("%s u (%s VND)", "%s đv (%s VNĐ)"), {Grouped(req.netUnits), Grouped(req.netVnd)}),
                            req.payoutReference.empty() ? req.when : (req.when + " (" + req.payoutReference + ")")});
        }
        for (const TradeCreditLedgerEntry& entry : m_TcLedger)
        {
            const std::string sign = entry.units > 0 ? ("+" + std::to_string(entry.units)) : std::to_string(entry.units);
            rows.push_back({entry.entryId,
                            Fill(Tx("%s (%s u)", "%s (%s đv)"), {TradeCreditLedgerKindName(entry.kind), sign}),
                            entry.summary, entry.when});
        }
        for (const Contract& contract : m_History)
        {
            rows.push_back({contract.id, contract.goods, Fill(Tx("Price: %s.", "Giá: %s."), {contract.price}),
                            Fill(Tx("%s. Seller: %s. Buyer: %s.", "%s. Người bán: %s. Người mua: %s."),
                                 {contract.status, contract.seller, contract.buyer.empty() ? std::string("-") : contract.buyer})});
        }
    }

    const auto qrs = m_Tab == Tab::Open ? ActiveQrContracts() : std::vector<const Contract*>{};
    bool hasQr = !qrs.empty();
    std::string qrTitle;
    std::string qrDetails;
    if (hasQr)
    {
        if (m_QrIndex >= qrs.size())
            m_QrIndex = 0;
        const Contract* activeQr = qrs[m_QrIndex];
        const std::string qrPayload = vietqr::BuildVietQrPayload(
            activeQr->bankBin, activeQr->bankAccountNumber, activeQr->bankAccountName, activeQr->priceAmount, activeQr->paymentReference);
        if (qrPayload.empty())
        {
            hasQr = false;
        }
        else
        {
            if (qrPayload != m_LastQrKey)
            {
                m_LastQrKey = qrPayload;
                m_QrImage.Set(vietqr::RenderVietQrPng(qrPayload), "png");
            }
            qrTitle = Fill(Tx("VietQR %s — %s (%s VND)", "VietQR %s — %s (%s VNĐ)"),
                           {activeQr->id, activeQr->bankName, Grouped(activeQr->priceAmount)});
            qrDetails = Fill(Tx("%s (%s) — %s | Ref: %s. A transfer is only safe before the deadline.",
                                "%s (%s) — %s | ND: %s. Chỉ chuyển khoản khi còn thời hạn."),
                             {activeQr->bankAccountNumber, activeQr->bankAccountName, activeQr->paymentDeadlineSydney, activeQr->paymentReference});
        }
    }
    if (!hasQr && !m_LastQrKey.empty())
    {
        m_LastQrKey.clear();
        m_QrImage.Set({}, {});
    }

    std::vector<EscrowBagRowItem> bag;
    for (const BagItem& item : m_Bag)
        bag.push_back({item.slot, item.name, std::find(m_ChosenSlots.begin(), m_ChosenSlots.end(), item.slot) != m_ChosenSlots.end()});

    const bool isInGame = m_CreateMode == CreateMode::InGame;
    const bool isVnd = !isInGame;
    const bool isDirect = m_CreateMode == CreateMode::DirectVnd;
    const std::string goods = ChosenGoods();
    const std::int64_t minPrice = isInGame ? 1 : 1000;
    const auto price = TypedNumber(model.priceInput, minPrice, CHnmoMarketWindow::kHighestPrice);
    const bool hours = TypedNumber(model.hoursInput, 1, 9999).has_value();
    const bool bankValid = isInGame || (IsSixDigitBin(Trimmed(model.binInput)) && !Trimmed(model.bankAcctInput).empty()
                                        && !Trimmed(model.bankHolderInput).empty());
    const bool bondValid = !isDirect || model.bondInput.empty()
                           || TypedNumber(model.bondInput, 0, m_DirectVndMaxSellerBondCoins).has_value();
    const bool currencyOk = !isInGame || !m_Currency.empty();
    const bool canCreate = model.ready && currencyOk && !goods.empty() && price && hours && bankValid && bondValid;

    std::string preview;
    if (goods.empty())
    {
        preview = Fill(Tx("Choose up to %s items, or enter Zen or jewels you have.",
                          "Hãy chọn tối đa %s vật phẩm, hoặc nhập số Zen hay ngọc bạn đang có."),
                       {std::to_string(kMostItems)});
    }
    else if (!price)
    {
        preview = isInGame
            ? Fill(Tx("Enter a price from 1 to %s.", "Hãy nhập giá từ 1 đến %s."), {Grouped(CHnmoMarketWindow::kHighestPrice)})
            : Fill(Tx("Enter a VND price from 1,000 to %s.", "Hãy nhập giá VNĐ từ 1,000 đến %s."),
                   {Grouped(CHnmoMarketWindow::kHighestPrice)});
    }
    else if (!hours)
    {
        preview = Tx("Enter the hours as a whole number.", "Hãy nhập số giờ là số nguyên.");
    }
    else if (!bankValid)
    {
        preview = Tx("Enter 6-digit bank BIN, account number, and holder name.",
                     "Hãy nhập mã BIN 6 số, số tài khoản và tên chủ TK.");
    }
    else if (!bondValid)
    {
        preview = Fill(Tx("Seller bond must be 0 to %s.", "Tiền cọc phải từ 0 đến %s."),
                       {EscrowAmount(m_DirectVndMaxSellerBondCoins, m_DirectVndServiceFeeCurrency)});
    }
    else if (isDirect)
    {
        const std::int64_t pctFee = (m_DirectVndServiceFeePercent > 0 && *price > 0)
            ? std::llround((static_cast<double>(*price) / 1000.0) * (m_DirectVndServiceFeePercent / 100.0))
            : 0;
        const std::int64_t totalFee = std::max<std::int64_t>(0, m_DirectVndServiceFeeCoins) + std::max<std::int64_t>(0, pctFee);
        const std::int64_t buyerCoins = m_DirectVndFeePayer == "Buyer" ? totalFee : m_DirectVndFeePayer == "Split" ? totalFee / 2 : 0;
        const std::int64_t sellerCoins = totalFee - buyerCoins;
        preview = Fill(Tx("Buyer pays %s VND + %s fee. Seller fee: %s.", "Người mua trả %s VNĐ + phí %s. Phí người bán: %s."),
                       {Grouped(*price), EscrowAmount(buyerCoins, m_DirectVndServiceFeeCurrency),
                        EscrowAmount(sellerCoins, m_DirectVndServiceFeeCurrency)});
    }
    else if (m_CreateMode == CreateMode::HostVnd)
    {
        std::int64_t fee = 0;
        if (m_HostVndFeePercent > 0)
        {
            fee = std::llround(static_cast<double>(*price) * (std::min(m_HostVndFeePercent, 25.0) / 100.0));
            fee = std::max(fee, m_HostVndMinFeeVnd);
            if (m_HostVndMaxFeeVnd > 0)
                fee = std::min(fee, m_HostVndMaxFeeVnd);
            fee = std::clamp<std::int64_t>(fee, 0, *price);
        }
        preview = Fill(Tx("Buyer pays %s VND. Host fee: %s VND. You get %s VND (%s d).",
                          "Người mua trả %s VNĐ. Phí hệ thống: %s VNĐ. Thực nhận %s VNĐ (%s ngày)."),
                       {Grouped(*price), Grouped(fee), Grouped(*price - fee), std::to_string(m_HostVndPayoutDays)});
    }
    else
    {
        // As the server counts it (EscrowEngine.ComputeFee).
        std::int64_t fee = 0;
        if (m_FeePercent > 0)
        {
            fee = std::llround(static_cast<double>(*price) * (std::min(m_FeePercent, 25.0) / 100.0));
            fee = std::max(fee, m_LowestFee);
            if (m_HighestFee > 0)
                fee = std::min(fee, m_HighestFee);
            fee = std::min(fee, *price);
        }
        const std::int64_t buyerFee = m_FeePayer == "Buyer" ? fee : m_FeePayer == "Split" ? fee / 2 : 0;
        preview = Fill(Tx("The buyer pays %s, you get %s.", "Người mua trả %s, bạn nhận %s."),
                       {EscrowAmount(*price + buyerFee, m_Currency), EscrowAmount(*price - (fee - buyerFee), m_Currency)});
    }

    if (m_ConfirmKind == ConfirmKind::CreateContract && !canCreate)
        Leave();
    std::string question;
    std::string confirmLabel = Tx("Pay now", "Trả ngay");
    const Contract* selected = FindContract(m_ConfirmContractId);
    if (m_ConfirmKind == ConfirmKind::AcceptInGame && selected != nullptr)
    {
        question = Fill(Tx("Pay %s to %s and get: %s?", "Trả %s cho %s và nhận: %s?"),
                        {selected->pays, selected->seller, selected->goods});
    }
    else if (m_ConfirmKind == ConfirmKind::ReserveDirectVnd && selected != nullptr)
    {
        question = Fill(Tx("Reserve %s from %s for %s VND (bank transfer)?",
                           "Giữ hợp đồng %s của %s với giá %s VNĐ (chuyển khoản)?"),
                        {selected->goods, selected->seller, Grouped(selected->priceAmount)});
        confirmLabel = Tx("Reserve & VietQR", "Giữ & xem VietQR");
    }
    else if (m_ConfirmKind == ConfirmKind::ReserveHostVnd && selected != nullptr)
    {
        question = Fill(Tx("Buy %s from %s via Host VietQR for %s VND?",
                           "Mua %s của %s qua VietQR chủ server với giá %s VNĐ?"),
                        {selected->goods, selected->seller, Grouped(selected->priceAmount)});
        confirmLabel = Tx("Buy Host VietQR", "Mua qua Chủ");
    }
    else if (m_ConfirmKind == ConfirmKind::SellerConfirmPaid && selected != nullptr)
    {
        question = Fill(Tx("Confirm you received %s VND for %s and release goods to the buyer?",
                           "Xác nhận bạn đã nhận %s VNĐ cho %s và giao đồ cho người mua?"),
                        {Grouped(selected->priceAmount), selected->goods});
        confirmLabel = Tx("Release goods", "Giao đồ");
    }
    else if (m_ConfirmKind == ConfirmKind::OpenDispute)
    {
        question = Fill(Tx("Open an admin dispute for %s?", "Mở tranh chấp gửi quản trị viên cho %s?"), {m_ConfirmContractId});
        confirmLabel = Tx("Submit dispute", "Gửi khiếu nại");
    }
    else if (m_ConfirmKind == ConfirmKind::CashOutTradeCredit)
    {
        std::int64_t tcFee = 0;
        if (m_TradeCreditFeePercent > 0 || m_TradeCreditMinFeeUnits > 0)
        {
            tcFee = std::llround(static_cast<double>(m_ConfirmUnits) * (std::min(m_TradeCreditFeePercent, 25.0) / 100.0));
            tcFee = std::max(tcFee, m_TradeCreditMinFeeUnits);
            tcFee = std::clamp<std::int64_t>(tcFee, 0, m_ConfirmUnits);
        }
        const std::int64_t netUnits = m_ConfirmUnits - tcFee;
        const std::int64_t netVnd = netUnits * std::max<std::int64_t>(1, m_TradeCreditVndPerUnit);
        question = Fill(Tx("Cash out %s Trade Credit (%s net = %s VND) to verified bank?",
                           "Rút %s Tín dụng (thực nhận %s = %s VNĐ) về ngân hàng đã khóa?"),
                        {Grouped(m_ConfirmUnits), Grouped(netUnits), Grouped(netVnd)});
        confirmLabel = Tx("Cash Out", "Rút tiền");
    }
    else if (m_ConfirmKind == ConfirmKind::CreateContract)
    {
        const std::string priceText = isInGame ? EscrowAmount(*price, m_Currency) : (Grouped(*price) + " VND");
        question = Fill(Tx("Lock these goods for the price of %s: %s?", "Khóa các món này với giá %s: %s?"), {priceText, goods}) + " " + preview;
        confirmLabel = Tx("Lock goods", "Khóa đồ");
    }

    const auto balance = m_JewelBalances.empty() ? std::int64_t{0} : m_JewelBalances[m_Jewel];
    const Rml::String tcSummary = m_TradeCreditEnabled
        ? Rml::String(Fill(Tx("Trade Credit — Spendable: %s (Eligible after %sh: %s, Pending: %s) | 1 u = %s VND",
                              "Ví Tín Dụng — Khả dụng: %s (Được rút sau %sg: %s, Chờ chi: %s) | 1 đv = %s VNĐ"),
                           {Grouped(m_TcSpendableUnits), std::to_string(m_TradeCreditHoldHours),
                            Grouped(m_TcEligibleCashOutUnits), Grouped(m_TcLockedCashOutUnits),
                            Grouped(m_TradeCreditVndPerUnit)}))
        : Rml::String();
    const Rml::String tcLockedText = m_TcBankLocked
        ? Rml::String(Fill(Tx("Verified Bank (Locked): %s %s — %s", "Ngân hàng đã khóa: %s %s — %s"),
                           {m_TcVerifiedBankName, m_TcVerifiedBankAccountNumber, m_TcVerifiedBankAccountName}))
        : Rml::String();
    const Rml::String modeLabelText = m_CreateMode == CreateMode::DirectVnd ? Tx("Direct P2P VND", "VND trực tiếp")
                                    : m_CreateMode == CreateMode::HostVnd   ? Tx("Host VND", "VND chủ server")
                                                                            : Tx("In-Game Currency", "Tiền trong game");

    SyncField(b, &EscrowRmlModel::isOpenTab, "is_open_tab", m_Tab == Tab::Open);
    SyncField(b, &EscrowRmlModel::isCreate, "is_create", m_Tab == Tab::Create);
    SyncField(b, &EscrowRmlModel::isHistory, "is_history", m_Tab == Tab::History);
    SyncField(b, &EscrowRmlModel::isEmpty, "is_empty", m_Tab == Tab::Create ? bag.empty() : rows.empty());
    SyncField(b, &EscrowRmlModel::emptyLabel, "empty_label",
              m_Tab == Tab::Create   ? Tx("Your bag is empty.", "Túi đồ đang trống.")
              : m_Tab == Tab::History ? Tx("No closed contracts yet.", "Chưa có hợp đồng nào đã đóng.")
                                      : Tx("No open contracts.", "Chưa có hợp đồng nào đang mở."));
    SyncField(b, &EscrowRmlModel::confirming, "confirming", !question.empty());
    SyncField(b, &EscrowRmlModel::confirmText, "confirm_text", Rml::String(question));
    SyncField(b, &EscrowRmlModel::confirmLabel, "confirm_label", Rml::String(confirmLabel));
    SyncField(b, &EscrowRmlModel::hasQr, "has_qr", hasQr);
    SyncField(b, &EscrowRmlModel::hasMultiQr, "has_multi_qr", qrs.size() > 1);
    SyncField(b, &EscrowRmlModel::qrSrc, "qr_src", hasQr ? m_QrImage.Source() : Rml::String());
    SyncField(b, &EscrowRmlModel::qrTitleText, "qr_title_text", Rml::String(qrTitle));
    SyncField(b, &EscrowRmlModel::qrDetailsText, "qr_details_text", Rml::String(qrDetails));
    SyncField(b, &EscrowRmlModel::hasNoteRow, "has_note_row", hasNoteRow);
    SyncField(b, &EscrowRmlModel::showModeButton, "show_mode_button", m_DirectVndEnabled || m_HostVndEnabled);
    SyncField(b, &EscrowRmlModel::isInGameMode, "is_in_game_mode", isInGame);
    SyncField(b, &EscrowRmlModel::isVndMode, "is_vnd_mode", isVnd);
    SyncField(b, &EscrowRmlModel::isDirectVndMode, "is_direct_vnd_mode", isDirect);
    SyncField(b, &EscrowRmlModel::modeButton, "mode_button", modeLabelText);
    SyncField(b, &EscrowRmlModel::bankButton, "bank_button", Rml::String(BankDisplayLabel(m_BankIndex)));
    SyncField(b, &EscrowRmlModel::bondLabel, "bond_label",
              Rml::String(Fill(Tx("Seller bond (max %s):", "Cọc người bán (tối đa %s):"),
                               {EscrowAmount(m_DirectVndMaxSellerBondCoins, m_DirectVndServiceFeeCurrency)})));
    SyncField(b, &EscrowRmlModel::jewelButton, "jewel_button",
              Rml::String(EscrowJewelName(kEscrowJewels[m_Jewel]) + " (" + Grouped(balance) + ")"));
    SyncField(b, &EscrowRmlModel::currencyButton, "currency_button", Rml::String(EscrowCurrencyName(m_Currency)));
    SyncField(b, &EscrowRmlModel::previewText, "preview_text", Rml::String(preview));
    SyncField(b, &EscrowRmlModel::canCreate, "can_create", canCreate);
    SyncField(b, &EscrowRmlModel::hasTradeCredit, "has_trade_credit", m_TradeCreditEnabled);
    SyncField(b, &EscrowRmlModel::tcBankLocked, "tc_bank_locked", m_TcBankLocked);
    SyncField(b, &EscrowRmlModel::tcSummaryText, "tc_summary_text", tcSummary);
    SyncField(b, &EscrowRmlModel::tcLockedText, "tc_locked_text", tcLockedText);
    SyncField(b, &EscrowRmlModel::rows, "rows", std::move(rows));
    SyncField(b, &EscrowRmlModel::bag, "bag", std::move(bag));
}

bool CHnmoEscrowWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    auto& b = m_View.Binder();

    MoneyAnswer read;
    const auto jewelLines = [&read](const nlohmann::json& owner, const char* key, std::vector<std::string>& goods) {
        for (const auto& line : read.List(owner, key))
        {
            const auto count = read.Number(line, "quantity", 1);
            goods.push_back(Grouped(count) + " " + EscrowJewelName(read.Text(line, "jewelKey")));
        }
    };
    // Skill, luck and options are part of what is paid for, so they have to be readable too.
    const auto itemLines = [&read](const nlohmann::json& owner, std::vector<std::string>& goods) {
        for (const auto& item : read.List(owner, "items"))
        {
            std::string name = read.Both(item, "name");
            if (const auto level = read.Number(item, "level"); level > 0)
                name += " +" + std::to_string(level);
            if (read.Flag(item, "skill"))
                name += Tx(" +Skill", " +Kỹ năng");
            if (read.Flag(item, "luck"))
                name += Tx(" +Luck", " +May mắn");
            if (const auto option = read.Number(item, "optionLevel"); option > 0)
                name += " +" + std::to_string(option * 4);
            if (read.Number(item, "excellentOptions") > 0)
                name += Tx(" (Excellent)", " (Hoàn hảo)");
            goods.push_back(std::move(name));
        }
    };
    const auto contracts = [&](const char* key, bool history) {
        std::vector<Contract> list;
        for (const auto& entry : read.List(j, key))
        {
            Contract contract;
            contract.id = read.Text(entry, "contractId");
            contract.seller = read.Text(entry, "sellerCharacter");
            contract.mode = read.Text(entry, "mode");
            const auto status = read.Number(entry, "status");
            const auto currency = read.Number(entry, "priceCurrency");
            const auto price = read.Number(entry, "priceAmount", 1);
            const auto pays = read.Number(entry, "buyerTotalDebit");
            const auto gets = read.Number(entry, "netSellerProceeds");
            const bool frozen = read.Flag(entry, "frozenByAdmin");
            // Another account's name is sent empty, so a name there is the player's own; the field itself has to be there.
            if (!entry.is_object() || !entry.contains("sellerLogin") || !entry["sellerLogin"].is_string() || !entry.contains("targetBuyer")
                || !entry["targetBuyer"].is_string() || status >= static_cast<std::int64_t>(std::size(kEscrowStatuses))
                || currency >= static_cast<std::int64_t>(std::size(kEscrowCurrencies)))
            {
                read.Refuse();
                break;
            }
            contract.statusCode = static_cast<int>(status);
            contract.inGame = contract.mode == "InGame";
            contract.directVnd = contract.mode == "DirectVnd";
            contract.hostVnd = contract.mode == "HostVnd";
            if (contract.inGame && pays < price)
                read.Refuse();
            contract.mine = !JsonStr(entry, "sellerLogin").empty();
            contract.buyer = history ? JsonStr(entry, "acceptedByCharacter") : JsonStr(entry, "targetBuyer");
            contract.status = EscrowStatusName(contract.statusCode);
            contract.frozen = frozen || contract.statusCode == 4;
            contract.open = contract.statusCode == 0 && !contract.frozen;
            contract.priceAmount = price;
            const std::string unit = kEscrowCurrencies[currency];
            contract.price = contract.inGame ? EscrowAmount(price, unit) : Grouped(price) + " VND";
            contract.pays = EscrowAmount(pays, unit);
            contract.gets = EscrowAmount(gets, unit);
            contract.until = read.Text(entry, "expiresAtSydney");
            if (contract.directVnd && entry.contains("directVnd") && entry["directVnd"].is_object())
            {
                const auto& dv = entry["directVnd"];
                contract.bankBin = JsonStr(dv, "bankBin");
                contract.bankName = JsonStr(dv, "bankName");
                contract.bankAccountNumber = JsonStr(dv, "bankAccountNumber");
                contract.bankAccountName = JsonStr(dv, "bankAccountName");
                contract.paymentReference = JsonStr(dv, "paymentReference");
                contract.paymentDeadlineSydney = JsonStr(dv, "paymentDeadlineSydney");
                contract.extendedOnce = JsonBool(dv, "extendedOnce");
                contract.sellerBondCoins = JsonLong(dv, "sellerBondCoins");
                contract.serviceFeeCoins = JsonLong(dv, "serviceFeeCoins");
                if (!contract.mine && contract.statusCode == 5
                    && (contract.bankBin.empty() || contract.bankAccountNumber.empty() || contract.paymentReference.empty()))
                    read.Refuse();
            }
            else if (contract.hostVnd && entry.contains("hostVnd") && entry["hostVnd"].is_object())
            {
                const auto& hv = entry["hostVnd"];
                contract.bankBin = JsonStr(hv, "hostBankBin");
                contract.bankName = JsonStr(hv, "hostBankName");
                contract.bankAccountNumber = JsonStr(hv, "hostBankAccountNumber");
                contract.bankAccountName = JsonStr(hv, "hostBankAccountName");
                contract.paymentReference = JsonStr(hv, "paymentReference");
                contract.paymentDeadlineSydney = JsonStr(hv, "paymentDeadlineSydney");
                contract.payoutDueAtSydney = JsonStr(hv, "payoutDueAtSydney");
                contract.payoutStatus = JsonStr(hv, "payoutStatus");
                contract.hostFeeVnd = JsonLong(hv, "hostFeeVnd");
                contract.netSellerPayoutVnd = JsonLong(hv, "netSellerPayoutVnd");
                if (!contract.mine && contract.statusCode == 5
                    && (contract.bankBin.empty() || contract.bankAccountNumber.empty() || contract.paymentReference.empty()))
                    read.Refuse();
            }
            std::vector<std::string> goods;
            itemLines(entry, goods);
            if (const auto zen = read.Number(entry, "escrowedZen"); zen > 0)
                goods.push_back(Grouped(zen) + " Zen");
            jewelLines(entry, "escrowedJewels", goods);
            if (goods.empty())
                read.Refuse();
            contract.goods = JoinGoods(goods);
            list.push_back(std::move(contract));
        }
        return list;
    };

    const bool enabled = read.Flag(j, "enabled");
    m_Contracts.clear();
    m_Lapsed.clear();
    m_History.clear();
    m_Bag.clear();
    m_Currencies.clear();
    m_JewelBalances.clear();
    m_TcCashOuts.clear();
    m_TcLedger.clear();
    Leave();
    bool needsPin = false;
    std::vector<std::string> waiting;
    if (enabled)
    {
        needsPin = read.Flag(j, "requiresPin");
        m_FeePercent = read.Percent(j, "feePercent");
        m_LowestFee = read.Number(j, "minFee");
        m_HighestFee = read.Number(j, "maxFee");
        m_FeePayer = read.Text(j, "feePayer");
        for (const auto& currency : read.List(j, "allowedCurrencies"))
        {
            const std::string name = currency.is_string() ? currency.get<std::string>() : std::string();
            if (std::find(std::begin(kEscrowCurrencies), std::end(kEscrowCurrencies), name) == std::end(kEscrowCurrencies))
                read.Refuse();
            m_Currencies.push_back(name);
        }
        const auto& balances = read.Object(j, "jewelBalances");
        for (const char* jewel : kEscrowJewels)
            m_JewelBalances.push_back(read.Number(balances, jewel));
        for (const auto& entry : read.List(j, "bagItems"))
        {
            BagItem item{static_cast<int>(read.Number(entry, "slot")), read.Both(entry, "name")};
            if (const auto level = read.Number(entry, "level"); level > 0)
                item.name += " +" + std::to_string(level);
            m_Bag.push_back(std::move(item));
        }
        m_DirectVndEnabled = read.Flag(j, "directVndEnabled");
        m_HostVndEnabled = read.Flag(j, "hostVndEnabled");
        m_TradeCreditEnabled = read.Flag(j, "tradeCreditEnabled");

        m_DirectVndServiceFeeCurrency = JsonStr(j, "directVndServiceFeeCurrency", "WCoinC");
        m_DirectVndServiceFeeCoins = JsonLong(j, "directVndServiceFeeCoins");
        m_DirectVndServiceFeePercent = j.contains("directVndServiceFeePercent") && j["directVndServiceFeePercent"].is_number()
                                         ? j["directVndServiceFeePercent"].get<double>() : 0.0;
        m_DirectVndFeePayer = JsonStr(j, "directVndFeePayer", "Seller");
        m_DirectVndMaxSellerBondCoins = JsonLong(j, "directVndMaxSellerBondCoins");

        m_HostVndFeePercent = j.contains("hostVndFeePercent") && j["hostVndFeePercent"].is_number()
                                  ? j["hostVndFeePercent"].get<double>() : 0.0;
        m_HostVndMinFeeVnd = JsonLong(j, "hostVndMinFeeVnd");
        m_HostVndMaxFeeVnd = JsonLong(j, "hostVndMaxFeeVnd");
        m_HostVndPayoutDays = JsonLong(j, "hostVndPayoutDays");
        if (m_HostVndPayoutDays <= 0)
            m_HostVndPayoutDays = 3;

        m_TradeCreditVndPerUnit = JsonLong(j, "tradeCreditVndPerUnit");
        if (m_TradeCreditVndPerUnit <= 0)
            m_TradeCreditVndPerUnit = 1000;
        m_TradeCreditToCoinRate = JsonLong(j, "tradeCreditToCoinRate");
        if (m_TradeCreditToCoinRate <= 0)
            m_TradeCreditToCoinRate = 1;
        m_TradeCreditHoldHours = JsonLong(j, "tradeCreditHoldHours");
        m_TradeCreditFeePercent = j.contains("tradeCreditFeePercent") && j["tradeCreditFeePercent"].is_number()
                                      ? j["tradeCreditFeePercent"].get<double>() : 0.0;
        m_TradeCreditMinFeeUnits = JsonLong(j, "tradeCreditMinFeeUnits");

        m_TcSpendableUnits = 0;
        m_TcGeneralUnits = 0;
        m_TcEligibleCashOutUnits = 0;
        m_TcLockedCashOutUnits = 0;
        m_TcBankLocked = false;
        m_TcVerifiedBankName.clear();
        m_TcVerifiedBankAccountNumber.clear();
        m_TcVerifiedBankAccountName.clear();
        if (j.contains("tradeCreditAccount") && j["tradeCreditAccount"].is_object())
        {
            const auto& tc = j["tradeCreditAccount"];
            m_TcSpendableUnits = JsonLong(tc, "spendableUnits");
            m_TcGeneralUnits = JsonLong(tc, "generalUnits");
            m_TcEligibleCashOutUnits = JsonLong(tc, "eligibleCashOutUnits");
            m_TcLockedCashOutUnits = JsonLong(tc, "lockedCashOutUnits");
            m_TcBankLocked = JsonBool(tc, "bankLocked");
            m_TcVerifiedBankName = JsonStr(tc, "verifiedBankName");
            m_TcVerifiedBankAccountNumber = JsonStr(tc, "verifiedBankAccountNumber");
            m_TcVerifiedBankAccountName = JsonStr(tc, "verifiedBankAccountName");
        }
        for (const auto& co : JsonList(j, "tradeCreditCashOuts"))
        {
            if (m_TcCashOuts.size() >= 5)
                break;
            m_TcCashOuts.push_back({JsonStr(co, "requestId"), JsonStr(co, "status"), JsonLong(co, "netUnits"), JsonLong(co, "netVnd"),
                                    JsonStr(co, "createdAtSydney", JsonStr(co, "createdAtUtc")), JsonStr(co, "payoutReference")});
        }
        for (const auto& le : JsonList(j, "tradeCreditLedger"))
        {
            if (m_TcLedger.size() >= 8)
                break;
            std::string summary = JsonStr(le, "note", JsonStr(le, "reference"));
            m_TcLedger.push_back({JsonStr(le, "entryId"), JsonStr(le, "kind"), JsonLong(le, "units"), std::move(summary),
                                  JsonStr(le, "timestampSydney", JsonStr(le, "timestampUtc"))});
        }

        m_Contracts = contracts("openContracts", false);
        for (const auto& lr : JsonList(j, "lapsedReservations"))
        {
            LapsedReservation lapsed;
            lapsed.contractId = read.Text(lr, "contractId");
            lapsed.sellerCharacter = read.Text(lr, "sellerCharacter");
            lapsed.priceAmount = read.Number(lr, "priceAmount", 1);
            lapsed.paymentReference = read.Text(lr, "paymentReference");
            lapsed.disputeUntilSydney = read.Text(lr, "disputeUntilSydney");
            lapsed.isNoted = read.Flag(lr, "isNoted");
            m_Lapsed.push_back(std::move(lapsed));
        }
        m_History = contracts("historyContracts", true);
        for (const auto& owed : read.List(j, "owedDeliveries"))
        {
            itemLines(owed, waiting);
            if (const auto zen = read.Number(owed, "zen"); zen > 0)
                waiting.push_back(Grouped(zen) + " Zen");
            jewelLines(owed, "jewels", waiting);
            const auto currency = read.Number(owed, "coinCurrency");
            if (const auto coins = read.Number(owed, "coins"); coins > 0)
            {
                if (currency < static_cast<std::int64_t>(std::size(kEscrowCurrencies)))
                    waiting.push_back(EscrowAmount(coins, kEscrowCurrencies[currency]));
                else
                    read.Refuse();
            }
        }
    }

    if ((m_CreateMode == CreateMode::DirectVnd && !m_DirectVndEnabled)
        || (m_CreateMode == CreateMode::HostVnd && !m_HostVndEnabled))
    {
        m_CreateMode = CreateMode::InGame;
    }

    const bool readable = read.Readable();
    if (!readable)
    {
        m_Contracts.clear();
        m_Lapsed.clear();
        m_History.clear();
        m_Bag.clear();
        m_Currencies.clear();
        m_JewelBalances.clear();
        m_TcCashOuts.clear();
        m_TcLedger.clear();
    }
    RefreshLabels();
    const std::string notice = JsonBoth(j, "notice");
    const bool isError = JsonBool(j, "isError");
    if (readable && !notice.empty() && !isError)
    {
        // The last command was done: the next one is a new one, even with the same fields.
        m_UnansweredCommand.clear();
        if (m_CreateSent)
        {
            m_ChosenSlots.clear();
            SyncField(b, &EscrowRmlModel::zenInput, "zen_input", Rml::String());
            SyncField(b, &EscrowRmlModel::jewelInput, "jewel_input", Rml::String());
            SyncField(b, &EscrowRmlModel::priceInput, "price_input", Rml::String());
            SyncField(b, &EscrowRmlModel::bondInput, "bond_input", Rml::String());
            SyncField(b, &EscrowRmlModel::webhookInput, "webhook_input", Rml::String());
        }
    }
    if (readable)
        m_CreateSent = false;
    std::erase_if(m_ChosenSlots, [this](int slot) {
        return std::none_of(m_Bag.begin(), m_Bag.end(), [slot](const BagItem& item) { return item.slot == slot; });
    });
    if (std::find(m_Currencies.begin(), m_Currencies.end(), m_Currency) == m_Currencies.end())
        m_Currency = m_Currencies.empty() ? std::string() : m_Currencies.front();

    const bool works = readable && enabled;
    SyncField(b, &EscrowRmlModel::loading, "loading", false);
    SyncField(b, &EscrowRmlModel::ready, "ready", works);
    SyncField(b, &EscrowRmlModel::isOff, "is_off", readable && !enabled);
    SyncField(b, &EscrowRmlModel::needsPin, "needs_pin", works && needsPin);
    SyncField(b, &EscrowRmlModel::hasWebNote, "has_web_note", false);
    SyncField(b, &EscrowRmlModel::hasClaim, "has_claim", works && !waiting.empty());
    SyncField(b, &EscrowRmlModel::claimText, "claim_text", Rml::String(Fill(Tx("Waiting for you: %s.", "Đang chờ bạn nhận: %s."), {JoinGoods(waiting)})));
    SyncField(b, &EscrowRmlModel::statusText, "status_text", readable ? Rml::String(notice) : UnreadableAnswer());
    if (works && JsonBool(j, "openWindow"))
    {
        // The chat command /contract <name>.
        m_Tab = Tab::Create;
        SyncField(b, &EscrowRmlModel::buyerInput, "buyer_input", Rml::String(JsonStr(j, "prefillTarget")));
        if (!m_Open)
        {
            m_Open = true;
            UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
        }
    }
    ShowRows();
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
    SyncField(b, &LeftoversRmlModel::offLabel, "off_label", Tx("Combining leftovers is off on this server.", "Đổi đồ dư đang tắt trên server này."));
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
            row.reason = reason == "recipeDisabled" ? Tx("Switched off by the server.", "Server đang tắt công thức này.")
                         : reason == "adminCap"     ? Fill(Tx("Box +%s is not allowed on this server.", "Server chưa cho phép hộp +%s."), {box})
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
