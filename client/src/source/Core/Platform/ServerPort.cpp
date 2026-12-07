#include "stdafx.h"

#include "ServerPort.h"

#include <cerrno>
#include <cwchar>
#include <string>

namespace Core::Platform
{
bool ParseServerPort(std::wstring_view value, WORD& port)
{
    if (value.empty())
    {
        return false;
    }

    const std::wstring text(value);
    wchar_t* end = nullptr;
    errno = 0;
    const long parsed = std::wcstol(text.c_str(), &end, 10);
    if (errno != 0 || end != text.c_str() + text.size() || parsed <= 0 || parsed > 65535)
    {
        return false;
    }

    port = static_cast<WORD>(parsed);
    return true;
}

bool CopyServerHost(std::wstring_view value, wchar_t* out, std::size_t outCount)
{
    if (out == nullptr || outCount == 0)
    {
        return false;
    }

    out[0] = L'\0';
    if (value.empty() || value.size() >= outCount || value.find(L'\0') != std::wstring_view::npos)
    {
        return false;
    }

    value.copy(out, value.size());
    out[value.size()] = L'\0';
    return true;
}
}
