// Tests of the Season 9 server feature packets of the desktop windows (#570 on top of #573): the Gremory Case list,
// claim and result (F5 61-66), Party / Guild matching (F5 67-69) and the personal store search (F5 6A/6B).
// Most JSON samples carry non-ASCII as plain UTF-8 for reading; S9F17 has the \u escapes System.Text.Json really
// writes (its default encoder escapes every non-ASCII character).

#include "doctest.h"

#include "GameLogic/SeasonNine/S9ServerFeatures.h"

#include <array>
#include <cstdint>
#include <limits>
#include <string>
#include <vector>

using namespace GameLogic::SeasonNine::Features;

namespace
{
constexpr const char* IdA = "0123456789abcdef0123456789ABCDEF";
constexpr const char* IdB = "ffeeddccbbaa99887766554433221100";
// A wall clock before IdB's expiry (1766104800000), for the claims of the tests.
constexpr std::int64_t NowUtc = 1765600000000;

std::vector<std::uint8_t> C2(std::uint8_t subCode, const std::string& json)
{
    const std::size_t size = 5 + json.size();
    std::vector<std::uint8_t> packet{0xC2, static_cast<std::uint8_t>(size >> 8), static_cast<std::uint8_t>(size & 0xFF),
                                     0xF5, subCode};
    packet.insert(packet.end(), json.begin(), json.end());
    return packet;
}

std::string ListJson()
{
    return std::string(R"({"ok":true,"error":"","max":50,"rewards":[)") +
           R"({"id":")" + IdA + R"(","auth":1999999999,"storage":"account","source":3,"sourceEn":"Blood Castle",)"
           R"("sourceVi":"Huyết Lâu","name":"Jewel of Bless","group":14,"number":13,"level":0,)"
           R"("durability":1,"skill":false,"luck":false,"option":0,"excellent":0,"ancient":0,"sockets":0,)"
           R"("bound":true,"receivedAtUtc":1765500000000,"expiresAtUtc":null},)"
           R"({"id":")" + IdB + R"(","auth":42,"storage":"character","source":0,"sourceEn":"Gift","sourceVi":"Quà",)"
           R"("name":"Short Sword","group":0,"number":1,"level":3,"durability":22,"skill":true,"luck":true,"option":2,)"
           R"("excellent":5,"ancient":0,"sockets":0,"bound":false,"receivedAtUtc":1765500000000,"expiresAtUtc":1766104800000}]})";
}

GremoryList LoadedList()
{
    GremoryList list;
    REQUIRE(ParseGremoryList(ListJson(), list));
    REQUIRE(list.ok);
    return list;
}
} // namespace

TEST_CASE("S9F01 an F5 62 with rewards is the Gremory list, the cooldown snapshot is not [gamelogic][s9][gremory]")
{
    const auto list = C2(0x62, ListJson());
    CHECK(ClassifyF5(list.data(), list.size()) == F5Packet::GremoryList);

    const auto failed = C2(0x62, R"({"ok":false,"error":"notLoaded","max":50,"rewards":[],"message":"x"})");
    CHECK(ClassifyF5(failed.data(), failed.size()) == F5Packet::GremoryList);

    // Negative control: the skill cooldown snapshot shares C2 F5 62.
    const auto cooldowns = C2(0x62, R"({"c":[[463,5000,10000]]})");
    CHECK(ClassifyF5(cooldowns.data(), cooldowns.size()) == F5Packet::SkillCooldowns);

    const auto claim = C2(0x64, "{}");
    const auto notice = C2(0x66, "{}");
    const auto state = C2(0x68, "{}");
    const auto matchingNotice = C2(0x69, "{}");
    const auto search = C2(0x6B, "{}");
    CHECK(ClassifyF5(claim.data(), claim.size()) == F5Packet::GremoryClaimResult);
    CHECK(ClassifyF5(notice.data(), notice.size()) == F5Packet::GremoryNotice);
    CHECK(ClassifyF5(state.data(), state.size()) == F5Packet::MatchingState);
    CHECK(ClassifyF5(matchingNotice.data(), matchingNotice.size()) == F5Packet::MatchingNotice);
    CHECK(ClassifyF5(search.data(), search.size()) == F5Packet::StoreSearchResult);

    // Not ours: another sub code, a C1 header, a length claiming more than arrived, nothing.
    const auto other = C2(0x59, "{}");
    CHECK(ClassifyF5(other.data(), other.size()) == F5Packet::None);
    auto c1 = claim;
    c1[0] = 0xC1;
    CHECK(ClassifyF5(c1.data(), c1.size()) == F5Packet::None);
    auto shortPacket = claim;
    shortPacket[2] = static_cast<std::uint8_t>(shortPacket.size() + 1);
    CHECK(ClassifyF5(shortPacket.data(), shortPacket.size()) == F5Packet::None);
    CHECK(ClassifyF5(nullptr, 0) == F5Packet::None);
}

TEST_CASE("S9F02 the Gremory list parses every field the server writes [gamelogic][s9][gremory]")
{
    const auto list = LoadedList();
    CHECK(list.max == 50);
    REQUIRE(list.rewards.size() == 2);

    const auto& a = list.rewards[0];
    CHECK(a.id == IdA);
    CHECK(a.auth == 1999999999u);
    CHECK(a.account);
    CHECK(a.source == 3);
    CHECK(a.sourceEn == "Blood Castle");
    CHECK(a.sourceVi == "Huy\xE1\xBA\xBFt L\xC3\xA2u");
    CHECK(a.name == "Jewel of Bless");
    CHECK(a.group == 14);
    CHECK(a.number == 13);
    CHECK(a.bound);
    CHECK(a.receivedAtUtc == 1765500000000LL);
    CHECK_FALSE(a.expiresAtUtc.has_value());

    const auto& b = list.rewards[1];
    CHECK_FALSE(b.account);
    CHECK(b.auth == 42u);
    CHECK(b.level == 3);
    CHECK(b.durability == 22);
    CHECK(b.skill);
    CHECK(b.luck);
    CHECK(b.option == 2);
    CHECK(b.excellent == 5);
    CHECK_FALSE(b.bound);
    CHECK(b.expiresAtUtc == 1766104800000LL);
}

TEST_CASE("S9F03 a failed or broken Gremory list is not a list [gamelogic][s9][gremory]")
{
    GremoryList list;
    REQUIRE(ParseGremoryList(R"({"ok":false,"error":"notLoaded","max":50,"rewards":[],"message":"Try again later."})", list));
    CHECK_FALSE(list.ok);
    CHECK(list.error == "notLoaded");
    CHECK(list.message == "Try again later.");

    CHECK_FALSE(ParseGremoryList("not json", list));
    CHECK_FALSE(ParseGremoryList("[1,2]", list));

    // ok without a rewards array is no list.
    REQUIRE(ParseGremoryList(R"({"ok":true})", list));
    CHECK_FALSE(list.ok);

    // A reward with a bad id is skipped, the rest stay.
    REQUIRE(ParseGremoryList(std::string(R"({"ok":true,"rewards":[{"id":"xyz","auth":1},{"id":")") + IdA + R"(","auth":7}]})", list));
    REQUIRE(list.rewards.size() == 1);
    CHECK(list.rewards[0].id == IdA);
}

TEST_CASE("S9F04 the claim packet is C1 18 F5 63, 16 id bytes in written order, the auth code little-endian [gamelogic][s9][gremory]")
{
    const auto request = BuildGremoryListRequest();
    CHECK(request == std::array<std::uint8_t, 4>{0xC1, 0x04, 0xF5, 0x61});

    const auto claim = BuildGremoryClaim(IdA, 0x12345678u);
    REQUIRE(claim.has_value());
    const std::array<std::uint8_t, 24> expected{
        0xC1, 24, 0xF5, 0x63,
        0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF,
        0x78, 0x56, 0x34, 0x12};
    CHECK(*claim == expected);

    const auto big = BuildGremoryClaim(IdB, 1999999999u);
    REQUIRE(big.has_value());
    CHECK((*big)[4] == 0xFF);
    CHECK((*big)[19] == 0x00);
    // 1999999999 = 0x773593FF
    CHECK((*big)[20] == 0xFF);
    CHECK((*big)[21] == 0x93);
    CHECK((*big)[22] == 0x35);
    CHECK((*big)[23] == 0x77);

    // Negative controls: no packet for an id that is not 32 hex digits.
    CHECK_FALSE(BuildGremoryClaim("0123", 1).has_value());
    CHECK_FALSE(BuildGremoryClaim("0123456789abcdef0123456789abcdeg", 1).has_value());
    CHECK_FALSE(BuildGremoryClaim("0123456789abcdef0123456789abcdef0", 1).has_value());
    CHECK_FALSE(BuildGremoryClaim("", 1).has_value());
}

TEST_CASE("S9F05 a claim removes its row only on an ok result [gamelogic][s9][gremory]")
{
    GremoryCaseModel model;
    model.BeginRefresh();
    CHECK(model.IsLoading());
    model.OnList(LoadedList());
    CHECK_FALSE(model.IsLoading());
    REQUIRE(model.Rewards().size() == 2);
    CHECK(model.RewardsOf(true).size() == 1);
    CHECK(model.RewardsOf(false).size() == 1);

    // Sending the claim removes nothing.
    const auto packet = model.BeginClaim(IdA, 1000, NowUtc);
    REQUIRE(packet.has_value());
    CHECK((*packet)[20] == 0xFF); // the row's own auth code goes out
    CHECK(model.IsClaiming());
    CHECK(model.Rewards().size() == 2);

    // One claim at a time.
    CHECK_FALSE(model.BeginClaim(IdB, 1001, NowUtc).has_value());

    // An error answer keeps the row and shows the server's message.
    GremoryClaimResult result;
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdA + R"(","ok":false,"error":"noSpace","message":"Not enough space in your bag."})", result));
    CHECK_FALSE(result.ok);
    CHECK(result.error == "noSpace");
    CHECK(model.OnClaimResult(result));
    CHECK_FALSE(model.IsClaiming());
    CHECK(model.Rewards().size() == 2);
    CHECK(model.Status() == GremoryStatus::ClaimFailed);
    CHECK(model.StatusMessage() == "Not enough space in your bag.");

    // The ok answer removes exactly that row and clears the error.
    REQUIRE(model.BeginClaim(IdA, 2000, NowUtc).has_value());
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdA + R"(","ok":true,"error":"","message":"The reward is in your bag."})", result));
    CHECK(model.OnClaimResult(result));
    REQUIRE(model.Rewards().size() == 1);
    CHECK(model.Rewards()[0].id == IdB);
    CHECK(model.Status() == GremoryStatus::None);
}

TEST_CASE("S9F06 every claim error keeps the row [gamelogic][s9][gremory]")
{
    for (const char* error : {"notLoaded", "notFound", "gone", "noSpace", "busy", "saveFailed"})
    {
        CAPTURE(error);
        GremoryCaseModel model;
        model.OnList(LoadedList());
        REQUIRE(model.BeginClaim(IdB, 0, NowUtc).has_value());
        GremoryClaimResult result;
        REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdB + R"(","ok":false,"error":")" + error + R"(","message":"m"})", result));
        model.OnClaimResult(result);
        CHECK(model.Rewards().size() == 2);
        CHECK_FALSE(model.IsClaiming());
    }

    // A result missing "ok" is no success either.
    GremoryCaseModel model;
    model.OnList(LoadedList());
    REQUIRE(model.BeginClaim(IdB, 0, NowUtc).has_value());
    GremoryClaimResult result;
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdB + R"("})", result));
    model.OnClaimResult(result);
    CHECK(model.Rewards().size() == 2);
}

TEST_CASE("S9F07 the claim button comes back after the timeout or a refresh [gamelogic][s9][gremory]")
{
    GremoryCaseModel model(10'000);
    model.OnList(LoadedList());
    REQUIRE(model.BeginClaim(IdA, 5'000, NowUtc).has_value());
    CHECK_FALSE(model.Tick(14'999));
    CHECK(model.IsClaiming());
    CHECK(model.Tick(15'000));
    CHECK_FALSE(model.IsClaiming());
    CHECK(model.Status() == GremoryStatus::ClaimTimeout);
    CHECK(model.Rewards().size() == 2); // the timeout removes nothing
    CHECK_FALSE(model.Tick(99'999));    // only once
    model.BeginRefresh();               // the window asks for the list again
    CHECK(model.Status() == GremoryStatus::ClaimTimeout); // and keeps telling why until it arrives

    // A late ok still removes the row (the server did move it).
    GremoryClaimResult late;
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdA + R"(","ok":true})", late));
    CHECK_FALSE(model.OnClaimResult(late));
    CHECK(model.Rewards().size() == 1);

    // A refresh ends a waiting claim at once.
    REQUIRE(model.BeginClaim(IdB, 20'000, NowUtc).has_value());
    model.BeginRefresh();
    CHECK_FALSE(model.IsClaiming());
    CHECK(model.IsLoading());

    // So does the list that answers it.
    REQUIRE(model.BeginClaim(IdB, 30'000, NowUtc).has_value());
    model.OnList(LoadedList());
    CHECK_FALSE(model.IsClaiming());
    CHECK(model.Rewards().size() == 2);
}

TEST_CASE("S9F08 a failed list keeps the rows it had, and a claim needs a listed row [gamelogic][s9][gremory]")
{
    GremoryCaseModel model;
    CHECK_FALSE(model.BeginClaim(IdA, 0, NowUtc).has_value()); // nothing listed yet
    model.OnList(LoadedList());
    GremoryList failed;
    REQUIRE(ParseGremoryList(R"({"ok":false,"error":"notLoaded","rewards":[],"message":"Try again later."})", failed));
    model.OnList(failed);
    CHECK(model.Status() == GremoryStatus::LoadFailed);
    CHECK(model.StatusMessage() == "Try again later.");
    CHECK(model.Rewards().size() == 2);
    CHECK_FALSE(model.BeginClaim("00000000000000000000000000000000", 0, NowUtc).has_value());
}

TEST_CASE("S9F09 the Gremory notice reads a landed and a removed reward [gamelogic][s9][gremory]")
{
    GremoryNotice notice;
    REQUIRE(ParseGremoryNotice(R"({"storage":"character","name":"Box of Luck","sourceEn":"Chaos Castle","sourceVi":"x","message":"Box of Luck (Chaos Castle) is waiting in your Gremory Case (Alt+K)."})", notice));
    CHECK(notice.event.empty());
    CHECK(notice.storage == "character");
    CHECK(notice.name == "Box of Luck");
    CHECK_FALSE(notice.message.empty());

    REQUIRE(ParseGremoryNotice(R"({"event":"removed","removed":["Jewel of Bless","Jewel of Soul"],"message":"m"})", notice));
    CHECK(notice.event == "removed");
    REQUIRE(notice.removed.size() == 2);
    CHECK(notice.removed[1] == "Jewel of Soul");

    CHECK_FALSE(ParseGremoryNotice("{", notice));
}

TEST_CASE("S9F10 expiry is counted in days, hours and minutes [gamelogic][s9][gremory]")
{
    CHECK_FALSE(GremoryExpiryOf(std::nullopt, 0).hasExpiry);
    const auto expired = GremoryExpiryOf(1000, 1000);
    CHECK(expired.hasExpiry);
    CHECK(expired.expired);
    const auto e = GremoryExpiryOf((3LL * 24 * 60 + 4 * 60 + 5) * 60'000, 0);
    CHECK(e.days == 3);
    CHECK(e.hours == 4);
    CHECK(e.minutes == 5);
    CHECK(GremoryExpiryOf(30'000, 0).minutes == 1); // under a minute shows 1m
}

TEST_CASE("S9F11 the matching command is the server's JSON, at most 250 bytes [gamelogic][s9][matching]")
{
    MatchingCommand post;
    post.action = "post";
    post.title = "  Hunting in Acheron  ";
    post.minLevel = 300;
    post.maxLevel = 400;
    CHECK(BuildMatchingCommandJson(post) == R"({"action":"post","kind":"party","maxLevel":400,"minLevel":300,"title":"Hunting in Acheron"})");

    MatchingCommand join;
    join.action = "join";
    join.guild = true;
    join.id = 7;
    const auto packet = BuildMatchingCommandPacket(join);
    const std::string json = R"({"action":"join","id":7,"kind":"guild"})";
    REQUIRE(packet.size() == 4 + json.size());
    CHECK(packet[0] == 0xC1);
    CHECK(packet[1] == packet.size());
    CHECK(packet[2] == 0xF5);
    CHECK(packet[3] == 0x67);
    CHECK(std::string(packet.begin() + 4, packet.end()) == json);

    // The title is cut to 40 characters (code points, not bytes).
    MatchingCommand longTitle;
    longTitle.action = "post";
    longTitle.title = std::string(60, 'a');
    CHECK(BuildMatchingCommandJson(longTitle).find(std::string(40, 'a') + "\"") != std::string::npos);
    CHECK(BuildMatchingCommandJson(longTitle).find(std::string(41, 'a')) == std::string::npos);
    std::string viTitle;
    for (int i = 0; i < 45; ++i)
        viTitle += "\xC4\x90"; // Đ
    longTitle.title = viTitle;
    const auto viJson = BuildMatchingCommandJson(longTitle);
    CHECK(viJson.size() <= 250);

    // Too long even when cut: only the action and the kind go.
    MatchingCommand huge;
    huge.action = "accept";
    huge.name = std::string(300, 'n');
    CHECK(BuildMatchingCommandJson(huge) == R"({"action":"accept","kind":"party"})");
    CHECK(BuildMatchingCommandPacket(huge).size() <= 254);
}

TEST_CASE("S9F12 the matching state carries the server's party size and the own listing [gamelogic][s9][matching]")
{
    MatchingState state;
    REQUIRE(ParseMatchingState(
        R"({"kind":"party","action":"post","ok":true,"error":null,"message":null,"listings":[)"
        R"({"id":3,"leader":"testgmDk","title":"Acheron","minLevel":300,"maxLevel":400,"members":2,"maxMembers":5,"guild":null,"mine":true},)"
        R"({"id":4,"leader":"other","title":"Kanturu","minLevel":1,"maxLevel":400,"members":1,"maxMembers":10,"guild":null,"mine":false}],)"
        R"("myListingId":3,"myApplication":null,"applicants":[{"name":"testgmDw","level":400,"class":"Grand Master"}]})",
        state));
    CHECK_FALSE(state.guild);
    CHECK(state.action == "post");
    CHECK(state.ok);
    CHECK(state.error.empty());
    REQUIRE(state.listings.size() == 2);
    CHECK(state.listings[0].mine);
    CHECK(PartySizeText(state.listings[0]) == "2/5");
    CHECK(PartySizeText(state.listings[1]) == "1/10"); // the server's size, not a fixed 5
    CHECK(state.myListingId == 3);
    CHECK_FALSE(state.myApplication.has_value());
    REQUIRE(state.applicants.size() == 1);
    CHECK(state.applicants[0].characterClass == "Grand Master");

    // An older server without maxMembers: just the member count.
    MatchingListing old;
    old.members = 3;
    CHECK(PartySizeText(old) == "3");
}

TEST_CASE("S9F13 a refused post is not ok, and a notice names its event [gamelogic][s9][matching]")
{
    MatchingState state;
    REQUIRE(ParseMatchingState(R"({"kind":"guild","action":"post","ok":false,"error":"notLeader","message":"Only a guild master can post.","listings":[],"myListingId":null,"myApplication":null,"applicants":[]})", state));
    CHECK(state.guild);
    CHECK_FALSE(state.ok);
    CHECK(state.error == "notLeader");
    CHECK(state.message == "Only a guild master can post.");
    CHECK_FALSE(state.myListingId.has_value());

    // A state without "ok" is no success.
    REQUIRE(ParseMatchingState(R"({"kind":"party","action":"post"})", state));
    CHECK_FALSE(state.ok);

    MatchingNotice notice;
    REQUIRE(ParseMatchingNotice(R"({"kind":"party","event":"accepted","name":"testgmDk","message":"testgmDk accepted you into the party."})", notice));
    CHECK(notice.event == "accepted");
    CHECK(notice.name == "testgmDk");
    CHECK_FALSE(ParseMatchingNotice("", notice));
    CHECK_FALSE(ParseMatchingState("null", state));
}

TEST_CASE("S9F14 the store search query is 2 to 40 characters [gamelogic][s9][store-search]")
{
    const auto packet = BuildStoreSearchPacket("  Jewel  ");
    REQUIRE(packet.has_value());
    CHECK(*packet == std::vector<std::uint8_t>{0xC1, 9, 0xF5, 0x6A, 'J', 'e', 'w', 'e', 'l'});

    // Vietnamese: 2 code points of 2 bytes each are enough.
    const auto vi = BuildStoreSearchPacket("\xC4\x90\xC3\xA1");
    REQUIRE(vi.has_value());
    CHECK((*vi)[1] == 8);

    CHECK_FALSE(BuildStoreSearchPacket("J").has_value());
    CHECK_FALSE(BuildStoreSearchPacket("   ").has_value());
    CHECK_FALSE(BuildStoreSearchPacket("\xC4\x90").has_value()); // one code point
    const auto cut = NormalizeStoreQuery(std::string(55, 'x'));
    REQUIRE(cut.has_value());
    CHECK(cut->size() == 40);
}

TEST_CASE("S9F15 the store search result gives seller, map and position [gamelogic][s9][store-search]")
{
    StoreSearchResult result;
    REQUIRE(ParseStoreSearchResult(
        R"({"query":"Jewel","ok":true,"error":null,"message":null,"total":51,"partial":false,"truncated":true,"results":[)"
        R"({"seller":"test300Dl","sellerId":1234,"store":"Cheap jewels","map":0,"mapName":"Lorencia","x":130,"y":125,)"
        R"("name":"Jewel of Bless","group":14,"number":13,"level":0,"durability":1,"excellent":false,"price":3000000,"currency":"Zen"}]})",
        result));
    CHECK(result.ok);
    CHECK(result.total == 51);
    CHECK(result.truncated);
    REQUIRE(result.results.size() == 1);
    const auto& hit = result.results[0];
    CHECK(hit.seller == "test300Dl");
    CHECK(hit.sellerId == 1234);
    CHECK(hit.store == "Cheap jewels");
    CHECK(hit.mapName == "Lorencia");
    CHECK(hit.x == 130);
    CHECK(hit.y == 125);
    CHECK(hit.price == 3000000);
    CHECK(hit.currency == "Zen");

    REQUIRE(ParseStoreSearchResult(R"({"query":"J","ok":false,"error":"query","message":"Type at least 2 characters.","total":0,"partial":false,"truncated":false,"results":[]})", result));
    CHECK_FALSE(result.ok);
    CHECK(result.error == "query");
    CHECK(result.results.empty());
    CHECK_FALSE(ParseStoreSearchResult("{oops", result));
}

TEST_CASE("S9F16 a failed claim's message stays across the list the server sends after it [gamelogic][s9][gremory]")
{
    GremoryCaseModel model;
    model.OnList(LoadedList());
    REQUIRE(model.BeginClaim(IdB, 0, NowUtc).has_value());

    // The server answers a claim with F5 64, then a fresh F5 62 (GremoryCaseService).
    GremoryClaimResult failed;
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdB + R"(","ok":false,"error":"noSpace","message":"Not enough space in your bag."})", failed));
    model.OnClaimResult(failed);
    model.OnList(LoadedList());
    CHECK(model.Status() == GremoryStatus::ClaimFailed);
    CHECK(model.StatusMessage() == "Not enough space in your bag.");
    CHECK(model.Rewards().size() == 2);

    // The player's own refresh clears it.
    model.BeginRefresh();
    model.OnList(LoadedList());
    CHECK(model.Status() == GremoryStatus::None);
    CHECK(model.StatusMessage().empty());

    // Negative control: after an ok claim the same list leaves no status at all.
    REQUIRE(model.BeginClaim(IdB, 0, NowUtc).has_value());
    GremoryClaimResult ok;
    REQUIRE(ParseGremoryClaimResult(std::string(R"({"id":")") + IdB + R"(","ok":true,"message":"The reward is in your bag."})", ok));
    model.OnClaimResult(ok);
    model.OnList(LoadedList());
    CHECK(model.Status() == GremoryStatus::None);
    CHECK(model.StatusMessage().empty());
}

TEST_CASE("S9F17 the server's u-escapes, a surrogate pair among them, come out as UTF-8 [gamelogic][s9]")
{
    // Normal escaped strings: "\\u" is a backslash and a u in the JSON, as System.Text.Json writes them.
    GremoryList list;
    REQUIRE(ParseGremoryList(std::string("{\"ok\":true,\"rewards\":[{\"id\":\"") + IdA +
                                 "\",\"auth\":7,\"storage\":\"account\",\"sourceEn\":\"Blood Castle\","
                                 "\"sourceVi\":\"Huy\\u1EBFt L\\u00E2u\",\"name\":\"Ring \\uD83D\\uDC8D\"}]}",
                             list));
    REQUIRE(list.ok);
    REQUIRE(list.rewards.size() == 1);
    CHECK(list.rewards[0].sourceVi == "Huy\xE1\xBA\xBFt L\xC3\xA2u");
    CHECK(list.rewards[0].name == "Ring \xF0\x9F\x92\x8D"); // U+1F48D from the pair

    MatchingState state;
    REQUIRE(ParseMatchingState("{\"kind\":\"party\",\"action\":\"post\",\"ok\":false,\"error\":\"title\","
                               "\"message\":\"Ti\\u00EAu \\u0111\\u1EC1 qu\\u00E1 d\\u00E0i.\",\"listings\":[]}",
                               state));
    CHECK(state.message == "Ti\xC3\xAAu \xC4\x91\xE1\xBB\x81 qu\xC3\xA1 d\xC3\xA0i.");

    StoreSearchResult result;
    REQUIRE(ParseStoreSearchResult("{\"ok\":true,\"total\":1,\"results\":[{\"seller\":\"a\",\"store\":\"C\\u1EEDa h\\u00E0ng\","
                                   "\"mapName\":\"Lorencia\",\"name\":\"x\",\"x\":1,\"y\":2}]}",
                                   result));
    REQUIRE(result.results.size() == 1);
    CHECK(result.results[0].store == "C\xE1\xBB\xAD" "a h\xC3\xA0ng");

    // Negative controls: a lone surrogate is broken JSON, and an escape is not read as its raw text.
    CHECK_FALSE(ParseGremoryList(std::string("{\"ok\":true,\"rewards\":[{\"id\":\"") + IdA + "\",\"name\":\"\\uD83D\"}]}", list));
    REQUIRE(ParseMatchingState("{\"ok\":true,\"message\":\"\\u00E2\"}", state));
    CHECK(state.message != "\\u00E2");
    CHECK(state.message == "\xC3\xA2");
}

TEST_CASE("S9F18 a second claim after a timeout gets a fresh 10 s deadline [gamelogic][s9][gremory]")
{
    GremoryCaseModel model; // the default 10 s
    model.OnList(LoadedList());
    REQUIRE(model.BeginClaim(IdA, 1'000, NowUtc).has_value());
    CHECK(model.Tick(11'000));
    CHECK(model.Status() == GremoryStatus::ClaimTimeout);

    REQUIRE(model.BeginClaim(IdA, 50'000, NowUtc).has_value());
    CHECK(model.Status() == GremoryStatus::None);
    CHECK_FALSE(model.Tick(50'001)); // negative control: the old deadline (11 000) would end it here
    CHECK_FALSE(model.Tick(59'999));
    CHECK(model.IsClaiming());
    CHECK(model.Tick(60'000));
    CHECK_FALSE(model.IsClaiming());
}

TEST_CASE("S9F19 a reward whose expiry has passed can't be claimed [gamelogic][s9][gremory]")
{
    GremoryCaseModel model;
    model.OnList(LoadedList());
    const auto& b = model.Rewards()[1];
    REQUIRE(b.id == IdB);
    REQUIRE(b.expiresAtUtc == 1766104800000LL);

    CHECK(IsGremoryClaimable(b, 1766104799999LL));
    CHECK_FALSE(IsGremoryClaimable(b, 1766104800000LL)); // at the expiry it is gone
    CHECK_FALSE(model.BeginClaim(IdB, 0, 1766104800000LL).has_value());
    CHECK_FALSE(model.IsClaiming());

    // Negative controls: a reward with no expiry stays claimable, and so does IdB before its time.
    CHECK(IsGremoryClaimable(model.Rewards()[0], 9'000'000'000'000LL));
    CHECK(model.BeginClaim(IdA, 0, 9'000'000'000'000LL).has_value());
    model.BeginRefresh();
    CHECK(model.BeginClaim(IdB, 0, 1766104799999LL).has_value());
}

TEST_CASE("S9F20 numbers out of range are clamped, not cast [gamelogic][s9]")
{
    MatchingState state;
    REQUIRE(ParseMatchingState(R"({"ok":true,"myListingId":1e30,"myApplication":-1e30,"listings":[{"id":4294967296,"members":1e300,"maxMembers":-5e20,"minLevel":18446744073709551615}]})", state));
    CHECK(state.myListingId == 2147483647);
    CHECK(state.myApplication == -2147483647 - 1);
    REQUIRE(state.listings.size() == 1);
    CHECK(state.listings[0].id == 2147483647);
    CHECK(state.listings[0].members == 2147483647);
    CHECK(state.listings[0].maxMembers == -2147483647 - 1);
    CHECK(state.listings[0].minLevel == 2147483647);

    GremoryList list;
    REQUIRE(ParseGremoryList(std::string(R"({"ok":true,"rewards":[{"id":")") + IdA +
                                 R"(","auth":1,"level":1e300,"expiresAtUtc":1e300,"receivedAtUtc":-1e300}]})",
                             list));
    REQUIRE(list.rewards.size() == 1);
    CHECK(list.rewards[0].level == 2147483647);
    CHECK(list.rewards[0].expiresAtUtc == std::numeric_limits<std::int64_t>::max());
    CHECK(list.rewards[0].receivedAtUtc == std::numeric_limits<std::int64_t>::min());

    // The far expiry counts without overflow, and the days are capped.
    const auto far = GremoryExpiryOf(std::numeric_limits<std::int64_t>::max(), -1);
    CHECK_FALSE(far.expired);
    CHECK(far.days == 2147483647);
    CHECK(GremoryExpiryOf(std::numeric_limits<std::int64_t>::min(), 0).expired);

    // Negative control: numbers in range pass unchanged.
    REQUIRE(ParseMatchingState(R"({"ok":true,"myListingId":12,"listings":[{"id":7,"members":3.0,"maxMembers":10}]})", state));
    CHECK(state.myListingId == 12);
    CHECK(state.listings[0].members == 3);
    CHECK(state.listings[0].maxMembers == 10);
}

TEST_CASE("S9F21 the window menu lists the four Season 9 windows on a Season 9 Realm only [gamelogic][s9]")
{
    const auto rows = SeasonNineMenuRows(true);
    REQUIRE(rows.size() == 4);
    CHECK(rows[0] == MenuWindow::GremoryCase);
    CHECK(rows[1] == MenuWindow::Matching);
    CHECK(rows[2] == MenuWindow::StoreSearch);
    CHECK(rows[3] == MenuWindow::EventInventory);

    // Negative control: no rows on another Realm.
    CHECK(SeasonNineMenuRows(false).empty());
}

TEST_CASE("S9F22 a MU Rummy card is thrown away by its place, and no place stays chosen after it [gamelogic][s9][rummy]")
{
    const auto packet = BuildMuRummyCommandPacket("throw", {2}, 7);
    REQUIRE(packet.size() > 4);
    CHECK(packet[2] == 0xF5);
    CHECK(packet[3] == 0x6C);
    const std::string json(packet.begin() + 4, packet.end());
    CHECK(json.find(R"("action":"throw")") != std::string::npos);
    CHECK(json.find(R"("slots":[2])") != std::string::npos);
    CHECK(json.find(R"("rev":7)") != std::string::npos);

    MuRummyState answer;
    REQUIRE(ParseMuRummyState(R"({"action":"throw","ok":true,"active":true,"rev":8})", answer));
    CHECK(ChangesRummyHand(answer));
    REQUIRE(ParseMuRummyState(R"({"action":"throw","ok":false,"error":"stale_revision","active":true})", answer));
    CHECK(ChangesRummyHand(answer));
    REQUIRE(ParseMuRummyState(R"({"action":"match","ok":true,"active":true})", answer));
    CHECK(ChangesRummyHand(answer));

    // Negative control: a refused throw and a look at the state leave the choice.
    REQUIRE(ParseMuRummyState(R"({"action":"throw","ok":false,"error":"invalid_slots","active":true})", answer));
    CHECK_FALSE(ChangesRummyHand(answer));
    REQUIRE(ParseMuRummyState(R"({"action":"status","ok":true,"active":true})", answer));
    CHECK_FALSE(ChangesRummyHand(answer));
}
