// The windows which move money and items: their buttons send exactly what the server reads, and nothing at all while a
// row isn't completely known. The answers are the server's own (server-answers/*.json).

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "UI/Hnmo/HnmoMoneyAnswer.h"

#include <functional>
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
