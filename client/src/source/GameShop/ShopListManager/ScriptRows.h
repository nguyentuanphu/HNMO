#pragma once

#include <optional>
#include <string>
#include <vector>

namespace GameShop::ScriptFile
{
// The rows of a shop script in the client's data (hnmo.pak or a loose file), without line breaks and byte order mark:
// UTF-8 or UTF-16LE when its byte order mark says so, else the system's code page. Empty when there is no such file.
std::optional<std::vector<std::wstring>> ReadRows(const std::wstring& path);
} // namespace GameShop::ScriptFile
