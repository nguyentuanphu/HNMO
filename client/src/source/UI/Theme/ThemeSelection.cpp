#include "stdafx.h"

#include "UI/Theme/ThemeSelection.h"

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Render/RmlUi/RmlUiRuntime.h"
#include "UI/RmlBridge/RmlTheme.h"

namespace UI::Theme
{
bool Select(const std::string& name, Persistence persistence)
{
    const std::string target = UI::RmlBridge::ResolvePlayerThemeName(name);
    if (!UI::RmlBridge::ThemeExists(target))
        return false;

    auto& config = GameConfig::GetInstance();
    config.SetRmlTheme(StringUtils::NarrowToWide(target));
    if (persistence == Persistence::Saved)
        config.Save();
    UI::RmlBridge::SetActiveThemeName(target);
    if (RmlUiRuntime::Instance().IsCreated())
        UI::RmlBridge::BeginAsyncThemeReload();
    else
        UI::RmlBridge::ReloadAllThemedDocuments();
    return true;
}
} // namespace UI::Theme
