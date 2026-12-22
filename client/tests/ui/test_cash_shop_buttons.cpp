// doctest unit tests for the cash shop's buttons: which addresses of the host's website may open, the refresh button's
// lock and notice, and the gift button's mode.

#include <doctest.h>

#include <chrono>
#include <string>

#include "GameShop/BalanceRefresh.h"
#include "GameShop/GiftMode.h"
#include "GameShop/HostWebsite.h"
#include "GameShop/OpenRequest.h"

using namespace std::chrono_literals;
using GameShop::BalanceRefresh;
using GameShop::GiftMode;
using GameShop::OpenRequest;
using GameShop::PackageAction;
namespace HostWebsite = GameShop::HostWebsite;

TEST_CASE("the top-up page is the host's, for the player's realm [ui][ingameshop]")
{
    for (const char* season : {"s6", "s9", "arena", "classic"})
    {
        CHECK(HostWebsite::PageUrl("https://play.example:443", HostWebsite::kTopUpPath, season) ==
              std::string("https://play.example:443/topup.html?season=") + season);
    }
    CHECK(HostWebsite::PageUrl("http://localhost:8080", HostWebsite::kTopUpPath, "s6") ==
          "http://localhost:8080/topup.html?season=s6");
    CHECK(HostWebsite::PageUrl("", HostWebsite::kTopUpPath, "s6").empty());
}

TEST_CASE("the season goes before a fragment and after other values [ui][ingameshop]")
{
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html?id=3#top", "s9") == "https://h:443/news.html?id=3&season=s9#top");
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html#a?b", "s9") == "https://h:443/news.html?season=s9#a?b");
    CHECK(HostWebsite::PageUrl("https://h:443", "/", "") == "https://h:443/");
}

TEST_CASE("a season the host put into the link stays [ui][ingameshop]")
{
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html?season=arena", "s9") == "https://h:443/news.html?season=arena");
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html?id=3&season=s6#top", "s9") ==
          "https://h:443/news.html?id=3&season=s6#top");
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html?preseason=1", "s9") ==
          "https://h:443/news.html?preseason=1&season=s9");
    CHECK(HostWebsite::PageUrl("https://h:443", "/news.html#season=s6", "s9") ==
          "https://h:443/news.html?season=s9#season=s6");
}

TEST_CASE("a shop the server never opened can be asked for again [ui][ingameshop]")
{
    const OpenRequest::Clock::time_point start{1h};
    OpenRequest request;
    CHECK_FALSE(request.IsWaiting(start));
    request.Ask(start);
    CHECK(request.IsWaiting(start + 4999ms));
    CHECK_FALSE(request.IsWaiting(start + OpenRequest::kAnswerWait));
    request.Ask(start + 6s);
    request.Answered();
    CHECK_FALSE(request.IsWaiting(start + 6s));
}

TEST_CASE("nothing but a page of the host's own website opens [ui][ingameshop]")
{
    const std::string refused[] = {
        "",
        "topup.html",
        "#",
        "https://other.example/",
        "javascript:alert(1)",
        "//other.example/",
        "/\\other.example/",
        "\\\\other.example/",
        "/a\\b",
        "@other.example/",
        ":8443/",
        ".other.example/",
        "/\t/other.example/",
        "/\n/other.example/",
        " /topup.html",
        "/top up.html",
        "/a\"b",
        "/a<b>",
        std::string("/a\0b", 4),
        "/caf\xC3\xA9",
        "/" + std::string(512, 'a'),
    };
    for (const std::string& path : refused)
    {
        CAPTURE(path);
        CHECK_FALSE(HostWebsite::IsOwnPath(path));
        CHECK(HostWebsite::PageUrl("https://h:443", path, "s6").empty());
    }

    // Behind the first slash these name no other host.
    CHECK(HostWebsite::IsOwnPath("/@other.example"));
    CHECK(HostWebsite::IsOwnPath("/redirect?to=//other.example"));
}

TEST_CASE("the refresh button is locked for two seconds [ui][ingameshop]")
{
    const BalanceRefresh::Clock::time_point start{1h};
    BalanceRefresh refresh;
    CHECK_FALSE(refresh.IsLocked(start));
    CHECK(refresh.Press(start));
    CHECK(refresh.IsLocked(start + 1999ms));
    CHECK_FALSE(refresh.Press(start + 1999ms));
    CHECK_FALSE(refresh.IsLocked(start + 2s));
    CHECK(refresh.Press(start + 2s));
}

TEST_CASE("the balance is only called updated when the player's press is answered [ui][ingameshop]")
{
    const BalanceRefresh::Clock::time_point start{1h};
    BalanceRefresh refresh;

    SUBCASE("the balance the opening shop asks for")
    {
        CHECK_FALSE(refresh.TakeAnswer(start));
    }
    SUBCASE("one notice for one press")
    {
        REQUIRE(refresh.Press(start));
        refresh.ExpectAnswer(start);
        CHECK(refresh.TakeAnswer(start + 100ms));
        CHECK_FALSE(refresh.TakeAnswer(start + 200ms));
    }
    SUBCASE("an answer that never came: a later balance is another one's")
    {
        REQUIRE(refresh.Press(start));
        refresh.ExpectAnswer(start);
        CHECK_FALSE(refresh.TakeAnswer(start + BalanceRefresh::kAnswerWait));
    }
    SUBCASE("a preview asks nothing, so nothing is called updated")
    {
        REQUIRE(refresh.Press(start));
        CHECK(refresh.IsLocked(start + 1s));
        CHECK_FALSE(refresh.TakeAnswer(start + 100ms));
    }
    SUBCASE("the shop closed meanwhile")
    {
        REQUIRE(refresh.Press(start));
        refresh.ExpectAnswer(start);
        refresh.Forget();
        CHECK_FALSE(refresh.TakeAnswer(start + 100ms));
        CHECK(refresh.IsLocked(start + 100ms));
    }
}

TEST_CASE("without the gift mode a click buys [ui][ingameshop]")
{
    GiftMode mode;
    CHECK(mode.Choose(true, 1) == PackageAction::Buy);
    CHECK(mode.Choose(false, 1) == PackageAction::Buy);
    CHECK(mode.Choose(true, 3) == PackageAction::BuyOption);
    CHECK(mode.Choose(true, 0) == PackageAction::None);
}

TEST_CASE("in the gift mode the package the player clicks is given [ui][ingameshop]")
{
    GiftMode mode;
    REQUIRE(mode.Toggle());

    SUBCASE("one price: its gift window opens and the choice is complete")
    {
        CHECK(mode.Choose(true, 1) == PackageAction::Gift);
        CHECK_FALSE(mode.IsOn());
    }
    SUBCASE("several prices: the choice is complete once the price is picked")
    {
        CHECK(mode.Choose(true, 3) == PackageAction::GiftOption);
        CHECK(mode.IsOn());
        mode.End();
        CHECK_FALSE(mode.IsOn());
    }
    SUBCASE("one that can't be given says so and the mode stays on")
    {
        CHECK(mode.Choose(false, 1) == PackageAction::NotGiftable);
        CHECK(mode.Choose(false, 3) == PackageAction::NotGiftable);
        CHECK(mode.IsOn());
        CHECK(mode.Choose(true, 1) == PackageAction::Gift);
    }
    SUBCASE("the button ends it")
    {
        CHECK_FALSE(mode.Toggle());
        CHECK(mode.Choose(true, 1) == PackageAction::Buy);
    }
}
