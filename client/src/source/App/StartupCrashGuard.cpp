#include "App/HangWatchdog.h"
#include "App/StartupCrashGuard.h"

#include <algorithm>
#include <array>
#include <cstdio>
#include <cstring>
#include <exception>
#include <mutex>

#ifdef _WIN32
#include <crtdbg.h>
#include <cstdlib>
#endif

namespace App
{
namespace
{

std::mutex g_crashGuardMutex;
char g_activePhase[128] = "startup";
StartupFaultCallback g_faultCallback;
std::terminate_handler g_previousTerminate = nullptr;
bool g_handlersInstalled = false;

#ifdef _WIN32
_invalid_parameter_handler g_previousInvalidParam = nullptr;
_purecall_handler g_previousPurecall = nullptr;
#endif

std::string NarrowFromWideLossy(const wchar_t* wideText) noexcept
{
    if (!wideText)
    {
        return {};
    }

    std::string result;
    try
    {
        while (*wideText != L'\0' && result.size() < 240u)
        {
            const wchar_t ch = *wideText++;
            result.push_back((ch >= 0x20 && ch <= 0x7E) ? static_cast<char>(ch) : '?');
        }
    }
    catch (...)
    {
        return {};
    }
    return result;
}

void DispatchFaultReport(std::string_view kind, std::string_view detail) noexcept
{
    StartupFaultCallback cb;
    std::string phase;
    {
        std::lock_guard<std::mutex> lock(g_crashGuardMutex);
        cb = g_faultCallback;
        phase = g_activePhase;
    }

    if (cb)
    {
        try
        {
            cb(kind, phase, detail);
        }
        catch (...)
        {
            // Fault handlers must never throw into CRT/terminate unwind paths.
        }
    }
}

[[noreturn]] void HandleProcessTerminate()
{
    std::string detail = "std::terminate invoked";
    if (const std::exception_ptr current = std::current_exception())
    {
        try
        {
            std::rethrow_exception(current);
        }
        catch (const std::exception& ex)
        {
            detail = ex.what() ? ex.what() : "std::exception (empty)";
        }
        catch (...)
        {
            detail = "non-std C++ exception";
        }
    }

    DispatchFaultReport("terminate", detail);

    if (g_previousTerminate != nullptr)
    {
        g_previousTerminate();
    }
    std::abort();
}

#ifdef _WIN32
void __cdecl HandleInvalidParameter(
    const wchar_t* expression,
    const wchar_t* function,
    const wchar_t* file,
    unsigned int line,
    uintptr_t /*reserved*/)
{
    std::string detail = "CRT invalid parameter";
    try
    {
        const std::string exprStr = NarrowFromWideLossy(expression);
        const std::string funcStr = NarrowFromWideLossy(function);
        const std::string fileStr = NarrowFromWideLossy(file);
        if (!funcStr.empty() || !exprStr.empty())
        {
            detail = "CRT invalid parameter";
            if (!funcStr.empty())
            {
                detail += " in " + funcStr;
            }
            if (!exprStr.empty())
            {
                detail += " (" + exprStr + ")";
            }
            if (!fileStr.empty())
            {
                detail += " @ " + fileStr + ":" + std::to_string(line);
            }
        }
    }
    catch (...)
    {
    }

    DispatchFaultReport("crt_invalid_parameter", detail);
    // Do not fall into default MSVC __fastfail(0xc0000409) without returning cleanly
    // when CRT APIs check errno/return failure; callers inspect errno/nullptr directly.
}

void __cdecl HandlePurecall()
{
    DispatchFaultReport("purecall", "pure virtual function call");
    std::abort();
}
#endif

} // namespace

std::string SafePathToUtf8(const std::filesystem::path& path) noexcept
{
    try
    {
        if (path.empty())
        {
            return {};
        }

        const auto u8 = path.u8string();
        std::string out;
        out.reserve(u8.size());
        for (char8_t ch : u8)
        {
            out.push_back(static_cast<char>(ch));
        }
        return out;
    }
    catch (...)
    {
        return "<unrepresentable-path>";
    }
}

std::string FormatStartupFailureTitle(std::string_view locale)
{
    if (locale == "vi")
    {
        return "HNMO - Lỗi khởi động game";
    }
    return "HNMO - Startup Error";
}

std::string FormatStartupFailureMessage(
    std::string_view locale,
    std::string_view phase,
    std::string_view detail)
{
    const std::string phaseText = phase.empty() ? "startup" : std::string(phase);
    const std::string detailText = detail.empty() ? "unknown error" : std::string(detail);

    if (locale == "vi")
    {
        return "Game gặp lỗi trong quá trình khởi động (" + phaseText +
               ") nên không thể mở cửa sổ trò chơi.\n\n"
               "Hãy mở HNMO Launcher và chọn \"Sửa lỗi tệp game\" (Repair files), hoặc gửi tệp "
               "MuError.log / HNMO-error.log cho quản trị viên.\n\nChi tiết: " +
               detailText;
    }

    return "The client encountered a startup error (" + phaseText +
           ") before opening the game window.\n\n"
           "Please open HNMO Launcher and run \"Repair files\", or share MuError.log / "
           "HNMO-error.log for support.\n\nDetail: " +
           detailText;
}

void SetActiveStartupPhase(std::string_view phase) noexcept
{
    {
        std::lock_guard<std::mutex> lock(g_crashGuardMutex);
        const std::size_t len = (std::min)(phase.size(), sizeof(g_activePhase) - 1);
        if (len > 0)
        {
            std::memcpy(g_activePhase, phase.data(), len);
        }
        g_activePhase[len] = '\0';
    }
    try
    {
        GlobalHangWatchdog().RecordBreadcrumb(std::string("phase=") + std::string(phase));
    }
    catch (...)
    {
    }
}

std::string GetActiveStartupPhase() noexcept
{
    try
    {
        std::lock_guard<std::mutex> lock(g_crashGuardMutex);
        return std::string(g_activePhase);
    }
    catch (...)
    {
        return "startup";
    }
}

bool RunGuardedStartupStep(
    std::string_view phase,
    const std::function<bool()>& fn,
    const std::function<void(std::string_view phase, std::string_view detail)>& onFailure) noexcept
{
    SetActiveStartupPhase(phase);
    try
    {
        return fn ? fn() : false;
    }
    catch (const std::exception& ex)
    {
        const char* what = ex.what() ? ex.what() : "std::exception";
        if (onFailure)
        {
            try
            {
                onFailure(phase, what);
            }
            catch (...)
            {
            }
        }
        return false;
    }
    catch (...)
    {
        if (onFailure)
        {
            try
            {
                onFailure(phase, "unknown non-std exception");
            }
            catch (...)
            {
            }
        }
        return false;
    }
}

bool RunGuardedVoidStep(
    std::string_view phase,
    const std::function<void()>& fn,
    const std::function<void(std::string_view phase, std::string_view detail)>& onFailure) noexcept
{
    return RunGuardedStartupStep(
        phase,
        [&fn]() -> bool
        {
            if (fn)
            {
                fn();
            }
            return true;
        },
        onFailure);
}

std::size_t ParseMacroLines(
    std::wstring_view content,
    wchar_t (*outMacros)[256],
    std::size_t maxSlots) noexcept
{
    if (!outMacros || maxSlots == 0)
    {
        return 0;
    }

    for (std::size_t slot = 0; slot < maxSlots; ++slot)
    {
        outMacros[slot][0] = L'\0';
    }

    auto isSpace = [](wchar_t ch) noexcept
    {
        return ch == L' ' || ch == L'\t' || ch == L'\r' || ch == L'\n' || ch == L'\v' || ch == L'\f';
    };

    std::size_t count = 0;
    std::size_t i = 0;
    while (i < content.size() && count < maxSlots)
    {
        while (i < content.size() && isSpace(content[i]))
        {
            ++i;
        }
        if (i >= content.size())
        {
            break;
        }

        std::size_t outLen = 0;
        while (i < content.size() && !isSpace(content[i]))
        {
            if (outLen < 255)
            {
                outMacros[count][outLen++] = content[i];
            }
            ++i;
        }
        outMacros[count][outLen] = L'\0';
        ++count;
    }

    return count;
}

void InstallStartupCrashHandlers(StartupFaultCallback callback)
{
    std::lock_guard<std::mutex> lock(g_crashGuardMutex);
    g_faultCallback = std::move(callback);
    if (g_handlersInstalled)
    {
        return;
    }

    g_previousTerminate = std::set_terminate(HandleProcessTerminate);
#ifdef _WIN32
    g_previousInvalidParam = _set_invalid_parameter_handler(HandleInvalidParameter);
    g_previousPurecall = _set_purecall_handler(HandlePurecall);
#endif
    g_handlersInstalled = true;
}

void UninstallStartupCrashHandlers() noexcept
{
    std::lock_guard<std::mutex> lock(g_crashGuardMutex);
    if (!g_handlersInstalled)
    {
        g_faultCallback = nullptr;
        return;
    }

    std::set_terminate(g_previousTerminate);
    g_previousTerminate = nullptr;
#ifdef _WIN32
    _set_invalid_parameter_handler(g_previousInvalidParam);
    g_previousInvalidParam = nullptr;
    _set_purecall_handler(g_previousPurecall);
    g_previousPurecall = nullptr;
#endif
    g_faultCallback = nullptr;
    g_handlersInstalled = false;
}

} // namespace App
