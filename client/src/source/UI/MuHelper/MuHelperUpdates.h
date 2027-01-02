#pragma once

#include "MUHelper/MuHelperData.h"

namespace UI::MuHelper
{
// The configuration the server saved for this character, shown in the MU Helper window.
void LoadSavedConfig(const MUHelper::ConfigData& config);
// Marks HNMO numeric fields dirty so an open Auto Play window picks up newly received server prefs.
void RefreshHnmoInputs();
}
