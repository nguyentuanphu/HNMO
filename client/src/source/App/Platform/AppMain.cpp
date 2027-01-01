// The client's entry point on every platform. SDL runs the loop and calls these once each: init, then an event or
// a frame at a time, then quit, even after a failed init. The browser and Android drive it the same way.
#define SDL_MAIN_USE_CALLBACKS
#include <SDL3/SDL_main.h>

#include "App/Platform/ClientMain.h"
#include "App/HangWatchdog.h"
#include "App/StartupCrashGuard.h"

#include <string>

SDL_AppResult SDL_AppInit(void** /*appState*/, int argc, char* argv[])
{
    std::string commandLine;
    for (int index = 1; index < argc; ++index)
    {
        if (!commandLine.empty())
            commandLine += ' ';
        commandLine += argv[index];
    }
    const auto reportFailure = [](std::string_view phase, std::string_view detail)
    {
        ReportClientStartupFailure(phase, detail);
    };
    return App::RunGuardedStartupStep(
               "SDL_AppInit", [&commandLine]() { return StartClient(commandLine.data()); }, reportFailure)
               ? SDL_APP_CONTINUE
               : SDL_APP_FAILURE;
}

SDL_AppResult SDL_AppEvent(void* /*appState*/, SDL_Event* event)
{
    const auto reportFailure = [](std::string_view phase, std::string_view detail)
    {
        ReportClientStartupFailure(phase, detail);
    };
    bool shouldContinue = false;
    if (!App::RunGuardedStartupStep(
            "SDL_AppEvent",
            [event, &shouldContinue]()
            {
                shouldContinue = HandleClientEvent(*event);
                return true;
            },
            reportFailure))
    {
        return SDL_APP_FAILURE;
    }
    return shouldContinue ? SDL_APP_CONTINUE : SDL_APP_SUCCESS;
}

SDL_AppResult SDL_AppIterate(void* /*appState*/)
{
    App::GlobalHangWatchdog().MarkFirstFrame();
    App::GlobalHangWatchdog().RecordHeartbeat("SDL_AppIterate");
    const auto reportFailure = [](std::string_view phase, std::string_view detail)
    {
        ReportClientStartupFailure(phase, detail);
    };
    bool shouldContinue = false;
    if (!App::RunGuardedStartupStep(
            "SDL_AppIterate",
            [&shouldContinue]()
            {
                shouldContinue = IterateClient();
                return true;
            },
            reportFailure))
    {
        return SDL_APP_FAILURE;
    }
    return shouldContinue ? SDL_APP_CONTINUE : SDL_APP_SUCCESS;
}

void SDL_AppQuit(void* /*appState*/, SDL_AppResult /*result*/)
{
    App::RunGuardedVoidStep(
        "SDL_AppQuit", []() { ShutdownClient(); },
        [](std::string_view, std::string_view) {});
}
