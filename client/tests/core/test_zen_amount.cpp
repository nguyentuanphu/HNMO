#include "doctest.h"

#include "GameLogic/Items/SocketOptionValues.h"
#include "GameLogic/Items/ZenAmount.h"

using GameLogic::Items::DigitCount;
using GameLogic::Items::kMaxInventoryZen;
using GameLogic::Items::kMaxVaultZen;
using GameLogic::Items::MaxVaultDeposit;
using GameLogic::Items::MaxVaultWithdraw;
using GameLogic::Items::ParseTradeZenAmount;
using GameLogic::Items::ParseVaultZenAmount;

TEST_CASE("Vault zen input parses the leading digits")
{
    CHECK(ParseVaultZenAmount(L"") == 0);
    CHECK(ParseVaultZenAmount(L"99999999") == 99'999'999);
    CHECK(ParseVaultZenAmount(L"2147483647") == kMaxVaultZen);
    CHECK(ParseVaultZenAmount(L"12a34") == 12);
    CHECK(ParseVaultZenAmount(L"-5") == 0);
}

TEST_CASE("Vault zen input above the vault limit stays above it without overflowing")
{
    CHECK(ParseVaultZenAmount(L"2147483648") > kMaxVaultZen);
    CHECK(ParseVaultZenAmount(L"99999999999999999999") > kMaxVaultZen);
}

TEST_CASE("A trade and a store price take as much zen as an inventory holds")
{
    CHECK(ParseTradeZenAmount(L"") == 0);
    CHECK(ParseTradeZenAmount(L"100000000") == 100'000'000);
    CHECK(ParseTradeZenAmount(L"2147483647") == 2'147'483'647);
    CHECK(ParseTradeZenAmount(L"9999999999") == 2'147'483'647);
}

TEST_CASE("Digit count sizes the vault zen input")
{
    CHECK(DigitCount(0) == 1);
    CHECK(DigitCount(9) == 1);
    CHECK(DigitCount(10) == 2);
    CHECK(DigitCount(kMaxVaultZen) == 10);
}

TEST_CASE("Vault moves are limited by the zen the target can take")
{
    CHECK(MaxVaultDeposit(500, 0) == 500);
    CHECK(MaxVaultDeposit(2'000'000'000, 2'146'483'647) == 1'000'000);
    CHECK(MaxVaultDeposit(500, kMaxVaultZen) == 0);
    CHECK(MaxVaultWithdraw(1'200, 0) == 1'200);
    CHECK(MaxVaultWithdraw(kMaxVaultZen, 2'147'482'647) == 1'000);
    CHECK(MaxVaultWithdraw(500, kMaxInventoryZen) == 0);
}

TEST_CASE("A seed sphere's option has the value the server gives in its season")
{
    using GameLogic::Items::SocketOptionValue;
    // Shield protection: the game's file says 30 % at sphere level 5.
    CHECK(SocketOptionValue(false, 12, 5, 30) == 20);
    CHECK(SocketOptionValue(true, 12, 5, 30) == 30);
    CHECK(SocketOptionValue(false, 12, 4, 20) == 20);
    // Maximum AG and AG recovery are higher in Season 9 only.
    CHECK(SocketOptionValue(false, 25, 1, 25) == 25);
    CHECK(SocketOptionValue(true, 25, 1, 25) == 50);
    CHECK(SocketOptionValue(true, 25, 5, 50) == 130);
    CHECK(SocketOptionValue(false, 26, 5, 15) == 15);
    CHECK(SocketOptionValue(true, 26, 5, 15) == 13);
    // Every other option, and a level outside the five, keeps the file's value.
    CHECK(SocketOptionValue(true, 13, 5, 8) == 8);
    CHECK(SocketOptionValue(true, 25, 0, 25) == 25);
}
