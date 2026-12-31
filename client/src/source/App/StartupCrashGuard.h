#pragma once

#include <cstddef>
#include <filesystem>
#include <functional>
#include <string>
#include <string_view>

namespace App
{

/// Converts a filesystem path to UTF-8 without throwing std::system_error on
/// non-ACP characters (for example, accented Vietnamese Windows usernames).
std::string SafePathToUtf8(const std::filesystem::path& path) noexcept;

/// Formats a localized (EN/VI) dialog title when client startup or frame prep fails.
std::string FormatStartupFailureTitle(std::string_view locale);

/// Formats a localized (EN/VI) diagnostic message naming the failing phase and reason.
std::string FormatStartupFailureMessage(
    std::string_view locale,
    std::string_view phase,
    std::string_view detail);

/// Tracks the currently executing startup/frame phase for crash and terminate diagnostics.
void SetActiveStartupPhase(std::string_view phase) noexcept;
std::string GetActiveStartupPhase() noexcept;

/// Executes `fn` inside a C++ exception boundary (`std::exception` and `...`).
/// Returns false and reports `phase` + exception description on failure.
bool RunGuardedStartupStep(
    std::string_view phase,
    const std::function<bool()>& fn,
    const std::function<void(std::string_view phase, std::string_view detail)>& onFailure) noexcept;

/// Same as `RunGuardedStartupStep` for void callbacks (`SDL_AppQuit`, worker threads).
bool RunGuardedVoidStep(
    std::string_view phase,
    const std::function<void()>& fn,
    const std::function<void(std::string_view phase, std::string_view detail)>& onFailure) noexcept;

/// Safely parses whitespace-delimited macro lines into a fixed `[maxSlots][256]`
/// wide buffer, truncating any oversized token to 255 wide characters.
std::size_t ParseMacroLines(
    std::wstring_view content,
    wchar_t (*outMacros)[256],
    std::size_t maxSlots) noexcept;

/// RAII / explicit process-level guard that installs `std::set_terminate` and
/// (on Windows) CRT invalid-parameter + purecall diagnostic handlers so fatal
/// runtime faults log their phase & context instead of terminating silently.
using StartupFaultCallback = std::function<void(std::string_view kind, std::string_view phase, std::string_view detail)>;

void InstallStartupCrashHandlers(StartupFaultCallback callback);
void UninstallStartupCrashHandlers() noexcept;

class ScopedStartupCrashHandlers
{
public:
    explicit ScopedStartupCrashHandlers(StartupFaultCallback callback)
    {
        InstallStartupCrashHandlers(std::move(callback));
    }

    ~ScopedStartupCrashHandlers()
    {
        UninstallStartupCrashHandlers();
    }

    ScopedStartupCrashHandlers(const ScopedStartupCrashHandlers&) = delete;
    ScopedStartupCrashHandlers& operator=(const ScopedStartupCrashHandlers&) = delete;
};

} // namespace App
