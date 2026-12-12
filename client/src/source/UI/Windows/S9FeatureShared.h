#pragma once

// Small helpers the Season 9 server feature windows (Gremory Case, matching, store search, event inventory) share.

#include <RmlUi/Core/Types.h>

#include <cstddef>
#include <cstdint>
#include <string>

namespace mu::ui::window::s9
{
/// A Game text (wide) as the UTF-8 an RmlUi model holds.
Rml::String Text(const wchar_t* text);

/// A Game text with printf numbers, e.g. L"%dd %dh left".
Rml::String Format(const wchar_t* format, int a, int b = 0);

/// Writes a server's (UTF-8) or the window's message to the chat as a system line.
void ChatMessage(const std::string& utf8);

/// Sends a packet built by GameLogic::SeasonNine::Features to the game server; false when there is no connection.
bool SendToGameServer(const std::uint8_t* data, std::size_t size);

/// Milliseconds of a steady clock, for timeouts.
std::int64_t SteadyNowMs();

/// Milliseconds since 1970 (UTC), for expiry times.
std::int64_t UtcNowMs();
} // namespace mu::ui::window::s9
