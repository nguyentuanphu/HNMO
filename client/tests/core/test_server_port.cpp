#include "doctest.h"

#include "Core/Platform/ServerPort.h"

#include <algorithm>
#include <iterator>
#include <string>

TEST_CASE("Server port parser validates full range [core][network]")
{
    WORD port = 44405;
    CHECK(Core::Platform::ParseServerPort(L"1", port));
    CHECK(port == 1);
    CHECK(Core::Platform::ParseServerPort(L"65535", port));
    CHECK(port == 65535);
    CHECK_FALSE(Core::Platform::ParseServerPort(L"0", port));
    CHECK_FALSE(Core::Platform::ParseServerPort(L"65536", port));
    CHECK_FALSE(Core::Platform::ParseServerPort(L"44405x", port));
    CHECK_FALSE(Core::Platform::ParseServerPort(L"", port));
}

TEST_CASE("Server host copy keeps IP literals and host names that fit [core][network]")
{
    wchar_t out[Core::Platform::MaxServerHostLength + 1] = {};
    CHECK(Core::Platform::CopyServerHost(L"127.127.127.127", out, std::size(out)));
    CHECK(std::wstring(out) == L"127.127.127.127");
    CHECK(Core::Platform::CopyServerHost(L"play.example.com", out, std::size(out)));
    CHECK(std::wstring(out) == L"play.example.com");

    // 253 characters: the longest DNS name.
    const std::wstring longest(253, L'a');
    CHECK(Core::Platform::CopyServerHost(longest, out, std::size(out)));
    CHECK(std::wstring(out) == longest);
}

TEST_CASE("Server host copy refuses a host that does not fit instead of overflowing [core][network]")
{
    // The old /u buffer held 50 characters and a host of 50 or more overflowed it.
    wchar_t shortBuffer[50];
    std::fill(std::begin(shortBuffer), std::end(shortBuffer), L'x');
    CHECK_FALSE(Core::Platform::CopyServerHost(std::wstring(50, L'h'), shortBuffer, std::size(shortBuffer)));
    CHECK(shortBuffer[0] == L'\0');
    CHECK(shortBuffer[1] == L'x'); // nothing written past the terminator

    const std::wstring fortyNine(49, L'h');
    CHECK(Core::Platform::CopyServerHost(fortyNine, shortBuffer, std::size(shortBuffer)));
    CHECK(std::wstring(shortBuffer) == fortyNine);

    wchar_t out[Core::Platform::MaxServerHostLength + 1] = {};
    CHECK_FALSE(Core::Platform::CopyServerHost(std::wstring(Core::Platform::MaxServerHostLength + 1, L'a'), out,
                                               std::size(out)));
    CHECK_FALSE(Core::Platform::CopyServerHost(L"", out, std::size(out)));
    CHECK_FALSE(Core::Platform::CopyServerHost(std::wstring_view(L"a\0b", 3), out, std::size(out)));
    CHECK_FALSE(Core::Platform::CopyServerHost(L"a", out, 0));
    CHECK_FALSE(Core::Platform::CopyServerHost(L"a", nullptr, 4));
}
