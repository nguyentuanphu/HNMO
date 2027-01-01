#pragma once

#include <string>
#include <string_view>
#include <vector>

namespace mu::ui::dialog
{
    inline std::vector<std::string> SplitConfirmDialogLine(std::string_view text)
    {
        std::vector<std::string> out;
        if (text.find('#') == std::string_view::npos)
        {
            out.emplace_back(text);
            return out;
        }

        size_t pos = 0;
        while (pos < text.size())
        {
            const size_t next = text.find('#', pos);
            if (next == std::string_view::npos)
            {
                if (pos < text.size())
                    out.emplace_back(text.substr(pos));
                break;
            }
            if (next > pos)
                out.emplace_back(text.substr(pos, next - pos));
            pos = next + 1;
        }
        return out;
    }
} // namespace mu::ui::dialog
