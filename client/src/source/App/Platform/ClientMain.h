#pragma once

#include <string_view>

union SDL_Event;

// The client's life as the platform drives it: SDL's main callbacks call these (AppMain.cpp).
bool StartClient(char* commandLine);
bool HandleClientEvent(SDL_Event& event);
bool IterateClient();
void ShutdownClient();

/// Logs a fatal startup or pre-window runtime fault and shows a localized dialog once.
void ReportClientStartupFailure(std::string_view phase, std::string_view detail) noexcept;
