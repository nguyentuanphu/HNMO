// The windows which move money and items: their buttons send exactly what the server reads, and nothing at all while a
// row isn't completely known. The answers are the server's own (server-answers/*.json).

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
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
