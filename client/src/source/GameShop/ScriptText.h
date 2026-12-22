#pragma once

#include <string>
#include <string_view>

namespace GameShop
{
// A text of the shop's script files (a category, package, description, product or unit) as the player reads it: in
// Vietnamese where `locale` is "vi" and the text has one, else as written. A description's lines ('#' between them) are
// said one by one. The script's "&nbsp;" for no unit is said as nothing.
[[nodiscard]] std::wstring ScriptText(const wchar_t* text, std::string_view locale);
} // namespace GameShop
