// Tests for CL-124c: Desktop C++ Config (config.ini / Settings) corruption & bounds-clamp hardening.

#include "doctest.h"

#include "Data/GameConfig/GameConfigValidation.h"

using namespace GameConfigValidation;

TEST_CASE("CL124c Window width/height, audio volume, and FPS cap clamp corrupted or out-of-range values")
{
    CHECK(ValidateWindowWidth(-100, 1024) == 1024);
    CHECK(ValidateWindowWidth(0, 1024) == 1024);
    CHECK(ValidateWindowWidth(320, 1024) == 640);
    CHECK(ValidateWindowWidth(99999, 1024) == 7680);
    CHECK(ValidateWindowWidth(1920, 1024) == 1920);

    CHECK(ValidateWindowHeight(-1, 768) == 768);
    CHECK(ValidateWindowHeight(200, 768) == 480);
    CHECK(ValidateWindowHeight(99999, 768) == 4320);
    CHECK(ValidateWindowHeight(1080, 768) == 1080);

    CHECK(ValidateAudioVolume(-50, 5) == 0);
    CHECK(ValidateAudioVolume(5, 5) == 5);
    CHECK(ValidateAudioVolume(999, 5) == 10);

    CHECK(ValidateFpsCap(-1) == -1);
    CHECK(ValidateFpsCap(0) == -1);
    CHECK(ValidateFpsCap(5) == 15);
    CHECK(ValidateFpsCap(60) == 60);
    CHECK(ValidateFpsCap(99999) == 500);
}

TEST_CASE("CL124c ParseBoundedInt handles empty, malformed, and huge overflow config values safely")
{
    CHECK(ParseBoundedInt(L"", 1024, 640, 7680) == 1024);
    CHECK(ParseBoundedInt(L"   \t\r\n", 1024, 640, 7680) == 1024);
    CHECK(ParseBoundedInt(L"abc123", 1024, 640, 7680) == 1024);
    CHECK(ParseBoundedInt(L"-", 1024, 640, 7680) == 1024);
    CHECK(ParseBoundedInt(L"99999999999999999999999", 1024, 640, 7680) == 7680);
    CHECK(ParseBoundedInt(L"-99999999999999999999999", 1024, 640, 7680) == 640);
    CHECK(ParseBoundedInt(L"  1280 ", 1024, 640, 7680) == 1280);
}

TEST_CASE("CL124c Server port, IP, and UI locale fall back safely on corrupted values")
{
    CHECK(ValidateServerPort(0, 44406) == 44406);
    CHECK(ValidateServerPort(-1, 44406) == 44406);
    CHECK(ValidateServerPort(70000, 44406) == 44406);
    CHECK(ValidateServerPort(44405, 44406) == 44405);

    CHECK(ValidateServerIP(L"  \t  ", L"localhost") == L"localhost");
    CHECK(ValidateServerIP(L" 127.0.0.1 ", L"localhost") == L"127.0.0.1");

    CHECK(NormalizeDesktopUiLocale(L"vi") == L"vi");
    CHECK(NormalizeDesktopUiLocale(L"corrupt-locale") == L"en");
    CHECK(NormalizeDesktopUiLocale(L"") == L"en");
}
