#pragma once

#include "Core/Platform/WinCompat.h"

#include <cstddef>
#include <string_view>

namespace Core::Platform
{
[[nodiscard]] bool ParseServerPort(std::wstring_view value, WORD& port);

// Room for the connect server host a launcher passes with /u: a DNS name is at most 253 characters.
inline constexpr std::size_t MaxServerHostLength = 255;

// Copies a server host (IP literal or host name) into out[outCount], NUL-terminated. Refuses (and leaves out empty)
// an empty host, one with an embedded NUL, and one that does not fit: a cut host name would name another host.
[[nodiscard]] bool CopyServerHost(std::wstring_view value, wchar_t* out, std::size_t outCount);
}
