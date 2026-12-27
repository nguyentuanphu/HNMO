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
#include "UI/Hnmo/HnmoVietQr.h"
#include "UI/Hnmo/HnmoWindowList.h"

#include <array>
#include <cstdint>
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

std::uint32_t ReadBe32(const std::string& bytes, std::size_t pos)
{
    return (static_cast<std::uint32_t>(static_cast<unsigned char>(bytes[pos])) << 24)
         | (static_cast<std::uint32_t>(static_cast<unsigned char>(bytes[pos + 1])) << 16)
         | (static_cast<std::uint32_t>(static_cast<unsigned char>(bytes[pos + 2])) << 8)
         | static_cast<std::uint32_t>(static_cast<unsigned char>(bytes[pos + 3]));
}

std::vector<std::vector<std::uint8_t>> DecodeQrPngModules(const std::string& png, int modulePx = 3, int quietModules = 2)
{
    REQUIRE(png.size() > 32);
    REQUIRE(png.substr(0, 8) == "\x89PNG\r\n\x1A\n");
    std::uint32_t pxWidth = 0;
    std::uint32_t pxHeight = 0;
    std::string zlib;
    std::size_t pos = 8;
    bool seenIend = false;
    while (pos + 12 <= png.size())
    {
        const std::uint32_t len = ReadBe32(png, pos);
        const std::string type = png.substr(pos + 4, 4);
        const std::size_t dataPos = pos + 8;
        REQUIRE(dataPos + len + 4 <= png.size());
        const std::uint32_t expectedCrc = mu::ui::hnmo::vietqr::detail::Crc32(
            reinterpret_cast<const std::uint8_t*>(png.data() + pos + 4), 4u + len);
        CHECK(ReadBe32(png, dataPos + len) == expectedCrc);
        if (type == "IHDR")
        {
            REQUIRE(len == 13);
            pxWidth = ReadBe32(png, dataPos);
            pxHeight = ReadBe32(png, dataPos + 4);
            CHECK(pxWidth == pxHeight);
            CHECK(static_cast<unsigned char>(png[dataPos + 8]) == 8u);
            CHECK(static_cast<unsigned char>(png[dataPos + 9]) == 6u);
            CHECK(png[dataPos + 10] == 0);
            CHECK(png[dataPos + 11] == 0);
            CHECK(png[dataPos + 12] == 0);
        }
        else if (type == "IDAT")
        {
            zlib.append(png, dataPos, len);
        }
        else if (type == "IEND")
        {
            seenIend = true;
            break;
        }
        pos = dataPos + len + 4;
    }
    CHECK(seenIend);
    REQUIRE(pxWidth > 0);
    REQUIRE(zlib.size() >= 11);
    CHECK(static_cast<unsigned char>(zlib[0]) == 0x78u);
    CHECK(static_cast<unsigned char>(zlib[1]) == 0x01u);

    std::string raw;
    std::size_t zpos = 2;
    while (zpos + 5 <= zlib.size() - 4)
    {
        const unsigned char bfinal = static_cast<unsigned char>(zlib[zpos++]);
        CHECK((bfinal & 0xFEu) == 0u);
        const std::uint16_t blen = static_cast<std::uint16_t>(
            static_cast<unsigned char>(zlib[zpos]) | (static_cast<unsigned char>(zlib[zpos + 1]) << 8));
        const std::uint16_t bnlen = static_cast<std::uint16_t>(
            static_cast<unsigned char>(zlib[zpos + 2]) | (static_cast<unsigned char>(zlib[zpos + 3]) << 8));
        zpos += 4;
        CHECK(static_cast<std::uint16_t>(blen ^ bnlen) == 0xFFFFu);
        REQUIRE(zpos + blen <= zlib.size() - 4);
        raw.append(zlib, zpos, blen);
        zpos += blen;
        if ((bfinal & 1u) != 0u)
            break;
    }
    CHECK(zpos + 4 == zlib.size());
    std::uint32_t s1 = 1u;
    std::uint32_t s2 = 0u;
    for (const unsigned char b : raw)
    {
        s1 = (s1 + b) % 65521u;
        s2 = (s2 + s1) % 65521u;
    }
    CHECK(ReadBe32(zlib, zlib.size() - 4) == ((s2 << 16) | s1));

    const std::size_t stride = 1u + static_cast<std::size_t>(pxWidth) * 4u;
    REQUIRE(raw.size() == static_cast<std::size_t>(pxHeight) * stride);
    CHECK(static_cast<unsigned char>(raw[1]) == 255u);
    CHECK(static_cast<unsigned char>(raw[2]) == 255u);
    CHECK(static_cast<unsigned char>(raw[3]) == 255u);
    CHECK(static_cast<unsigned char>(raw[4]) == 255u);

    const int n = static_cast<int>(pxWidth) / modulePx - 2 * quietModules;
    REQUIRE(n >= 21);
    CHECK((n + 2 * quietModules) * modulePx == static_cast<int>(pxWidth));

    std::vector<std::vector<std::uint8_t>> modules(n, std::vector<std::uint8_t>(n, 0));
    for (int mr = 0; mr < n; ++mr)
    {
        const std::size_t py = static_cast<std::size_t>((mr + quietModules) * modulePx + modulePx / 2);
        for (int mc = 0; mc < n; ++mc)
        {
            const std::size_t px = static_cast<std::size_t>((mc + quietModules) * modulePx + modulePx / 2);
            const std::size_t p = py * stride + 1u + px * 4u;
            const unsigned char r = static_cast<unsigned char>(raw[p]);
            const unsigned char g = static_cast<unsigned char>(raw[p + 1u]);
            const unsigned char b = static_cast<unsigned char>(raw[p + 2u]);
            const unsigned char a = static_cast<unsigned char>(raw[p + 3u]);
            CHECK(((r == 0u) || (r == 255u)));
            CHECK(r == g);
            CHECK(g == b);
            CHECK(a == 255u);
            modules[mr][mc] = r == 0u ? 1u : 0u;
        }
    }
    return modules;
}

std::string VerifyAndDecodeIsoQr(const std::vector<std::vector<std::uint8_t>>& m)
{
    namespace qr = mu::ui::hnmo::vietqr::detail;
    const int size = static_cast<int>(m.size());
    REQUIRE(size >= 21);
    REQUIRE((size - 17) % 4 == 0);
    const int version = (size - 17) / 4;
    const qr::QrVersionSpec* foundSpec = nullptr;
    for (const auto& candidate : qr::kQrVersions)
    {
        if (candidate.version == version)
        {
            foundSpec = &candidate;
            break;
        }
    }
    REQUIRE(foundSpec != nullptr);
    const auto& spec = *foundSpec;

    // Timing patterns and fixed dark module (catches format clobbering timing/dark cells).
    CHECK(m[6][8] == 1);
    CHECK(m[8][6] == 1);
    for (int i = 8; i < size - 8; ++i)
    {
        const std::uint8_t expectedTiming = (i % 2) == 0 ? 1u : 0u;
        CHECK(m[6][i] == expectedTiming);
        CHECK(m[i][6] == expectedTiming);
    }
    CHECK(m[size - 8][8] == 1);

    // Format info copy 1 & copy 2 per ISO/IEC 18004 Figure 25 (MSB-first).
    int fmt1 = 0;
    for (int i = 0; i <= 5; ++i)
        fmt1 = (fmt1 << 1) | m[8][i];
    fmt1 = (fmt1 << 1) | m[8][7];
    fmt1 = (fmt1 << 1) | m[8][8];
    fmt1 = (fmt1 << 1) | m[7][8];
    for (int i = 5; i >= 0; --i)
        fmt1 = (fmt1 << 1) | m[i][8];

    int fmt2 = 0;
    for (int i = size - 1; i >= size - 7; --i)
        fmt2 = (fmt2 << 1) | m[i][8];
    for (int i = size - 8; i < size; ++i)
        fmt2 = (fmt2 << 1) | m[8][i];

    CHECK(fmt1 == fmt2);
    const int rawFmt = fmt1 ^ 0x5412;
    int fmtRem = rawFmt;
    for (int i = 14; i >= 10; --i)
        if (((fmtRem >> i) & 1) != 0)
            fmtRem ^= 0x537 << (i - 10);
    CHECK(fmtRem == 0);
    CHECK(((rawFmt >> 13) & 0x3) == 0b00); // ECC Level M
    const int mask = (rawFmt >> 10) & 0x7;

    // Version info 18-bit BCH blocks for Version >= 7 per ISO/IEC 18004 Figure 26 / Annex D.
    if (version >= 7)
    {
        int ver1 = 0;
        int ver2 = 0;
        for (int r = 5; r >= 0; --r)
            for (int c = size - 9; c >= size - 11; --c)
            {
                ver1 = (ver1 << 1) | m[r][c];
                ver2 = (ver2 << 1) | m[c][r];
            }
        CHECK(ver1 == ver2);
        int verRem = ver1;
        for (int i = 17; i >= 12; --i)
            if (((verRem >> i) & 1) != 0)
                verRem ^= 0x1F25 << (i - 12);
        CHECK(verRem == 0);
        CHECK((ver1 >> 12) == version);
        if (version == 7)
            CHECK(ver1 == 0x07C94);
        if (version == 8)
            CHECK(ver1 == 0x085BC);
    }

    // Reconstruct reserved mask and verify finder/alignment patterns match ISO geometry.
    std::vector<std::vector<std::uint8_t>> expectedFunc(size, std::vector<std::uint8_t>(size, 0));
    std::vector<std::vector<bool>> reserved(size, std::vector<bool>(size, false));
    qr::DrawFinder(expectedFunc, reserved, 0, 0);
    qr::DrawFinder(expectedFunc, reserved, 0, size - 7);
    qr::DrawFinder(expectedFunc, reserved, size - 7, 0);
    for (int ir = 0; ir < spec.alignmentCount; ++ir)
        for (int ic = 0; ic < spec.alignmentCount; ++ic)
        {
            const int r = spec.alignment[ir];
            const int c = spec.alignment[ic];
            if (!reserved[r][c])
                qr::DrawAlignment(expectedFunc, reserved, r, c);
        }
    for (int r = 0; r < size; ++r)
        for (int c = 0; c < size; ++c)
            if (reserved[r][c])
                CHECK(m[r][c] == expectedFunc[r][c]);

    for (int i = 8; i < size - 8; ++i)
        reserved[6][i] = reserved[i][6] = true;
    for (int i = 0; i < 9; ++i)
    {
        reserved[8][i] = true;
        reserved[i][8] = true;
    }
    for (int i = 0; i < 8; ++i)
    {
        reserved[8][size - 1 - i] = true;
        reserved[size - 1 - i][8] = true;
    }
    reserved[size - 8][8] = true;
    if (version >= 7)
    {
        for (int r = 0; r < 6; ++r)
            for (int c = 0; c < 3; ++c)
            {
                reserved[r][size - 11 + c] = true;
                reserved[size - 11 + c][r] = true;
            }
    }

    const int totalCodewords = spec.dataCodewords + spec.blocks * spec.eccPerBlock;
    std::vector<std::uint8_t> rawCodewords(static_cast<std::size_t>(totalCodewords), 0);
    std::size_t bitIndex = 0;
    const std::size_t totalBits = rawCodewords.size() * 8u;
    bool upward = true;
    for (int right = size - 1; right > 0; right -= 2)
    {
        if (right == 6)
            right = 5;
        for (int step = 0; step < size; ++step)
        {
            const int r = upward ? size - 1 - step : step;
            for (int dx = 0; dx < 2; ++dx)
            {
                const int c = right - dx;
                if (reserved[r][c] || bitIndex >= totalBits)
                    continue;
                const std::uint8_t bit = static_cast<std::uint8_t>(m[r][c] ^ (qr::MaskBit(mask, r, c) ? 1u : 0u));
                if (bit != 0u)
                    rawCodewords[bitIndex >> 3] |= static_cast<std::uint8_t>(1u << (7u - (bitIndex & 7u)));
                ++bitIndex;
            }
        }
        upward = !upward;
    }
    REQUIRE(bitIndex == totalBits);

    // De-interleave blocks and verify Reed-Solomon parity on every block.
    const int shortLen = spec.dataCodewords / spec.blocks;
    const int extraBlocks = spec.dataCodewords % spec.blocks;
    const int longStart = spec.blocks - extraBlocks;
    std::vector<std::vector<std::uint8_t>> blocks(spec.blocks);
    std::vector<std::vector<std::uint8_t>> eccBlocks(spec.blocks);
    std::size_t cwPos = 0;
    const int maxDataLen = shortLen + (extraBlocks > 0 ? 1 : 0);
    for (int i = 0; i < maxDataLen; ++i)
        for (int b = 0; b < spec.blocks; ++b)
        {
            const int len = b >= longStart ? shortLen + 1 : shortLen;
            if (i < len)
                blocks[b].push_back(rawCodewords[cwPos++]);
        }
    for (int i = 0; i < spec.eccPerBlock; ++i)
        for (int b = 0; b < spec.blocks; ++b)
            eccBlocks[b].push_back(rawCodewords[cwPos++]);
    REQUIRE(cwPos == rawCodewords.size());

    std::vector<std::uint8_t> stream;
    for (int b = 0; b < spec.blocks; ++b)
    {
        CHECK(qr::RsRemainder(blocks[b].data(), blocks[b].size(), spec.eccPerBlock) == eccBlocks[b]);
        stream.insert(stream.end(), blocks[b].begin(), blocks[b].end());
    }

    auto readBits = [&](std::size_t& bitCursor, int count) {
        std::uint32_t v = 0;
        for (int i = 0; i < count; ++i)
        {
            const std::uint8_t b = (stream[bitCursor >> 3] >> (7u - (bitCursor & 7u))) & 1u;
            v = (v << 1) | b;
            ++bitCursor;
        }
        return v;
    };

    std::size_t cursor = 0;
    REQUIRE(readBits(cursor, 4) == 0b0100u); // Byte mode
    const int charCountBits = version <= 9 ? 8 : 16;
    const std::size_t len = readBits(cursor, charCountBits);
    REQUIRE(cursor + len * 8u <= stream.size() * 8u);
    std::string decoded;
    decoded.reserve(len);
    for (std::size_t i = 0; i < len; ++i)
        decoded.push_back(static_cast<char>(readBits(cursor, 8)));
    return decoded;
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
    CHECK(model.depositAllLabel == "Deposit all (3, 2 bound)");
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
    CHECK(model.rows[2].hasButton); // Direct VND contract is actionable right on desktop
    CHECK(model.rows[2].button == "Accept & VietQR");
    CHECK(model.rows[2].price == "Price: 50,000 VND [P2P VND].");

    window.Press("C-VND");
    CHECK(model.confirming);
    window.Back();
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
             {"jewel", &model.jewelInput}, {"buyer", &model.buyerInput}, {"hours", &model.hoursInput},
             {"note", &model.noteInput}, {"bin", &model.binInput}, {"bank_acct", &model.bankAcctInput},
             {"bank_holder", &model.bankHolderInput}, {"bond", &model.bondInput}, {"webhook", &model.webhookInput},
             {"tc_units", &model.tcUnitsInput}})
    {
        const Rml::String before = *text;
        escrow.TextChanged(field, "12");
        CHECK(*text == "12");
        escrow.TextChanged(field, before);
    }
}

TEST_CASE("Direct P2P VND and Host VND contracts with VietQR and disputes work on desktop [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::EscrowAction;
    using mu::ui::hnmo::EscrowCommand;
    using Tab = CHnmoEscrowWindow::Tab;
    Language english(L"Eng");
    auto& window = CHnmoEscrowWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> sent(window);

    CHECK(static_cast<int>(EscrowAction::CreateDirectVnd) == 5);
    CHECK(static_cast<int>(EscrowAction::ReserveDirectVnd) == 6);
    CHECK(static_cast<int>(EscrowAction::ExtendDirectVnd) == 7);
    CHECK(static_cast<int>(EscrowAction::BuyerMarkPaid) == 8);
    CHECK(static_cast<int>(EscrowAction::SellerConfirmPaid) == 9);
    CHECK(static_cast<int>(EscrowAction::OpenDispute) == 10);
    CHECK(static_cast<int>(EscrowAction::CreateHostVnd) == 11);
    CHECK(static_cast<int>(EscrowAction::ReserveHostVnd) == 12);

    auto base = nlohmann::json::parse(Answer("escrow"));
    base["directVndEnabled"] = true;
    base["directVndServiceFeeCoins"] = 10;
    base["directVndServiceFeePercent"] = 1.0;
    base["directVndFeePayer"] = "Split";
    base["directVndMaxSellerBondCoins"] = 5000;
    base["hostVndEnabled"] = true;
    base["hostVndFeePercent"] = 5.0;
    base["hostVndMinFeeVnd"] = 5000;
    base["hostVndMaxFeeVnd"] = 0;
    base["hostVndPayoutDays"] = 3;

    // Buyer sees a reserved DirectVnd contract (VietQR) + HostVnd open + lapsed reservation.
    auto openDirectReserved = base["openContracts"][2];
    openDirectReserved["contractId"] = "DV-BUY";
    openDirectReserved["status"] = 5;
    openDirectReserved["directVnd"]["bankBin"] = "970436";
    openDirectReserved["directVnd"]["bankName"] = "Vietcombank";
    openDirectReserved["directVnd"]["bankAccountNumber"] = "0123456789";
    openDirectReserved["directVnd"]["bankAccountName"] = "NGUYEN VAN A";
    openDirectReserved["directVnd"]["paymentReference"] = "HNMO-ABCD1234";
    openDirectReserved["directVnd"]["paymentDeadlineSydney"] = "2026-12-26 12:30 Sydney";

    auto openHost = base["openContracts"][2];
    openHost["contractId"] = "HV-OPEN";
    openHost["mode"] = "HostVnd";
    openHost["status"] = 0;
    openHost["priceAmount"] = 200000;
    openHost["directVnd"] = nullptr;
    openHost["hostVnd"] = {
        {"hostBankBin", ""}, {"hostBankName", "Vietcombank"}, {"hostBankAccountNumber", ""}, {"hostBankAccountName", ""},
        {"paymentReference", ""}, {"paymentDeadlineSydney", ""}, {"payoutDueAtSydney", ""}, {"payoutStatus", "None"},
        {"hostFeeVnd", 10000}, {"netSellerPayoutVnd", 190000},
    };

    auto sellerConfirm = base["openContracts"][2];
    sellerConfirm["contractId"] = "DV-SELL";
    sellerConfirm["sellerLogin"] = "buyer1";
    sellerConfirm["sellerCharacter"] = "Elf";
    sellerConfirm["status"] = 6;
    sellerConfirm["directVnd"]["paymentReference"] = "HNMO-PAID1111";

    auto s = base;
    s["openContracts"] = {openDirectReserved, openHost, sellerConfirm};
    s["lapsedReservations"] = nlohmann::json::array({{
        {"contractId", "DV-LAPSED"},
        {"sellerCharacter", "Knight"},
        {"priceAmount", 100000},
        {"paymentReference", "HNMO-LATE9999"},
        {"disputeUntilSydney", "2026-12-27 12:00 Sydney"},
        {"isNoted", false},
    }});

    window.TypeForTesting({});
    window.ShowTab(Tab::Open);
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    CHECK_FALSE(model.hasWebNote);
    CHECK(model.hasQr);
    CHECK(model.hasNoteRow);
    const auto* qrPng = UI::RmlBridge::MemoryImage::Find(model.qrSrc);
    REQUIRE(qrPng != nullptr);
    const std::string expectedPayload = mu::ui::hnmo::vietqr::BuildVietQrPayload(
        "970436", "0123456789", "NGUYEN VAN A", openDirectReserved["priceAmount"].get<std::int64_t>(), "HNMO-ABCD1234");
    CHECK(VerifyAndDecodeIsoQr(DecodeQrPngModules(*qrPng)) == expectedPayload);
    CHECK(model.qrTitleText.find("DV-BUY") != std::string::npos);

    // Explicitly verify Version 6 boundary (106 bytes), Version 7 (0x07C94), and Version 8 (138-byte VietQR, 0x085BC).
    const std::string v6Boundary(106, 'K');
    CHECK(VerifyAndDecodeIsoQr(mu::ui::hnmo::vietqr::EncodeQrMatrix(v6Boundary)) == v6Boundary);

    const std::string v7Text(120, 'M');
    const auto v7Matrix = mu::ui::hnmo::vietqr::EncodeQrMatrix(v7Text);
    CHECK(v7Matrix.size() == 45u);
    CHECK(VerifyAndDecodeIsoQr(v7Matrix) == v7Text);

    const std::string v8Payload = mu::ui::hnmo::vietqr::BuildVietQrPayload(
        "970436", "0123456789", "NGUYEN VAN A", 5000000, "HNMO-V8-1234");
    CHECK(v8Payload.size() == 138u);
    const auto v8Modules = DecodeQrPngModules(mu::ui::hnmo::vietqr::RenderVietQrPng(v8Payload));
    CHECK(v8Modules.size() == 49u);
    CHECK(VerifyAndDecodeIsoQr(v8Modules) == v8Payload);

    REQUIRE(model.rows.size() == 4);
    CHECK(model.rows[0].id == "DV-LAPSED");
    CHECK(model.rows[0].hasDispute);
    CHECK(model.rows[1].id == "DV-BUY");
    CHECK(model.rows[1].button == "I've Paid");
    CHECK(model.rows[1].extraButton == "Extend");
    CHECK(model.rows[1].hasDispute);
    CHECK(model.rows[2].id == "HV-OPEN");
    CHECK(model.rows[2].button == "Buy Host VietQR");
    CHECK(model.rows[3].id == "DV-SELL");
    CHECK(model.rows[3].button == "Money Received");

    // Buyer Extend Once + Mark Paid with note.
    window.PressExtra("DV-BUY");
    REQUIRE(sent.commands.size() == 1);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::ExtendDirectVnd, R"({"contractId":"DV-BUY"})"});
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    CHnmoEscrowWindow::Typed typed;
    typed.note = "Sent via VCB";
    typed.pin = "0000";
    window.TypeForTesting(typed);
    window.Press("DV-BUY");
    REQUIRE(sent.commands.size() == 2);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::BuyerMarkPaid, R"({"contractId":"DV-BUY","note":"Sent via VCB"})"});

    // Host VND reserve with confirm.
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.Press("HV-OPEN");
    CHECK(model.confirming);
    window.Confirm();
    REQUIRE(sent.commands.size() == 3);
    CHECK(sent.commands.back().action == EscrowAction::ReserveHostVnd);
    CHECK(sent.commands.back().payload.size() <= CHnmoEscrowWindow::kLongestPayload);

    // Seller confirm money received.
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.Press("DV-SELL");
    CHECK(model.confirming);
    window.Confirm();
    REQUIRE(sent.commands.size() == 4);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::SellerConfirmPaid, R"({"contractId":"DV-SELL"})"});

    // Lapsed reservation dispute uses fallback when note is empty and confirms.
    typed.note.clear();
    window.TypeForTesting(typed);
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.Dispute("DV-LAPSED");
    CHECK(model.confirming);
    window.Confirm();
    REQUIRE(sent.commands.size() == 5);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::OpenDispute, R"({"contractId":"DV-LAPSED","reason":"Money sent, reservation ended"})"});

    // Create DirectVnd and HostVnd within 249-byte C1 payload.
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.ShowTab(Tab::Create);
    window.NextMode();
    CHECK(model.isDirectVndMode);
    window.NextBank();
    CHECK(model.bankButton == "Techcombank (970407)");
    CHECK(model.binInput == "970407");

    CHnmoEscrowWindow::Typed createTyped;
    createTyped.pin = "0000";
    createTyped.price = "500"; // below 1000 VND minimum
    createTyped.zen = "5000";
    createTyped.bin = "970407";
    createTyped.bankAcct = "190333444555";
    createTyped.bankHolder = "NGUYEN VAN A";
    createTyped.bond = "100";
    window.TypeForTesting(createTyped);
    CHECK_FALSE(model.canCreate);

    createTyped.price = "500000";
    window.TypeForTesting(createTyped);
    CHECK(model.canCreate);
    window.ChooseItem(12);
    window.Create();
    CHECK(model.confirming);
    window.Confirm();
    REQUIRE(sent.commands.size() == 6);
    CHECK(sent.commands.back().action == EscrowAction::CreateDirectVnd);
    CHECK(sent.commands.back().payload.size() <= CHnmoEscrowWindow::kLongestPayload);
    const auto dvJson = nlohmann::json::parse(sent.commands.back().payload);
    CHECK(dvJson.at("bankBin") == "970407");
    CHECK_FALSE(dvJson.contains("bankName")); // omitted for preset bank BIN to save C1 wire bytes
    CHECK(dvJson.at("sellerBondCoins") == 100);

    // Cycle to HostVnd mode and create HostVnd contract.
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.NextMode();
    CHECK(model.isVndMode);
    CHECK_FALSE(model.isDirectVndMode);
    window.TypeForTesting(createTyped);
    CHECK(model.previewText.find("Host fee: 25,000 VND. You get 475,000 VND (3 d).") != std::string::npos);
    window.Create();
    window.Confirm();
    REQUIRE(sent.commands.size() == 7);
    CHECK(sent.commands.back().action == EscrowAction::CreateHostVnd);
    CHECK(sent.commands.back().payload.size() <= CHnmoEscrowWindow::kLongestPayload);
    window.TypeForTesting({});
    window.ShowTab(Tab::Open);
}

TEST_CASE("Trade Credit wallet bank registration, conversion and cash-out work on desktop [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::EscrowAction;
    using mu::ui::hnmo::EscrowCommand;
    using Tab = CHnmoEscrowWindow::Tab;
    Language english(L"Eng");
    auto& window = CHnmoEscrowWindow::Instance();
    const auto& model = window.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> sent(window);

    CHECK(static_cast<int>(EscrowAction::RegisterTradeCreditBank) == 13);
    CHECK(static_cast<int>(EscrowAction::ConvertTradeCreditToCoins) == 14);
    CHECK(static_cast<int>(EscrowAction::RequestTradeCreditCashOut) == 15);

    auto s = nlohmann::json::parse(Answer("escrow"));
    s["tradeCreditEnabled"] = true;
    s["tradeCreditVndPerUnit"] = 1000;
    s["tradeCreditToCoinRate"] = 2;
    s["tradeCreditHoldHours"] = 72;
    s["tradeCreditFeePercent"] = 5.0;
    s["tradeCreditMinFeeUnits"] = 5;
    s["tradeCreditAccount"] = {
        {"spendableUnits", 120}, {"generalUnits", 20}, {"eligibleCashOutUnits", 100}, {"lockedCashOutUnits", 0},
        {"bankLocked", false}, {"verifiedBankName", ""}, {"verifiedBankAccountNumber", ""}, {"verifiedBankAccountName", ""},
    };
    s["tradeCreditCashOuts"] = nlohmann::json::array({{
        {"requestId", "CO-1"}, {"createdAtUtc", "2026-12-25T01:00:00Z"}, {"createdAtSydney", "2026-12-25 12:00 Sydney"},
        {"grossUnits", 50}, {"feeUnits", 5}, {"netUnits", 45}, {"netVnd", 45000}, {"status", "Pending"}, {"payoutReference", ""},
    }});
    s["tradeCreditLedger"] = nlohmann::json::array({{
        {"entryId", "LE-1"}, {"timestampUtc", "2026-12-25T01:00:00Z"}, {"timestampSydney", "2026-12-25 12:00 Sydney"},
        {"kind", "EscrowProceeds"}, {"units", 100}, {"note", "Sale HV-1"}, {"reference", "HV-1"},
    }});

    window.ShowTab(Tab::History);
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    CHECK(model.hasTradeCredit);
    CHECK_FALSE(model.tcBankLocked);
    CHECK(model.tcSummaryText.find("Spendable: 120") != std::string::npos);
    REQUIRE(model.rows.size() == 3); // cash-out + ledger + closed contract
    CHECK(model.rows[0].goods == "Cash-Out [Pending]");
    CHECK(model.rows[1].goods == "Sale proceeds (+100 u)");

    {
        Language vietnamese(L"vi");
        REQUIRE(ShowText(window, 0x4D, s.dump()));
        REQUIRE(model.rows.size() == 3);
        CHECK(model.rows[0].goods == "R\xC3\xBAt ti\xE1\xBB\x81n [\xC4\x90\x61ng ch\xE1\xBB\x9D]");
        CHECK(model.rows[1].goods == "Ti\xE1\xBB\x81n b\xC3\xA1n h\xC3\xA0ng (+100 \xC4\x91v)");
    }
    REQUIRE(ShowText(window, 0x4D, s.dump()));

    CHnmoEscrowWindow::Typed typed;
    typed.pin = "0000";
    typed.bin = "970436";
    typed.bankAcct = "0123456789";
    typed.bankHolder = "NGUYEN VAN B";
    typed.tcUnits = "50";
    window.TypeForTesting(typed);
    window.RegisterTradeCreditBank();
    REQUIRE(sent.commands.size() == 1);
    CHECK(sent.commands.back().action == EscrowAction::RegisterTradeCreditBank);
    CHECK(sent.commands.back().payload.size() <= CHnmoEscrowWindow::kLongestPayload);

    s["tradeCreditAccount"]["bankLocked"] = true;
    s["tradeCreditAccount"]["verifiedBankName"] = "Vietcombank";
    s["tradeCreditAccount"]["verifiedBankAccountNumber"] = "0123456789";
    s["tradeCreditAccount"]["verifiedBankAccountName"] = "NGUYEN VAN B";
    REQUIRE(ShowText(window, 0x4D, s.dump()));
    CHECK(model.tcBankLocked);
    CHECK(model.tcLockedText == "Verified Bank (Locked): Vietcombank 0123456789 — NGUYEN VAN B");

    window.ConvertTradeCredit();
    REQUIRE(sent.commands.size() == 2);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::ConvertTradeCreditToCoins, R"({"pin":"0000","units":50})"});

    REQUIRE(ShowText(window, 0x4D, s.dump()));
    window.RequestTradeCreditCashOut();
    CHECK(model.confirming);
    CHECK(model.confirmText.find("45 net = 45,000 VND") != std::string::npos);
    window.Confirm();
    REQUIRE(sent.commands.size() == 3);
    CHECK(sent.commands.back() == EscrowCommand{EscrowAction::RequestTradeCreditCashOut, R"({"pin":"0000","units":50})"});
    window.TypeForTesting({});
    window.ShowTab(Tab::Open);
}

TEST_CASE("escrow error answer clears pending create flag and session reset clears market and escrow state [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoEscrowWindow;
    using mu::ui::hnmo::CHnmoMarketWindow;
    using mu::ui::hnmo::EscrowAction;
    using mu::ui::hnmo::EscrowCommand;
    using mu::ui::hnmo::MarketCommand;
    Language english(L"Eng");

    auto& market = CHnmoMarketWindow::Instance();
    Sent<CHnmoMarketWindow, MarketCommand> marketSent(market);
    REQUIRE(ShowText(market, 0x39, Answer("market")));
    market.TypeForTesting("bow", "12345");
    CHECK_FALSE(market.ModelForTesting().loading);
    CHECK_FALSE(market.ModelForTesting().rows.empty());

    auto& escrow = CHnmoEscrowWindow::Instance();
    const auto& escrowModel = escrow.ModelForTesting();
    Sent<CHnmoEscrowWindow, EscrowCommand> escrowSent(escrow);
    escrow.ShowTab(CHnmoEscrowWindow::Tab::Create);
    const std::string base = Answer("escrow");
    REQUIRE(ShowText(escrow, 0x4D, base));

    CHnmoEscrowWindow::Typed typed;
    typed.pin = "0000";
    typed.zen = "5000";
    typed.price = "100";
    typed.hours = "24";
    typed.bankAcct = "0123456789";
    typed.bankHolder = "TEST USER";
    typed.webhook = "token-value";
    escrow.TypeForTesting(typed);
    escrow.Create();
    REQUIRE(escrowModel.confirming);
    escrow.Confirm();
    REQUIRE(escrowSent.commands.size() == 1);
    CHECK(escrowSent.commands[0].action == EscrowAction::Create);

    // Failed create preserves user draft fields for correction, and subsequent non-error refresh leaves them intact.
    auto errJson = nlohmann::json::parse(base);
    errJson["isError"] = true;
    errJson["noticeEn"] = "Invalid PIN.";
    errJson["noticeVi"] = "Sai ma PIN.";
    REQUIRE(ShowText(escrow, 0x4D, errJson.dump()));
    CHECK(escrowModel.zenInput == "5000");
    CHECK(escrowModel.priceInput == "100");

    auto okRefreshJson = nlohmann::json::parse(base);
    okRefreshJson["isError"] = false;
    okRefreshJson["noticeEn"] = "Updated.";
    okRefreshJson["noticeVi"] = "Da cap nhat.";
    REQUIRE(ShowText(escrow, 0x4D, okRefreshJson.dump()));
    CHECK(escrowModel.zenInput == "5000");
    CHECK(escrowModel.priceInput == "100");

    // Capture a fresh in-flight Create request id right before ResetHnmoSessions(), with an error response
    // so only ResetHnmoSessions() clears the pending idempotency key.
    escrow.Create();
    REQUIRE(escrowModel.confirming);
    escrow.Confirm();
    REQUIRE(escrowSent.commands.size() == 2);
    const std::string pendingReqId = nlohmann::json::parse(escrowSent.commands.back().payload).at("clientRequestId");
    REQUIRE(ShowText(escrow, 0x4D, errJson.dump()));

    // Session reset clears cached listings, bags, form fields and request tracking across both windows.
    mu::ui::hnmo::ResetHnmoSessions();

    CHECK(market.ModelForTesting().loading);
    CHECK_FALSE(market.ModelForTesting().ready);
    CHECK(market.ModelForTesting().rows.empty());
    CHECK(market.ModelForTesting().bag.empty());
    CHECK(market.ModelForTesting().searchInput.empty());
    CHECK(market.ModelForTesting().priceInput.empty());

    CHECK(escrowModel.loading);
    CHECK_FALSE(escrowModel.ready);
    CHECK(escrowModel.isOpenTab);
    CHECK(escrowModel.rows.empty());
    CHECK(escrowModel.bag.empty());
    CHECK(escrowModel.pinInput.empty());
    CHECK(escrowModel.bankAcctInput.empty());
    CHECK(escrowModel.bankHolderInput.empty());
    CHECK(escrowModel.webhookInput.empty());
    CHECK(escrowModel.zenInput.empty());
    CHECK(escrowModel.priceInput.empty());
    CHECK(escrowModel.statusText.empty());
    CHECK(escrowModel.qrSrc.empty());

    escrow.ShowTab(CHnmoEscrowWindow::Tab::Create);
    REQUIRE(ShowText(escrow, 0x4D, base));
    escrow.TypeForTesting(typed);
    escrow.Create();
    escrow.Confirm();
    REQUIRE(escrowSent.commands.size() == 3);
    const std::string secondReqId = nlohmann::json::parse(escrowSent.commands.back().payload).at("clientRequestId");
    CHECK(secondReqId != pendingReqId);
    escrow.TypeForTesting({});
    escrow.ShowTab(CHnmoEscrowWindow::Tab::Open);
}
