// <copyright file="LiveEventsWatchProcess.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "UI/QoL/LiveEventsWatchProcess.h"

#include "json.hpp"

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <limits>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <cerrno>
#include <csignal>
#include <poll.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif
#endif

namespace UI::QoL
{
namespace
{
using json = nlohmann::json;

constexpr std::size_t kMaxPipeLineBytes = 64 * 1024;
constexpr std::uint32_t kStopWaitMs = 500;
constexpr std::uint32_t kWatcherPollMs = 50;

void SetError(std::string* errorOut, std::string msg)
{
    if (errorOut)
        *errorOut = std::move(msg);
}

bool HasValidWsScheme(std::string_view url) noexcept
{
    constexpr std::string_view kWs = "ws://";
    constexpr std::string_view kWss = "wss://";
    if (url.size() > kWss.size() && url.substr(0, kWss.size()) == kWss)
        return true;
    if (url.size() > kWs.size() && url.substr(0, kWs.size()) == kWs)
        return true;
    return false;
}

std::string_view TrimTrailingNewline(std::string_view s) noexcept
{
    while (!s.empty() && (s.back() == '\n' || s.back() == '\r'))
        s.remove_suffix(1);
    return s;
}

bool ValidateConfig(const WatchProcessConfig& cfg, std::string* errorOut = nullptr)
{
    if (!HasValidWsScheme(cfg.wsUrl))
    {
        SetError(errorOut, "wsUrl must start with ws:// or wss://");
        return false;
    }
    if (cfg.sessionCookie.empty())
    {
        SetError(errorOut, "sessionCookie must not be empty");
        return false;
    }
    if (cfg.roomId.empty())
    {
        SetError(errorOut, "roomId must not be empty");
        return false;
    }
    if (cfg.mapId < 0)
    {
        SetError(errorOut, "mapId must be >= 0");
        return false;
    }
    if (cfg.parentPid == 0)
    {
        SetError(errorOut, "parentPid must be > 0");
        return false;
    }
    return true;
}

std::uint32_t CurrentPid() noexcept
{
#ifdef _WIN32
    return static_cast<std::uint32_t>(GetCurrentProcessId());
#else
    return static_cast<std::uint32_t>(getpid());
#endif
}

#ifdef _WIN32
std::wstring GetSelfExecutablePathW()
{
    std::wstring buffer(MAX_PATH, L'\0');
    for (;;)
    {
        const DWORD len = GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
        if (len == 0)
            return {};
        if (len < buffer.size())
        {
            buffer.resize(len);
            return buffer;
        }
        if (buffer.size() >= 32768)
            return {};
        buffer.resize(buffer.size() * 2);
    }
}

std::wstring BuildWindowsCommandLine(const std::wstring& exePath, const std::vector<std::string>& args)
{
    std::wstring cmd;
    cmd.reserve(exePath.size() + 32);
    cmd.push_back(L'"');
    cmd.append(exePath);
    cmd.push_back(L'"');
    for (const auto& arg : args)
    {
        cmd.push_back(L' ');
        cmd.append(arg.begin(), arg.end());
    }
    return cmd;
}

bool WriteAllWindows(HANDLE pipe, const std::string& data) noexcept
{
    std::size_t totalWritten = 0;
    while (totalWritten < data.size())
    {
        const std::size_t remaining = data.size() - totalWritten;
        const DWORD chunk = static_cast<DWORD>(
            remaining > static_cast<std::size_t>(std::numeric_limits<DWORD>::max())
                ? std::numeric_limits<DWORD>::max()
                : remaining);
        DWORD written = 0;
        if (!WriteFile(pipe, data.data() + totalWritten, chunk, &written, nullptr) || written == 0)
            return false;
        totalWritten += static_cast<std::size_t>(written);
    }
    return true;
}

bool ReadLineWindows(HANDLE pipe, std::string& outLine)
{
    outLine.clear();
    char ch = '\0';
    while (outLine.size() < kMaxPipeLineBytes)
    {
        DWORD bytesRead = 0;
        if (!ReadFile(pipe, &ch, 1, &bytesRead, nullptr) || bytesRead == 0)
            return !outLine.empty();
        if (ch == '\n')
            return true;
        outLine.push_back(ch);
    }
    return false;
}
#else
std::string GetSelfExecutablePathPosix()
{
#ifdef __APPLE__
    std::uint32_t size = 0;
    _NSGetExecutablePath(nullptr, &size);
    if (size == 0)
        return {};
    std::string buf(size, '\0');
    if (_NSGetExecutablePath(buf.data(), &size) != 0)
        return {};
    const std::size_t nul = buf.find('\0');
    if (nul != std::string::npos)
        buf.resize(nul);
    return buf;
#else
    std::string buf(4096, '\0');
    const ssize_t len = readlink("/proc/self/exe", buf.data(), buf.size());
    if (len <= 0)
        return {};
    buf.resize(static_cast<std::size_t>(len));
    return buf;
#endif
}

bool WriteAllPosix(int fd, const std::string& data) noexcept
{
    std::size_t totalWritten = 0;
    while (totalWritten < data.size())
    {
        const ssize_t written = write(fd, data.data() + totalWritten, data.size() - totalWritten);
        if (written < 0)
        {
            if (errno == EINTR)
                continue;
            return false;
        }
        if (written == 0)
            return false;
        totalWritten += static_cast<std::size_t>(written);
    }
    return true;
}

bool ReadLinePosix(int fd, std::string& outLine)
{
    outLine.clear();
    char ch = '\0';
    while (outLine.size() < kMaxPipeLineBytes)
    {
        const ssize_t n = read(fd, &ch, 1);
        if (n < 0)
        {
            if (errno == EINTR)
                continue;
            return false;
        }
        if (n == 0)
            return !outLine.empty();
        if (ch == '\n')
            return true;
        outLine.push_back(ch);
    }
    return false;
}
#endif

} // namespace

std::vector<std::string> BuildWatchChildArgs()
{
    return {"--watch"};
}

std::vector<std::string> SplitWatchCommandLine(std::string_view cmdLine)
{
    std::vector<std::string> args;
    std::size_t i = 0;
    const std::size_t n = cmdLine.size();
    while (i < n)
    {
        while (i < n && (cmdLine[i] == ' ' || cmdLine[i] == '\t' || cmdLine[i] == '\r' || cmdLine[i] == '\n'))
            ++i;
        if (i >= n)
            break;

        std::string token;
        bool inQuotes = false;
        while (i < n)
        {
            const char c = cmdLine[i++];
            if (c == '\\')
            {
                std::size_t backslashes = 1;
                while (i < n && cmdLine[i] == '\\')
                {
                    ++backslashes;
                    ++i;
                }
                if (i < n && cmdLine[i] == '"')
                {
                    token.append(backslashes / 2, '\\');
                    if ((backslashes & 1u) != 0)
                    {
                        token.push_back('"');
                        ++i;
                    }
                    continue;
                }
                token.append(backslashes, '\\');
                continue;
            }
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }
            if (!inQuotes && (c == ' ' || c == '\t' || c == '\r' || c == '\n'))
                break;
            token.push_back(c);
        }
        if (!token.empty())
            args.push_back(std::move(token));
    }
    return args;
}

bool ShouldEnterWatchMode(const std::vector<std::string>& args) noexcept
{
    for (const auto& arg : args)
    {
        if (arg == "--watch")
            return true;
    }
    return false;
}

WatchModePolicy EvaluateWatchModePolicy(const std::vector<std::string>& args) noexcept
{
    WatchModePolicy policy;
    if (ShouldEnterWatchMode(args))
    {
        policy.isWatchMode = true;
        policy.AllowsGameSocket = false;
        policy.AllowsLogin = false;
        policy.AllowsCharacterScene = false;
    }
    return policy;
}

std::string SerializeWatchPipePayload(const WatchProcessConfig& cfg)
{
    json j = json::object();
    j["wsUrl"] = cfg.wsUrl;
    j["sessionCookie"] = cfg.sessionCookie;
    j["origin"] = cfg.origin;
    j["realm"] = cfg.realm;
    j["roomId"] = cfg.roomId;
    j["mapId"] = cfg.mapId;
    j["parentPid"] = cfg.parentPid;
    std::string out = j.dump();
    out.push_back('\n');
    return out;
}

bool ParseWatchPipePayload(std::string_view line, WatchProcessConfig& out)
{
    const std::string_view trimmed = TrimTrailingNewline(line);
    if (trimmed.empty())
        return false;

    const json j = json::parse(trimmed, nullptr, false);
    if (j.is_discarded() || !j.is_object())
        return false;

    WatchProcessConfig parsed;
    struct CookieWipeGuard
    {
        std::string& s;
        bool active = true;
        ~CookieWipeGuard()
        {
            if (active)
                WipeWatchSecret(s);
        }
    } cookieGuard{parsed.sessionCookie};

    if (!j.contains("wsUrl") || !j["wsUrl"].is_string())
        return false;
    parsed.wsUrl = j["wsUrl"].get<std::string>();

    if (!j.contains("sessionCookie") || !j["sessionCookie"].is_string())
        return false;
    parsed.sessionCookie = j["sessionCookie"].get<std::string>();

    if (j.contains("origin"))
    {
        if (!j["origin"].is_string())
            return false;
        parsed.origin = j["origin"].get<std::string>();
    }

    if (j.contains("realm"))
    {
        if (!j["realm"].is_string())
            return false;
        parsed.realm = j["realm"].get<std::string>();
    }

    if (!j.contains("roomId") || !j["roomId"].is_string())
        return false;
    parsed.roomId = j["roomId"].get<std::string>();

    if (!j.contains("mapId") || !j["mapId"].is_number_integer())
        return false;
    const std::int64_t mapIdVal = j["mapId"].get<std::int64_t>();
    if (mapIdVal < 0 || mapIdVal > static_cast<std::int64_t>(std::numeric_limits<int>::max()))
        return false;
    parsed.mapId = static_cast<int>(mapIdVal);

    if (!j.contains("parentPid") || !j["parentPid"].is_number_integer())
        return false;
    if (j["parentPid"].is_number_unsigned())
    {
        const std::uint64_t pidVal = j["parentPid"].get<std::uint64_t>();
        if (pidVal == 0 || pidVal > static_cast<std::uint64_t>(std::numeric_limits<std::uint32_t>::max()))
            return false;
        parsed.parentPid = static_cast<std::uint32_t>(pidVal);
    }
    else
    {
        const std::int64_t pidVal = j["parentPid"].get<std::int64_t>();
        if (pidVal <= 0 || pidVal > static_cast<std::int64_t>(std::numeric_limits<std::uint32_t>::max()))
            return false;
        parsed.parentPid = static_cast<std::uint32_t>(pidVal);
    }

    if (!ValidateConfig(parsed))
        return false;

    cookieGuard.active = false;
    out = std::move(parsed);
    return true;
}

void WipeWatchSecret(std::string& s) noexcept
{
    if (!s.empty())
    {
        volatile char* p = s.data();
        for (std::size_t i = 0; i < s.size(); ++i)
            p[i] = '\0';
        s.clear();
        s.shrink_to_fit();
    }
}

WatchProcessLauncher::~WatchProcessLauncher()
{
    Stop();
}

bool WatchProcessLauncher::Launch(const WatchProcessConfig& cfg, std::string* errorOut)
{
    // Enforce one watch child at a time.
    Stop();

    WatchProcessConfig launchCfg = cfg;
    if (launchCfg.parentPid == 0)
        launchCfg.parentPid = CurrentPid();

    if (!ValidateConfig(launchCfg, errorOut))
    {
        WipeWatchSecret(launchCfg.sessionCookie);
        return false;
    }

    std::string payload = SerializeWatchPipePayload(launchCfg);
    WipeWatchSecret(launchCfg.sessionCookie);

    const std::vector<std::string> args = BuildWatchChildArgs();

#ifdef _WIN32
    const std::wstring exePath = GetSelfExecutablePathW();
    if (exePath.empty())
    {
        WipeWatchSecret(payload);
        SetError(errorOut, "Failed to resolve executable path");
        return false;
    }

    SECURITY_ATTRIBUTES sa{};
    sa.nLength = sizeof(sa);
    sa.bInheritHandle = TRUE;

    HANDLE readPipe = nullptr;
    HANDLE writePipe = nullptr;
    if (!CreatePipe(&readPipe, &writePipe, &sa, 0))
    {
        WipeWatchSecret(payload);
        SetError(errorOut, "CreatePipe failed");
        return false;
    }

    if (!SetHandleInformation(writePipe, HANDLE_FLAG_INHERIT, 0))
    {
        CloseHandle(readPipe);
        CloseHandle(writePipe);
        WipeWatchSecret(payload);
        SetError(errorOut, "SetHandleInformation failed");
        return false;
    }

    HANDLE job = CreateJobObjectW(nullptr, nullptr);
    if (job)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION jeli{};
        jeli.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &jeli, sizeof(jeli)))
        {
            CloseHandle(job);
            job = nullptr;
        }
    }

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESTDHANDLES;
    si.hStdInput = readPipe;
    si.hStdOutput = GetStdHandle(STD_OUTPUT_HANDLE);
    si.hStdError = GetStdHandle(STD_ERROR_HANDLE);

    PROCESS_INFORMATION pi{};
    std::wstring cmdLine = BuildWindowsCommandLine(exePath, args);
    const BOOL ok = CreateProcessW(
        exePath.c_str(),
        cmdLine.data(),
        nullptr,
        nullptr,
        TRUE,
        CREATE_SUSPENDED,
        nullptr,
        nullptr,
        &si,
        &pi);

    CloseHandle(readPipe);

    if (!ok)
    {
        if (job)
            CloseHandle(job);
        CloseHandle(writePipe);
        WipeWatchSecret(payload);
        SetError(errorOut, "CreateProcessW failed");
        return false;
    }

    if (job && !AssignProcessToJobObject(job, pi.hProcess))
    {
        // Clean up job handle if assignment fails (e.g. non-nested job restriction);
        // the child still monitors parent PID and stdin EOF as its fallback exit guard.
        CloseHandle(job);
        job = nullptr;
    }

    ResumeThread(pi.hThread);
    CloseHandle(pi.hThread);

    const bool wrote = WriteAllWindows(writePipe, payload);
    WipeWatchSecret(payload);

    if (!wrote)
    {
        CloseHandle(writePipe);
        TerminateProcess(pi.hProcess, 1);
        WaitForSingleObject(pi.hProcess, kStopWaitMs);
        CloseHandle(pi.hProcess);
        if (job)
            CloseHandle(job);
        SetError(errorOut, "Failed to write config payload to watch child pipe");
        return false;
    }

    m_ProcessHandle = pi.hProcess;
    m_JobHandle = job;
    m_StdinWriteHandle = writePipe;
    m_ChildPid = static_cast<std::uint32_t>(pi.dwProcessId);
    return true;
#else
    const std::string exePath = GetSelfExecutablePathPosix();
    if (exePath.empty())
    {
        WipeWatchSecret(payload);
        SetError(errorOut, "Failed to resolve executable path");
        return false;
    }

    int pipeFds[2] = {-1, -1};
    if (pipe(pipeFds) != 0)
    {
        WipeWatchSecret(payload);
        SetError(errorOut, "pipe() failed");
        return false;
    }

    const pid_t pid = fork();
    if (pid < 0)
    {
        close(pipeFds[0]);
        close(pipeFds[1]);
        WipeWatchSecret(payload);
        SetError(errorOut, "fork() failed");
        return false;
    }

    if (pid == 0)
    {
        close(pipeFds[1]);
        if (dup2(pipeFds[0], STDIN_FILENO) < 0)
            _exit(127);
        close(pipeFds[0]);

        std::vector<char*> argv;
        argv.reserve(args.size() + 2);
        argv.push_back(const_cast<char*>(exePath.c_str()));
        for (const auto& arg : args)
            argv.push_back(const_cast<char*>(arg.c_str()));
        argv.push_back(nullptr);

        execv(exePath.c_str(), argv.data());
        _exit(127);
    }

    close(pipeFds[0]);

    const bool wrote = WriteAllPosix(pipeFds[1], payload);
    WipeWatchSecret(payload);

    if (!wrote)
    {
        close(pipeFds[1]);
        kill(pid, SIGTERM);
        int status = 0;
        waitpid(pid, &status, 0);
        SetError(errorOut, "Failed to write config payload to watch child pipe");
        return false;
    }

    m_StdinWriteFd = pipeFds[1];
    m_ChildPid = static_cast<std::uint32_t>(pid);
    return true;
#endif
}

void WatchProcessLauncher::Stop()
{
#ifdef _WIN32
    if (m_StdinWriteHandle)
    {
        CloseHandle(static_cast<HANDLE>(m_StdinWriteHandle));
        m_StdinWriteHandle = nullptr;
    }

    if (m_ProcessHandle)
    {
        HANDLE proc = static_cast<HANDLE>(m_ProcessHandle);
        if (WaitForSingleObject(proc, kStopWaitMs) == WAIT_TIMEOUT)
        {
            TerminateProcess(proc, 0);
            WaitForSingleObject(proc, kStopWaitMs);
        }
        CloseHandle(proc);
        m_ProcessHandle = nullptr;
    }

    if (m_JobHandle)
    {
        CloseHandle(static_cast<HANDLE>(m_JobHandle));
        m_JobHandle = nullptr;
    }

    m_ChildPid = 0;
#else
    if (m_StdinWriteFd >= 0)
    {
        close(m_StdinWriteFd);
        m_StdinWriteFd = -1;
    }

    if (m_ChildPid > 0)
    {
        const pid_t pid = static_cast<pid_t>(m_ChildPid);
        int status = 0;
        bool exited = false;
        const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(kStopWaitMs);
        while (std::chrono::steady_clock::now() < deadline)
        {
            const pid_t r = waitpid(pid, &status, WNOHANG);
            if (r == pid || r < 0)
            {
                exited = true;
                break;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
        if (!exited)
        {
            kill(pid, SIGTERM);
            waitpid(pid, &status, 0);
        }
        m_ChildPid = 0;
    }
#endif
}

bool WatchProcessLauncher::IsRunning() const noexcept
{
#ifdef _WIN32
    if (!m_ProcessHandle)
        return false;
    return WaitForSingleObject(static_cast<HANDLE>(m_ProcessHandle), 0) == WAIT_TIMEOUT;
#else
    if (m_ChildPid == 0)
        return false;
    int status = 0;
    return waitpid(static_cast<pid_t>(m_ChildPid), &status, WNOHANG) == 0;
#endif
}

WatchModeChildMonitor::~WatchModeChildMonitor()
{
    Stop();
}

bool WatchModeChildMonitor::ReadInitialConfig(WatchProcessConfig& out)
{
    std::string line;
#ifdef _WIN32
    HANDLE stdinHandle = GetStdHandle(STD_INPUT_HANDLE);
    if (!stdinHandle || stdinHandle == INVALID_HANDLE_VALUE)
        return false;
    if (!ReadLineWindows(stdinHandle, line))
    {
        WipeWatchSecret(line);
        return false;
    }
#else
    if (!ReadLinePosix(STDIN_FILENO, line))
    {
        WipeWatchSecret(line);
        return false;
    }
#endif

    const bool ok = ParseWatchPipePayload(line, out);
    WipeWatchSecret(line);
    return ok;
}

void WatchModeChildMonitor::StartExitWatcher(std::uint32_t parentPid, std::function<void()> onParentGone)
{
    Stop();

    m_StopRequested.store(false, std::memory_order_relaxed);
    m_Fired.store(false, std::memory_order_relaxed);

#ifdef _WIN32
    HANDLE stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    m_StopEventHandle = stopEvent;

    m_WatcherThread = std::thread([this, parentPid, stopEvent, callback = std::move(onParentGone)]() mutable {
        HANDLE parentHandle = parentPid > 0 ? OpenProcess(SYNCHRONIZE, FALSE, parentPid) : nullptr;
        HANDLE stdinHandle = GetStdHandle(STD_INPUT_HANDLE);
        const bool stdinValid = (stdinHandle && stdinHandle != INVALID_HANDLE_VALUE);

        auto fireOnce = [&]() {
            bool expected = false;
            if (m_Fired.compare_exchange_strong(expected, true, std::memory_order_acq_rel) && callback)
                callback();
        };

        while (!m_StopRequested.load(std::memory_order_acquire))
        {
            if (stdinValid)
            {
                DWORD available = 0;
                if (!PeekNamedPipe(stdinHandle, nullptr, 0, nullptr, &available, nullptr))
                {
                    fireOnce();
                    break;
                }
            }

            HANDLE waitHandles[2]{};
            DWORD handleCount = 0;
            if (stopEvent)
                waitHandles[handleCount++] = stopEvent;
            if (parentHandle)
                waitHandles[handleCount++] = parentHandle;

            if (handleCount > 0)
            {
                const DWORD res = WaitForMultipleObjects(handleCount, waitHandles, FALSE, kWatcherPollMs);
                if (stopEvent && res == WAIT_OBJECT_0)
                    break;
                if (parentHandle &&
                    ((stopEvent && res == WAIT_OBJECT_0 + 1) || (!stopEvent && res == WAIT_OBJECT_0)))
                {
                    fireOnce();
                    break;
                }
            }
            else
            {
                std::this_thread::sleep_for(std::chrono::milliseconds(kWatcherPollMs));
            }
        }

        if (parentHandle)
            CloseHandle(parentHandle);
    });
#else
    m_WatcherThread = std::thread([this, parentPid, callback = std::move(onParentGone)]() mutable {
        auto fireOnce = [&]() {
            bool expected = false;
            if (m_Fired.compare_exchange_strong(expected, true, std::memory_order_acq_rel) && callback)
                callback();
        };

        while (!m_StopRequested.load(std::memory_order_acquire))
        {
            if (parentPid > 0)
            {
                if (kill(static_cast<pid_t>(parentPid), 0) != 0 && errno == ESRCH)
                {
                    fireOnce();
                    break;
                }
            }

            struct pollfd pfd{};
            pfd.fd = STDIN_FILENO;
            pfd.events = POLLIN;
            const int pr = poll(&pfd, 1, static_cast<int>(kWatcherPollMs));
            if (pr > 0)
            {
                if (pfd.revents & (POLLHUP | POLLERR | POLLNVAL))
                {
                    fireOnce();
                    break;
                }
                if (pfd.revents & POLLIN)
                {
                    char byte = 0;
                    const ssize_t n = read(STDIN_FILENO, &byte, 1);
                    if (n == 0)
                    {
                        fireOnce();
                        break;
                    }
                }
            }
        }
    });
#endif
}

void WatchModeChildMonitor::Stop()
{
    m_StopRequested.store(true, std::memory_order_release);
#ifdef _WIN32
    if (m_StopEventHandle)
        SetEvent(static_cast<HANDLE>(m_StopEventHandle));
#endif
    if (m_WatcherThread.joinable())
        m_WatcherThread.join();
#ifdef _WIN32
    if (m_StopEventHandle)
    {
        CloseHandle(static_cast<HANDLE>(m_StopEventHandle));
        m_StopEventHandle = nullptr;
    }
#endif
}

} // namespace UI::QoL
