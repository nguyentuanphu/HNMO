#include "stdafx.h"

#include <doctest.h>

#include "UI/Inventory/Trade.h"

#include <chrono>

using mu::ui::window::CTrade;

TEST_CASE("CTrade confirm cooldown runs on steady_clock wall time without mouse updates [ui][trade]")
{
    CTrade trade;
    const auto base = std::chrono::steady_clock::now();

    CHECK(trade.GetMyTradeWait() == 0);
    CHECK(trade.GetMyTradeWaitAt(base) == 0);

    // PartnerConfirm::BothReset starts the cooldown even when UpdateMouseEvent() is never called.
    trade.ProcessToReceiveYourConfirm(UI::Trade::PartnerConfirm::BothReset);
    CHECK(trade.GetMyTradeWait() > 0);
    trade.ClearMyTradeWait();
    CHECK(trade.GetMyTradeWait() == 0);

    // Verify deterministic 6000 ms (150 * 40 ms) wall-clock decay without mouse frames.
    trade.StartMyTradeWait(base);
    CHECK(trade.GetMyTradeWaitAt(base) == 150);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(2999)) == 76);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(3000)) == 75);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(5999)) == 1);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(5999) + std::chrono::microseconds(500)) == 1);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(6000)) == 0);
    CHECK(trade.GetMyTradeWaitAt(base + std::chrono::milliseconds(6500)) == 0);
}
