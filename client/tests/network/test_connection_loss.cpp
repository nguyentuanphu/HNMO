// doctest unit tests for what the client does when the connection to the server is lost.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "test_connection_loss"

#include "doctest.h"

#include "Network/Reconnect/ConnectionLoss.h"

TEST_CASE("Every scene has a way back after a lost connection [network]")
{
    CHECK(AfterConnectionLoss(LostIn::World, true) == AfterLoss::Reconnect);
    // Without a password to log in again (the website's ticket, a kick) the world would stand still for ever.
    CHECK(AfterConnectionLoss(LostIn::World, false) == AfterLoss::ReturnToLogin);
    CHECK(AfterConnectionLoss(LostIn::Characters, true) == AfterLoss::ReturnToLogin);
    CHECK(AfterConnectionLoss(LostIn::Characters, false) == AfterLoss::ReturnToLogin);
    CHECK(AfterConnectionLoss(LostIn::Loading, true) == AfterLoss::Wait);
    CHECK(AfterConnectionLoss(LostIn::Loading, false) == AfterLoss::Wait);
    CHECK(AfterConnectionLoss(LostIn::LoginScreen, false) == AfterLoss::LoginScreenHandles);
}

TEST_CASE("The login screen says why the player is back [network]")
{
    CHECK(NoticeAfterLoss(LostIn::World, false) == LossNotice::SignInAgain);
    CHECK(NoticeAfterLoss(LostIn::Characters, false) == LossNotice::Disconnected);
    CHECK(NoticeAfterLoss(LostIn::World, true) == LossNotice::Kicked);
    CHECK(NoticeAfterLoss(LostIn::Characters, true) == LossNotice::Kicked);
}

TEST_CASE("A reconnect logs in again only into refusals that pass, and not for ever [network]")
{
    for (const int passing : {0x03, 0x04, 0x07})
    {
        CHECK(TriesAgainAfterRefusal(static_cast<std::uint8_t>(passing), 1));
        CHECK(TriesAgainAfterRefusal(static_cast<std::uint8_t>(passing), MaxReconnectLogins - 1));
        CHECK_FALSE(TriesAgainAfterRefusal(static_cast<std::uint8_t>(passing), MaxReconnectLogins));
    }
    for (const int final : {0x00, 0x02, 0x05, 0x06, 0x08, 0x09, 0x0a, 0x11, 0x40, 0xc0})
    {
        CHECK_FALSE(TriesAgainAfterRefusal(static_cast<std::uint8_t>(final), 1));
    }
}
