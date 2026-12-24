// The windows which move money and items: their buttons send exactly what the server reads, and nothing at all while a
// row isn't completely known. The answers are the server's own (server-answers/*.json).

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "UI/Hnmo/HnmoMoneyAnswer.h"

#include <functional>
#include <utility>
#include <vector>

namespace
{
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetUILocale();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetUILocale(language); }
    ~Language() { GameConfig::GetInstance().SetUILocale(before); }
};

template <typename Window>
bool ShowText(Window& window, std::uint8_t subCode, const std::string& json)
{
    const auto packet = AnswerPacket(subCode, json);
    return window.HandlePacket(packet.data(), packet.size());
}

// The commands a window sends while this lives.
template <typename Window, typename Command>
struct Sent
{
    Window& window;
    std::vector<Command> commands;
    explicit Sent(Window& target) : window(target)
    {
        window.SetCommandSenderForTesting([this](const Command& command) { commands.push_back(command); });
    }
    ~Sent() { window.SetCommandSenderForTesting(nullptr); }
};

// The answer once per field of an object, each time without that field.
void WithoutEachField(const std::string& answer, const nlohmann::json::json_pointer& object,
                      const std::vector<std::string>& fields, const std::function<void(const std::string&)>& check)
{
    for (const std::string& field : fields)
    {
        CAPTURE(field);
        auto json = nlohmann::json::parse(answer);
        REQUIRE(json[object].erase(field) == 1);
        check(json.dump());
    }
}
} // namespace

TEST_CASE("a typed amount is a whole number between the two [ui][hnmo]")
{
    using mu::ui::hnmo::TypedNumber;
    CHECK(TypedNumber("1", 1, 50) == 1);
    CHECK(TypedNumber("50", 1, 50) == 50);
    for (const char* wrong : {"", "0", "51", "-1", "1.5", "2x", " 2", "99999999999999999999"})
    {
        CAPTURE(wrong);
        CHECK_FALSE(TypedNumber(wrong, 1, 50).has_value());
    }
}

TEST_CASE("the jewel bank shows the balances and sends the server's commands [ui][hnmo]")
{
    using mu::ui::hnmo::JewelBankCommand;
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoJewelBankWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<mu::ui::hnmo::CHnmoJewelBankWindow, JewelBankCommand> sent(window);
    const auto show = [&window] { REQUIRE(ShowText(window, 0x3B, Answer("jewel-bank"))); };

    show();
    CHECK(model.ready);
    REQUIRE(model.rows.size() == 3); // the one the host switched off is left out
    CHECK(model.rows[0].name == "Jewel of Bless");
    CHECK(model.rows[0].balance == "In the bank: 234 / 1,000");
    CHECK(model.rows[0].boundBalance == "Bound: 7 / 1,000");
    CHECK(model.rows[0].bagSlot == 31); // the free one before the bound one
    CHECK(model.rows[0].depositLabel == "Deposit 1");
    CHECK(model.rows[1].depositLabel == "Deposit 1 (bound)");
    CHECK_FALSE(model.rows[1].canWithdraw);
    CHECK(model.rows[2].bagSlot == -1);
    CHECK(model.feeText == "Deposit fee: 0 Zen. Withdrawal fee: 1,500 Zen.");
    CHECK(model.masterText.find("Spent: 11. Free: 2. Price: 10,000,000 Zen + 50 ") == 0);
    CHECK(model.depositAllLabel == "Deposit all jewels of the bag (3, 2 bound)");
    CHECK(model.statusText == "Deposited.");

    window.Refresh();
    show();
    window.Deposit("bless");
    show();
    window.DepositAll();
    show();
    window.TypeAmountForTesting("5");
    window.Withdraw("bless", false);
    show();
    window.Withdraw("bless", true);
    show();
    window.ClearMaster();
    CHECK(sent.commands == std::vector<JewelBankCommand>{{1, 0, 0, ""}, {2, 31, 1, "bless"}, {3, 0, 0, ""},
                                                        {4, 0, 5, "bless"}, {4, 0, 5, "bound:bless"}, {5, 0, 0, ""}});

    Language vietnamese(L"vi");
    show();
    CHECK(model.rows[0].name.find("Ng\xE1\xBB\x8D\x63") == 0);
}

TEST_CASE("the jewel bank sends nothing for what it can't do or doesn't know [ui][hnmo]")
{
    using mu::ui::hnmo::JewelBankCommand;
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoJewelBankWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<mu::ui::hnmo::CHnmoJewelBankWindow, JewelBankCommand> sent(window);
    const auto pressAll = [&window] {
        window.TypeAmountForTesting("1");
        for (const char* key : {"bless", "soul", "chaos"})
        {
            window.Deposit(key);
            window.Withdraw(key, false);
            window.Withdraw(key, true);
        }
        window.DepositAll();
        window.ClearMaster();
    };
    const std::string answer = Answer("jewel-bank");

    REQUIRE(ShowText(window, 0x3B, answer));
    window.Deposit("chaos");          // none in the bag
    window.Withdraw("chaos", false);  // none in the bank
    window.Withdraw("soul", true);    // no bound one
    window.Withdraw("life", false);   // switched off
    window.TypeAmountForTesting("51");
    window.Withdraw("bless", false);
    CHECK(model.statusText == "Enter an amount from 1 to 50.");
    CHECK(sent.commands.empty());

    // A second press before the answer sends nothing.
    window.TypeAmountForTesting("1");
    window.Withdraw("bless", false);
    pressAll();
    CHECK(sent.commands.size() == 1);
    sent.commands.clear();

    const auto unreadable = [&](const std::string& json) {
        REQUIRE(ShowText(window, 0x3B, json));
        CHECK_FALSE(model.ready);
        CHECK(model.rows.empty());
        CHECK(model.statusText.find("could not be read completely") != std::string::npos);
        pressAll();
        CHECK(sent.commands.empty());
    };
    WithoutEachField(answer, "/jewels/1"_json_pointer, {"key", "boundKey", "nameEn", "balance", "boundBalance", "maxCapacity", "enabled"}, unreadable);
    WithoutEachField(answer, "/bagJewels/0"_json_pointer, {"slot", "key", "bound"}, unreadable);
    WithoutEachField(answer, "/rules"_json_pointer, {"depositZenFee", "withdrawZenFee", "clearMasterZen", "clearMasterCoins", "clearMasterCoinType", "allowClearMasterSkills"}, unreadable);
    WithoutEachField(answer, "/master"_json_pointer, {"spentPoints", "freePoints"}, unreadable);
    WithoutEachField(answer, ""_json_pointer, {"enabled", "jewels", "bagJewels", "rules", "master"}, unreadable);

    REQUIRE(ShowText(window, 0x3B, Answer("jewel-bank-off")));
    CHECK(model.isOff);
    CHECK(model.statusText.empty());
    pressAll();
    CHECK(sent.commands.empty());
}

TEST_CASE("the market shows each listing whole and sends the server's commands [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoMarketWindow;
    using mu::ui::hnmo::MarketCommand;
    Language english(L"Eng");
    auto& window = CHnmoMarketWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoMarketWindow, MarketCommand> sent(window);
    window.TypeForTesting("", "");
    const auto show = [&window](bool paid) {
        auto json = nlohmann::json::parse(Answer("market"));
        json["accessPaid"] = paid;
        REQUIRE(ShowText(window, 0x39, json.dump()));
    };

    window.ShowTab(CHnmoMarketWindow::Tab::Browse);
    show(false);
    CHECK(model.ready);
    CHECK(model.statusText == "Listed.");
    REQUIRE(model.rows.size() == 2);
    CHECK(model.rows[0].id == "generated-2");
    CHECK(model.rows[0].button == "Take back");
    CHECK(model.rows[0].price == "75 Goblin Points");
    CHECK(model.rows[1].name == "Katana +7 +Skill +Luck +12 (Excellent)");
    CHECK(model.rows[1].price == "1,500,000 Zen");
    CHECK(model.rows[1].details.find("Seller: Knight. Until ") == 0);
    CHECK_FALSE(model.rows[1].enabled); // the access isn't paid
    CHECK(model.offersSelling);
    CHECK(model.offersBuying);
    CHECK(model.paySellingLabel == "Sell and buy: 1,000 W Coin (C)");
    CHECK(model.payBuyingLabel == "Buy only: 200 W Coin (C)");
    CHECK(model.claimText == "Waiting for you: 0 items, 9,750 Zen.");

    window.Press("generated-1"); // not paid: no question, nothing sent
    CHECK_FALSE(model.confirming);
    window.PayAccess(true);
    show(false);
    window.PayAccess(false);
    show(false);
    window.Press("generated-2");
    show(true);
    window.Claim();
    show(true);
    CHECK_FALSE(model.hasAccessBar);
    sent.commands.push_back({}); // marks where buying begins
    window.Press("generated-1");
    CHECK(model.confirming);
    CHECK(model.confirmText == "Buy Katana +7 +Skill +Luck +12 (Excellent) for 1,500,000 Zen from Knight?");
    window.Back();
    window.Confirm(); // the question was left
    window.Press("generated-1");
    CHECK(sent.commands.size() == 5);
    window.Confirm();
    window.Confirm();
    show(true);

    window.ShowTab(CHnmoMarketWindow::Tab::Sell);
    REQUIRE(model.bag.size() == 1); // the banned one is left out
    CHECK(model.bag[0].name == "Bronze Helm +3");
    window.TypeForTesting("", "1000");
    window.List(); // no item is chosen
    window.ChooseItem(12);
    CHECK(model.previewText == "Bronze Helm +3: you get 975 Zen when it is sold (fee 25). Listing costs 10,000 Zen.");
    window.NextSellCurrency();
    window.NextSellCurrency();
    CHECK(model.sellCurrencyLabel == "Goblin Points"); // the one switched off is passed over
    for (const char* wrong : {"", "0", "-5", "12a", "2000000001"})
    {
        CAPTURE(wrong);
        window.TypeForTesting("", wrong);
        CHECK_FALSE(model.canList);
        window.List();
    }
    window.TypeForTesting("", "2000000000");
    window.List();
    window.List();
    window.Refresh();

    using Type = HnmoMarketActionType;
    CHECK(static_cast<int>(Type::Request) == 1);
    CHECK(static_cast<int>(Type::List) == 2);
    CHECK(static_cast<int>(Type::Buy) == 3);
    CHECK(static_cast<int>(Type::Cancel) == 4);
    CHECK(static_cast<int>(Type::Claim) == 5);
    CHECK(static_cast<int>(Type::PayAccess) == 6);
    CHECK(static_cast<int>(Type::PayBuyerAccess) == 7);
    CHECK(sent.commands == std::vector<MarketCommand>{{Type::PayAccess}, {Type::PayBuyerAccess}, {Type::Cancel, 0, 0, 0, "generated-2"},
                                                     {Type::Claim}, {}, {Type::Buy, 0, 0, 0, "generated-1"},
                                                     {Type::List, 12, 3, 2000000000u, ""}, {Type::Request}});

    show(true);
    window.ShowTab(CHnmoMarketWindow::Tab::Mine);
    CHECK(model.rows.size() == 1);
    window.ShowTab(CHnmoMarketWindow::Tab::Browse);
    window.TypeForTesting("katana", "");
    CHECK(model.rows.size() == 1);
    window.TypeForTesting("", "");
    window.NextFilter();
    CHECK(model.currencyLabel == "Zen");
    CHECK(model.rows.size() == 1);
    window.NextFilter();
    window.NextFilter();
    window.NextFilter();
    CHECK(model.currencyLabel == "All");
}

TEST_CASE("the market sends nothing while a listing isn't completely read [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoMarketWindow;
    using mu::ui::hnmo::MarketCommand;
    Language english(L"Eng");
    auto& window = CHnmoMarketWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoMarketWindow, MarketCommand> sent(window);
    auto paid = nlohmann::json::parse(Answer("market"));
    paid["accessPaid"] = true;
    const std::string answer = paid.dump();

    const auto refused = [&](const std::string& json) {
        // The question was open and an item chosen when the bad answer came.
        REQUIRE(ShowText(window, 0x39, answer));
        window.TypeForTesting("", "1000");
        window.ChooseItem(12);
        window.Press("generated-1");
        CHECK(model.confirming);
        REQUIRE(ShowText(window, 0x39, json));
        CHECK_FALSE(model.ready);
        CHECK_FALSE(model.confirming);
        CHECK(model.rows.empty());
        CHECK(model.bag.empty());
        window.Confirm();
        window.Press("generated-1");
        window.Press("generated-2");
        window.Claim();
        window.PayAccess(true);
        window.PayAccess(false);
        window.ChooseItem(12);
        window.List();
        CHECK(sent.commands.empty());
    };
    const auto unreadable = [&](const std::string& json) {
        refused(json);
        CHECK(model.statusText.find("could not be read completely") != std::string::npos);
    };
    WithoutEachField(answer, "/listings/1"_json_pointer, {"id", "sellerName", "isMine", "currency", "currencyCode", "price", "expiresAt", "item"}, unreadable);
    WithoutEachField(answer, "/listings/1/item"_json_pointer, {"NameEn", "Level", "Skill", "Luck", "OptionLevel", "ExcellentOptions"}, unreadable);
    WithoutEachField(answer, "/bagItems/0"_json_pointer, {"slot", "level", "nameEn", "banned"}, unreadable);
    WithoutEachField(answer, "/rules"_json_pointer, {"allowZen", "allowGoblinPoints", "feePercent", "listingZenFee", "accessFee", "buyerAccessFee", "accessCoin"}, unreadable);
    WithoutEachField(answer, ""_json_pointer, {"enabled", "accessPaid", "buyerAccessPaid", "listings", "bagItems", "deliveries", "pendingZen", "rules"}, unreadable);
    for (const auto& [path, value] : std::vector<std::pair<const char*, nlohmann::json>>{
             {"/listings/1/price", 0}, {"/listings/1/price", "1500000"}, {"/listings/1/currencyCode", 3}, {"/listings/1/currencyCode", 4}, {"/listings/1/sellerName", ""}})
    {
        CAPTURE(path);
        auto json = nlohmann::json::parse(answer);
        json[nlohmann::json::json_pointer(path)] = value;
        unreadable(json.dump());
    }

    refused(Answer("market-off"));
    CHECK(model.isOff);
}

TEST_CASE("the leftovers window combines and exchanges with the server's numbers [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoLeftoversWindow;
    using mu::ui::hnmo::IdCommand;
    Language english(L"Eng");
    auto& window = CHnmoLeftoversWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoLeftoversWindow, IdCommand> sent(window);
    const std::string answer = Answer("leftovers");
    const auto json = nlohmann::json::parse(answer);
    const std::string offer = json["offers"][0]["id"];
    const std::string missing = json["offers"][1]["id"];

    window.ShowTab(true);
    REQUIRE(ShowText(window, 0x41, answer));
    CHECK(model.ready);
    CHECK(model.statusText == "Combined.");
    CHECK(model.capText == "Highest box now: +3");
    REQUIRE(model.rows.size() == json["recipes"].size());
    CHECK(model.rows[0].reason == "Materials are missing.");
    CHECK_FALSE(model.rows[0].enabled);
    CHECK(model.rows[1].name == "Box +2 x2 + JoL + JoC -> Box +3 (90%)");
    CHECK(model.rows[1].needs == "Box of Kundun +2 2/2, Jewel of Life 1/1, Jewel of Creation 1/1, 1,000,000 Zen");
    CHECK(model.rows[1].enabled);
    CHECK(model.rows[2].reason == "Opens with box +4 of the season.");
    window.ShowTab(false);
    CHECK(model.rows.size() == 2);
    CHECK(model.rows[0].enabled);

    window.Act(1, "box-1-to-2"); // materials are missing
    window.Act(2, "box-2-to-3"); // not an exchange
    window.Act(2, missing);
    CHECK(sent.commands.empty());
    window.Act(1, "box-2-to-3");
    window.Act(1, "box-2-to-3"); // waits for the answer
    REQUIRE(ShowText(window, 0x41, answer));
    window.Act(2, offer);
    window.Refresh();
    CHECK(sent.commands == std::vector<IdCommand>{{1, "box-2-to-3"}, {2, offer}, {0, ""}});
    sent.commands.clear();

    const auto unreadable = [&](const std::string& text) {
        REQUIRE(ShowText(window, 0x41, text));
        CHECK_FALSE(model.ready);
        CHECK(model.rows.empty());
        window.Act(1, "box-2-to-3");
        window.Act(2, offer);
        CHECK(sent.commands.empty());
    };
    WithoutEachField(answer, "/recipes/1"_json_pointer, {"id", "nameEn", "successRatePercent", "zenCost", "inputs", "canCombine"}, unreadable);
    WithoutEachField(answer, "/recipes/1/inputs/0"_json_pointer, {"nameEn", "have", "count"}, unreadable);
    WithoutEachField(answer, "/offers/0"_json_pointer, {"id", "nameEn", "enabled", "have", "inputCount", "canExchange"}, unreadable);
    WithoutEachField(answer, ""_json_pointer, {"enabled", "recipes", "offers"}, unreadable);
}

TEST_CASE("the mount chain forges, activates and salvages with the server's numbers [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoMountChainWindow;
    using mu::ui::hnmo::IdCommand;
    Language english(L"Eng");
    auto& window = CHnmoMountChainWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoMountChainWindow, IdCommand> sent(window);
    const std::string answer = Answer("mount-chain");
    const auto show = [&] { REQUIRE(ShowText(window, 0x43, answer)); };

    show();
    CHECK(model.ready);
    CHECK(model.statusText == "Forged.");
    CHECK(model.shardsText == "Mount shards: 9");
    REQUIRE(model.rows.size() == 5);
    CHECK(model.rows[0].state == "in use");
    CHECK(model.rows[0].bonus == "+5 PvE defence, +2% EXP, +5% Zen, salvage: 2 shards");
    CHECK(model.rows[1].cost == "Cost: 6 shards, 1x Horn of Uniria, 1,500,000 Zen. In your bag: 0");
    CHECK(model.rows[1].canCraft);

    window.Act(2, "horn-uniria"); // it is in use already
    window.Act(1, "fenrir-wolf");
    window.Act(3, "dinorant");
    CHECK(sent.commands.empty());
    window.Act(1, "dinorant");
    window.Act(1, "dinorant"); // waits for the answer
    show();
    window.Act(3, "horn-uniria");
    window.Refresh();
    auto other = nlohmann::json::parse(answer);
    other["activeTierId"] = "";
    REQUIRE(ShowText(window, 0x43, other.dump()));
    window.Act(2, "horn-uniria");
    CHECK(sent.commands == std::vector<IdCommand>{{1, "dinorant"}, {3, "horn-uniria"}, {0, ""}, {2, "horn-uniria"}});
    sent.commands.clear();

    const auto unreadable = [&](const std::string& text) {
        REQUIRE(ShowText(window, 0x43, text));
        CHECK_FALSE(model.ready);
        CHECK(model.rows.empty());
        window.Act(1, "dinorant");
        window.Act(3, "horn-uniria");
        CHECK(sent.commands.empty());
    };
    WithoutEachField(answer, "/tiers/1"_json_pointer, {"id", "nameEn", "shardsRequired", "previousMountsRequired", "zenCost", "shardsOnSalvage", "bagDuplicates", "unlocked", "canCraft"}, unreadable);
    WithoutEachField(answer, ""_json_pointer, {"enabled", "shards", "tiers"}, unreadable);
}

TEST_CASE("the escrow locks, accepts, takes back and claims with the server's numbers [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::EscrowAction;
    using mu::ui::hnmo::EscrowCommand;
    using Tab = CHnmoEscrowWindow::Tab;
    Language english(L"Eng");
    auto& window = CHnmoEscrowWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> sent(window);
    const auto show = [&window](bool failed = false) {
        auto json = nlohmann::json::parse(Answer("escrow"));
        json["jewelBalances"]["JewelSoul"] = 40;
        json["isError"] = failed;
        REQUIRE(ShowText(window, 0x4D, json.dump()));
    };
    // The id which makes a command unique is new each time, so it is taken out and returned.
    const auto last = [&sent](std::string& id) {
        auto json = nlohmann::json::parse(sent.commands.back().payload);
        id = json.at("clientRequestId").get<std::string>();
        json.erase("clientRequestId");
        return json.dump();
    };

    CHECK(static_cast<int>(EscrowAction::Request) == 0);
    CHECK(static_cast<int>(EscrowAction::Create) == 1);
    CHECK(static_cast<int>(EscrowAction::Accept) == 2);
    CHECK(static_cast<int>(EscrowAction::Cancel) == 3);
    CHECK(static_cast<int>(EscrowAction::Claim) == 4);

    window.TypeForTesting({});
    window.ShowTab(Tab::Open);
    show();
    CHECK(model.ready);
    CHECK(model.needsPin);
    CHECK_FALSE(model.hasWebNote);
    CHECK(model.statusText == "Contract created.");
    CHECK(model.claimText == "Waiting for you: 9,750 Zen.");
    REQUIRE(model.rows.size() == 3);
    CHECK(model.rows[0].goods == "7,000 Zen");
    CHECK(model.rows[0].button == "Take back");
    CHECK(model.rows[0].price == "Price: 1,000 Zen. You get 987 Zen.");
    CHECK(model.rows[0].details == "Open. Seller: Elf. Until 2026-12-26 12:00 Sydney. Only for Knight.");
    CHECK(model.rows[1].goods == "Katana +7 +Skill +Luck +12 (Excellent), 5,000 Zen, 2 Jewel of Bless");
    CHECK(model.rows[1].price == "Price: 1,200 W Coin (C). The buyer pays 1,215 W Coin (C).");
    CHECK(model.rows[1].enabled);
    CHECK_FALSE(model.rows[2].hasButton); // paid in VND: only in the web game
    CHECK(model.rows[2].price == "Price: 50,000 VND, only in the web game.");

    window.Press("C-VND");
    window.Press("unknown");
    window.Confirm();
    CHECK(sent.commands.empty());
    window.Press("generated-2");
    window.Press("generated-2"); // waits for the answer
    show();
    window.Claim();
    window.Claim();
    show();
    CHECK(sent.commands == std::vector<EscrowCommand>{{EscrowAction::Cancel, R"({"contractId":"generated-2"})"}, {EscrowAction::Claim, "{}"}});

    window.Press("generated-1");
    CHECK(model.confirming);
    CHECK(model.confirmText == "Pay 1,215 W Coin (C) to Knight and get: Katana +7 +Skill +Luck +12 (Excellent), 5,000 Zen, 2 Jewel of Bless?");
    window.Back();
    window.Confirm();
    CHECK(sent.commands.size() == 2);
    CHnmoEscrowWindow::Typed typed;
    typed.pin = "0000";
    window.TypeForTesting(typed);
    window.Press("generated-1");
    window.Confirm();
    window.Confirm();
    REQUIRE(sent.commands.size() == 3);
    CHECK(sent.commands.back().action == EscrowAction::Accept);
    std::string first;
    std::string second;
    CHECK(last(first) == R"({"confirmHighValue":true,"contractId":"generated-1","pin":"0000"})");
    CHECK(first.size() == 16);
    show(true); // refused: the same command again keeps its id
    window.Press("generated-1");
    window.Confirm();
    last(second);
    CHECK(first == second);
    show(); // done: a new command gets a new one
    window.Press("generated-1");
    window.Confirm();
    last(second);
    CHECK(first != second);
    show();

    window.ShowTab(Tab::Create);
    window.TypeForTesting({});
    REQUIRE(model.bag.size() == 2);
    CHECK(model.bag[0].name == "Bronze Helm +3");
    const auto before = sent.commands.size();
    window.Create();
    CHECK_FALSE(model.confirming);
    typed = {};
    typed.price = "1000";
    typed.zen = "5000";
    typed.buyer = " Knight ";
    window.NextCurrency();
    CHECK(model.currencyButton == "W Coin (C)");
    for (const char* wrong : {"", "0", "-5", "1x", "2000000001"})
    {
        CAPTURE(wrong);
        auto bad = typed;
        bad.price = wrong;
        window.TypeForTesting(bad);
        CHECK_FALSE(model.canCreate);
        window.Create();
        window.Confirm();
    }
    for (auto field : {&CHnmoEscrowWindow::Typed::zen, &CHnmoEscrowWindow::Typed::jewels, &CHnmoEscrowWindow::Typed::hours})
    {
        auto bad = typed;
        bad.*field = "1x";
        window.TypeForTesting(bad);
        CHECK_FALSE(model.canCreate);
    }
    window.NextJewel(); // soul: 40 in the bank
    CHECK(model.jewelButton == "Jewel of Soul (40)");
    auto tooMany = typed;
    tooMany.jewels = "41";
    window.TypeForTesting(tooMany);
    CHECK_FALSE(model.canCreate);
    CHECK(sent.commands.size() == before);

    window.TypeForTesting(typed);
    CHECK(model.previewText == "The buyer pays 1,012 W Coin (C), you get 987 W Coin (C).");
    window.Create();
    CHECK(model.confirmText.find("Lock these goods for the price of 1,000 W Coin (C): 5,000 Zen?") == 0);
    CHECK(sent.commands.size() == before); // the question comes first
    window.Confirm();
    REQUIRE(sent.commands.size() == before + 1);
    CHECK(sent.commands.back().action == EscrowAction::Create);
    // EscrowTests.TheDesktopGamesCommandsLockAndReturnTheGoodsOnceAsync gives the server this text.
    CHECK(last(first) == R"({"confirmHighValue":true,"deadlineHours":24,"escrowedZen":5000,"priceAmount":1000,"priceCurrency":"WCoinC","targetBuyer":"Knight"})");
    show();
    CHECK(model.zenInput.empty()); // done: nothing is left to lock twice
    CHECK(model.priceInput.empty());

    typed = {};
    typed.price = "7";
    typed.jewels = "40";
    window.TypeForTesting(typed);
    window.ChooseItem(12);
    window.ChooseItem(30);
    window.ChooseItem(30);
    window.ChooseItem(99); // not in the bag
    window.Create();
    window.Confirm();
    CHECK(last(first) == R"({"confirmHighValue":true,"deadlineHours":24,"escrowedJewelKey":"JewelSoul","escrowedJewelQty":40,"priceAmount":7,"priceCurrency":"WCoinC","slots":[12]})");
    show();
    window.NextJewel();
    window.NextJewel();
    window.NextJewel();
    window.NextJewel();
    window.NextCurrency();
    window.NextCurrency();
    CHECK(model.currencyButton == "Zen");

    window.ShowTab(Tab::History);
    REQUIRE(model.rows.size() == 1);
    CHECK(model.rows[0].price == "Price: 3 Jewel of Soul.");
    CHECK(model.rows[0].details == "Cancelled. Seller: Elf. Buyer: -.");
    CHECK_FALSE(model.rows[0].hasButton);

    // /contract Knight: the window opens at a new contract for that player.
    window.TypeForTesting({});
    window.ShowTab(Tab::Open);
    auto json = nlohmann::json::parse(Answer("escrow"));
    json["openWindow"] = true;
    json["prefillTarget"] = "Knight";
    REQUIRE(ShowText(window, 0x4D, json.dump()));
    CHECK(window.IsOpen());
    CHECK(model.isCreate);
    CHECK(model.buyerInput == "Knight");
    window.Close();
    window.ShowTab(Tab::Open);
}

TEST_CASE("the escrow never sends a text longer than its packet [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::EscrowCommand;
    Language english(L"Eng");
    auto& window = CHnmoEscrowWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> sent(window);
    auto json = nlohmann::json::parse(Answer("escrow"));
    json["allowedCurrencies"] = {"JewelCreation"};
    json["jewelBalances"]["JewelBless"] = 999999;
    for (int slot = 60; slot < 65; ++slot)
        json["bagItems"].push_back({{"slot", slot}, {"nameEn", "Ring"}, {"nameVi", "Ring"}, {"level", 0}});
    REQUIRE(ShowText(window, 0x4D, json.dump()));
    window.ShowTab(CHnmoEscrowWindow::Tab::Create);
    CHnmoEscrowWindow::Typed typed{"", "0000", "2000000000", "999999", "TenLetters", "2000000000", "9999"};
    window.TypeForTesting(typed);
    for (int slot = 60; slot < 65; ++slot)
        window.ChooseItem(slot);
    window.ChooseItem(12); // a sixth item isn't taken
    CHECK_FALSE(model.bag[0].selected);
    window.Create();
    CHECK(model.confirming);
    window.Confirm();
    CHECK(sent.commands.empty());
    CHECK(model.ready);
    CHECK(model.statusText.find("too long to send") != std::string::npos);

    typed.jewels.clear(); // without the jewels it fits
    window.TypeForTesting(typed);
    window.Create();
    window.Confirm();
    REQUIRE(sent.commands.size() == 1);
    CHECK(sent.commands[0].payload.size() <= CHnmoEscrowWindow::kLongestPayload);
    window.TypeForTesting({});
}

TEST_CASE("the escrow sends nothing while a contract isn't completely read [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::EscrowCommand;
    Language english(L"Eng");
    auto& window = CHnmoEscrowWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> sent(window);
    const std::string answer = Answer("escrow");
    CHnmoEscrowWindow::Typed typed;
    typed.price = "1000";
    typed.zen = "5000";

    const auto refused = [&](const std::string& json) {
        // The question was open when the bad answer came.
        REQUIRE(ShowText(window, 0x4D, answer));
        window.ShowTab(CHnmoEscrowWindow::Tab::Open);
        window.TypeForTesting(typed);
        window.Press("generated-1");
        CHECK(model.confirming);
        REQUIRE(ShowText(window, 0x4D, json));
        CHECK_FALSE(model.ready);
        CHECK_FALSE(model.confirming);
        CHECK(model.rows.empty());
        CHECK(model.bag.empty());
        window.Confirm();
        window.Press("generated-1");
        window.Press("generated-2");
        window.Claim();
        window.ChooseItem(12);
        window.Create();
        window.Confirm();
        CHECK(sent.commands.empty());
    };
    const auto unreadable = [&](const std::string& json) {
        refused(json);
        CHECK(model.statusText.find("could not be read completely") != std::string::npos);
    };
    WithoutEachField(answer, "/openContracts/1"_json_pointer,
                     {"contractId", "mode", "status", "sellerLogin", "sellerCharacter", "targetBuyer", "items", "escrowedZen", "escrowedJewels",
                      "priceCurrency", "priceAmount", "buyerTotalDebit", "netSellerProceeds", "frozenByAdmin", "expiresAtSydney"}, unreadable);
    WithoutEachField(answer, "/openContracts/1/items/0"_json_pointer, {"nameEn", "level", "skill", "luck", "optionLevel", "excellentOptions"}, unreadable);
    WithoutEachField(answer, "/openContracts/1/escrowedJewels/0"_json_pointer, {"jewelKey", "quantity"}, unreadable);
    WithoutEachField(answer, "/bagItems/0"_json_pointer, {"slot", "level", "nameEn"}, unreadable);
    WithoutEachField(answer, "/owedDeliveries/0"_json_pointer, {"items", "zen", "jewels", "coinCurrency", "coins"}, unreadable);
    WithoutEachField(answer, "/jewelBalances"_json_pointer, {"JewelBless", "JewelLife"}, unreadable);
    WithoutEachField(answer, ""_json_pointer,
                     {"enabled", "requiresPin", "feePercent", "minFee", "maxFee", "feePayer", "allowedCurrencies", "jewelBalances", "bagItems",
                      "openContracts", "historyContracts", "owedDeliveries", "directVndEnabled", "hostVndEnabled", "tradeCreditEnabled"}, unreadable);
    for (const auto& [path, value] : std::vector<std::pair<const char*, nlohmann::json>>{
             {"/openContracts/1/priceAmount", 0}, {"/openContracts/1/priceAmount", "1200"}, {"/openContracts/1/buyerTotalDebit", 1},
             {"/openContracts/1/priceCurrency", 10}, {"/openContracts/1/status", 8}, {"/openContracts/0/escrowedZen", 0},
             {"/allowedCurrencies/0", "Gold"}})
    {
        CAPTURE(path);
        auto json = nlohmann::json::parse(answer);
        json[nlohmann::json::json_pointer(path)] = value;
        unreadable(json.dump());
    }

    refused(R"({"enabled":false})");
    CHECK(model.isOff);

    // One which the host froze is shown, but can't be accepted.
    auto frozen = nlohmann::json::parse(answer);
    frozen["openContracts"][1]["status"] = 4;
    frozen["openContracts"][1]["frozenByAdmin"] = true;
    REQUIRE(ShowText(window, 0x4D, frozen.dump()));
    CHECK_FALSE(model.rows[1].enabled);
    window.Press("generated-1");
    CHECK_FALSE(model.confirming);
    window.TypeForTesting({});
}

TEST_CASE("the Arena points shop buys the item which was asked about, once [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoArenaWindow;
    Language english(L"Eng");
    auto& window = CHnmoArenaWindow::Instance();
    const auto& model = window.ModelForTesting();
    std::vector<std::pair<int, int>> sent;
    window.SetCommandSenderForTesting([&sent](std::uint8_t action, std::uint8_t index) { sent.emplace_back(action, index); });
    auto json = nlohmann::json::parse(Answer("arena-home"));
    json["shop"]["points"] = 80;
    const std::string answer = json.dump();

    REQUIRE(ShowText(window, 0x53, answer));
    REQUIRE(model.shop.size() > 3);
    CHECK(model.shop[1].name == "Jewel of Soul");
    CHECK(model.shop[1].price == "80 points");
    CHECK(model.shop[1].enabled);
    CHECK_FALSE(model.shop[3].enabled); // costs 120
    window.PressShopItem(3);
    window.PressShopItem(-1);
    window.PressShopItem(static_cast<int>(model.shop.size()));
    CHECK_FALSE(model.confirming);
    window.PressShopItem(1);
    CHECK(model.confirmText == "Buy Jewel of Soul for 80 Arena points?");
    window.Back();
    window.Confirm();
    CHECK(sent.empty());
    window.PressShopItem(1);
    window.Confirm();
    window.Confirm();
    window.PressShopItem(1); // waits for the answer
    window.Confirm();
    CHECK(sent == std::vector<std::pair<int, int>>{{4, 1}}); // HnmoArenaTravelRequest: 4 buys the item of this index

    const auto unreadable = [&](const std::string& bad) {
        REQUIRE(ShowText(window, 0x53, answer));
        window.PressShopItem(1);
        REQUIRE(ShowText(window, 0x53, bad));
        CHECK_FALSE(model.confirming);
        CHECK(model.shop.empty());
        CHECK(model.answerText.find("could not be read completely") != std::string::npos);
        window.PressShopItem(1);
        window.Confirm();
        CHECK(sent.size() == 1);
    };
    WithoutEachField(answer, "/shop"_json_pointer, {"points", "items"}, unreadable);
    WithoutEachField(answer, "/shop/items/1"_json_pointer, {"index", "NameEn", "Price", "Level"}, unreadable);
    json["shop"]["items"][1]["index"] = 2;
    unreadable(json.dump());
    window.SetCommandSenderForTesting(nullptr);
}

// The game itself showed this: a "change" event comes before the bound text is updated, so a handler which read the
// model worked out the fee of the text before the last key. The event's own text counts.
TEST_CASE("the money windows work with the text of the event, not the one before it [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::CHnmoMarketWindow;
    CHnmoMarketWindow::Instance().TextChanged("price", "123");
    CHECK(CHnmoMarketWindow::Instance().ModelForTesting().priceInput == "123");
    CHnmoMarketWindow::Instance().TextChanged("price", "");
    auto& escrow = CHnmoEscrowWindow::Instance();
    const auto& model = escrow.ModelForTesting();
    for (const auto& [field, text] : std::vector<std::pair<const char*, const Rml::String*>>{
             {"search", &model.searchInput}, {"pin", &model.pinInput}, {"price", &model.priceInput}, {"zen", &model.zenInput},
             {"jewel", &model.jewelInput}, {"buyer", &model.buyerInput}, {"hours", &model.hoursInput}})
    {
        const Rml::String before = *text;
        escrow.TextChanged(field, "12");
        CHECK(*text == "12");
        escrow.TextChanged(field, before);
    }
}
