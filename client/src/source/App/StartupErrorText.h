#pragma once

#include <string>
#include <string_view>

namespace App
{
// What the player reads when the game can't start. `detail` is the technical English line, the same as in
// the error report; in Vietnamese it stands below a sentence which says what to do.
inline bool HasRawTechnicalToken(std::string_view detail) noexcept
{
    return detail.find("0x") != std::string_view::npos ||
           detail.find("0X") != std::string_view::npos ||
           detail.find("errno") != std::string_view::npos;
}

inline std::string DataCheckFailedText(std::string_view locale, const std::string& detail)
{
    const bool hideRaw = HasRawTechnicalToken(detail) || detail.empty();
    if (locale != "vi")
    {
        if (hideRaw)
        {
            return "Game data files are missing or damaged. Please open HNMO Launcher and run \"Repair files\" "
                   "(technical details were saved to HNMO-error.log).";
        }
        return detail;
    }
    if (hideRaw)
    {
        return "Tệp dữ liệu game bị thiếu hoặc bị hỏng nên không thể khởi động. Hãy mở HNMO Launcher và chọn "
               "\"Sửa lỗi tệp game\" (chi tiết kỹ thuật đã được ghi trong HNMO-error.log).";
    }
    return "Tệp dữ liệu game bị thiếu hoặc bị hỏng nên game không khởi động được. Hãy mở HNMO Launcher và chọn "
           "\"Sửa lỗi tệp game\".\n\nChi tiết: " +
           detail;
}

inline std::string ClientFolderFailedText(std::string_view locale, const std::string& detail)
{
    const bool hideRaw = HasRawTechnicalToken(detail) || detail.empty();
    if (locale != "vi")
    {
        if (hideRaw)
        {
            return "Unable to access the game folder. Please open HNMO Launcher and run \"Repair files\", or reinstall HNMO "
                   "(details were saved to HNMO-error.log).";
        }
        return detail;
    }
    if (hideRaw)
    {
        return "Không mở được thư mục game. Hãy mở HNMO Launcher và chọn \"Sửa lỗi tệp game\", hoặc cài lại HNMO "
               "(chi tiết đã được ghi trong HNMO-error.log).";
    }
    return "Không mở được thư mục game. Hãy mở HNMO Launcher và chọn \"Sửa lỗi tệp game\", hoặc cài lại HNMO.\n\n"
           "Chi tiết: " +
           detail;
}
} // namespace App
