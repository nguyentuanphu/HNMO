#include "stdafx.h"
#include "UI/Windows/S9FeatureShared.h"

#include "Core/Utilities/StringUtils.h"
#include "Network/Server/WSclient.h"
#include "UI/Chat/ChatMessages.h"

#include <chrono>
#include <cwchar>

namespace mu::ui::window::s9
{
Rml::String Text(const wchar_t* text)
{
    return StringUtils::WideToNarrow(text);
}

Rml::String Format(const wchar_t* format, int a, int b)
{
    if (format == nullptr)
        return {};
    wchar_t buffer[256]{};
    std::swprintf(buffer, std::size(buffer), format, a, b);
    return StringUtils::WideToNarrow(buffer);
}

void ChatMessage(const std::string& utf8)
{
    if (utf8.empty())
        return;
    UI::Chat::PostSystem(StringUtils::NarrowToWide(utf8), mu::ui::window::TYPE_SYSTEM_MESSAGE);
}

bool SendToGameServer(const std::uint8_t* data, std::size_t size)
{
    if (SocketClient == nullptr || data == nullptr || size == 0)
        return false;
    SocketClient->Send(reinterpret_cast<const BYTE*>(data), static_cast<int32_t>(size));
    return true;
}

std::int64_t SteadyNowMs()
{
    return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now().time_since_epoch())
        .count();
}

std::int64_t UtcNowMs()
{
    return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch())
        .count();
}
} // namespace mu::ui::window::s9
