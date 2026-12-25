#pragma once

#include <string>
#include <string_view>

namespace App
{
// What the player reads when the game can't start. `detail` is the technical English line, the same as in
// the error report; in Vietnamese it stands below a sentence which says what to do.
inline std::string DataCheckFailedText(std::string_view locale, const std::string& detail)
{
    if (locale != "vi")
        return detail;
    return "Tệp dữ liệu game bị thiếu hoặc bị hỏng nên game không khởi động được. Hãy mở HNMO Launcher và chọn "
           "\"Sửa lỗi tệp game\".\n\nChi tiết: " +
           detail;
}

inline std::string ClientFolderFailedText(std::string_view locale, const std::string& detail)
{
    if (locale != "vi")
        return detail;
    return "Không mở được thư mục game. Hãy mở HNMO Launcher và chọn \"Sửa lỗi tệp game\", hoặc cài lại HNMO.\n\n"
           "Chi tiết: " +
           detail;
}
} // namespace App
