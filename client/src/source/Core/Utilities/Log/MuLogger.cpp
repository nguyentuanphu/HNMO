#include "stdafx.h"

#include "MuLogger.h"

#include "App/StartupCrashGuard.h"

#include <array>
#include <cstdio>
#include <cstdlib>
#include <mutex>
#include <string_view>
#include <system_error>
#include <unordered_map>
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
#include <fcntl.h>
#include <sys/file.h>
#include <unistd.h>
#ifdef __APPLE__
#include "Core/Platform/MacAppBundle.h"
#endif
#endif

#include <spdlog/details/log_msg_buffer.h>
#include <spdlog/sinks/base_sink.h>
#include <spdlog/sinks/dist_sink.h>
#include <spdlog/sinks/rotating_file_sink.h>
#include <spdlog/sinks/stdout_sinks.h>

namespace mu::log
{
namespace
{
constexpr std::array<const char*, 11> kLoggerNames = {"core",  "network",  "render", "data",     "gameplay", "ui",
                                                      "audio", "platform", "dotnet", "gameshop", "scenes"};

// What is logged before Init names the log folder: kept for Init to write into the log, and echoed to stderr in
// case the process ends first. The first lines show what went wrong first, so later ones are only counted.
class EarlySink final : public spdlog::sinks::base_sink<std::mutex>
{
public:
    static constexpr std::size_t Capacity = 1024;

    // Sends every later line to target, after the kept ones when replay is set; returns how many were dropped.
    // Under the sink's lock, so a line another thread logs meanwhile still comes after the kept ones.
    std::size_t ForwardTo(spdlog::sink_ptr target, bool replay)
    {
        std::lock_guard lock(mutex_);
        if (replay)
        {
            try
            {
                for (const auto& line : m_lines)
                    target->log(line);
                target->flush();
            }
            catch (const spdlog::spdlog_ex&)
            {
                // A failed write loses the early lines, not the process.
            }
        }
        m_lines.clear();
        m_target = std::move(target);
        return m_dropped;
    }

protected:
    void sink_it_(const spdlog::details::log_msg& msg) override
    {
        if (m_target)
        {
            try
            {
                m_target->log(msg);
            }
            catch (const spdlog::spdlog_ex&)
            {
            }
            return;
        }
        if (m_lines.size() < Capacity)
            m_lines.emplace_back(msg);
        else
            ++m_dropped;

        spdlog::memory_buf_t formatted;
        formatter_->format(msg, formatted);
        // Text-mode stderr writes the platform's line end for '\n' itself.
        std::string_view text(formatted.data(), formatted.size());
        while (!text.empty() && (text.back() == '\n' || text.back() == '\r'))
            text.remove_suffix(1);
        std::fwrite(text.data(), 1, text.size(), stderr);
        std::fputc('\n', stderr);
    }

    void flush_() override
    {
        if (m_target)
        {
            try
            {
                m_target->flush();
            }
            catch (const spdlog::spdlog_ex&)
            {
            }
        }
        else
            std::fflush(stderr);
    }

private:
    std::vector<spdlog::details::log_msg_buffer> m_lines;
    std::size_t m_dropped = 0;
    spdlog::sink_ptr m_target;
};

struct ScopedLogLock
{
#ifdef _WIN32
    HANDLE handle = INVALID_HANDLE_VALUE;
#else
    int fd = -1;
#endif

    ScopedLogLock() = default;
    ~ScopedLogLock() { Release(); }
    ScopedLogLock(const ScopedLogLock&) = delete;
    ScopedLogLock& operator=(const ScopedLogLock&) = delete;
    ScopedLogLock(ScopedLogLock&& other) noexcept
    {
        *this = std::move(other);
    }
    ScopedLogLock& operator=(ScopedLogLock&& other) noexcept
    {
        if (this != &other)
        {
            Release();
#ifdef _WIN32
            handle = other.handle;
            other.handle = INVALID_HANDLE_VALUE;
#else
            fd = other.fd;
            other.fd = -1;
#endif
        }
        return *this;
    }

    void Release()
    {
#ifdef _WIN32
        if (handle != INVALID_HANDLE_VALUE)
        {
            CloseHandle(handle);
            handle = INVALID_HANDLE_VALUE;
        }
#else
        if (fd != -1)
        {
            ::close(fd);
            fd = -1;
        }
#endif
    }
};

enum class LockAttempt
{
    Acquired,
    Contended,
    Error,
};

LockAttempt TryAcquireLogLock(const std::filesystem::path& lockPath, ScopedLogLock& outLock)
{
    outLock.Release();
#ifdef _WIN32
    const HANDLE handle =
        CreateFileW(lockPath.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS,
                    FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
    if (handle != INVALID_HANDLE_VALUE)
    {
        outLock.handle = handle;
        return LockAttempt::Acquired;
    }
    return GetLastError() == ERROR_SHARING_VIOLATION ? LockAttempt::Contended : LockAttempt::Error;
#else
    const int fd = ::open(lockPath.c_str(), O_CREAT | O_RDWR, 0644);
    if (fd < 0)
        return LockAttempt::Error;
    if (::flock(fd, LOCK_EX | LOCK_NB) == 0)
    {
        outLock.fd = fd;
        return LockAttempt::Acquired;
    }
    const int err = errno;
    ::close(fd);
    return (err == EWOULDBLOCK || err == EAGAIN) ? LockAttempt::Contended : LockAttempt::Error;
#endif
}

unsigned long CurrentProcessId()
{
#ifdef _WIN32
    return static_cast<unsigned long>(GetCurrentProcessId());
#else
    return static_cast<unsigned long>(::getpid());
#endif
}

struct LoggerState
{
    std::mutex mutex;
    std::unordered_map<std::string, std::shared_ptr<spdlog::logger>> loggers;
    std::shared_ptr<EarlySink> early = std::make_shared<EarlySink>();
    std::shared_ptr<spdlog::sinks::dist_sink_mt> sink =
        std::make_shared<spdlog::sinks::dist_sink_mt>(std::vector<spdlog::sink_ptr>{early});
    ScopedLogLock fileLock;
    bool explicitlyInitialized = false;
};

// Never destroyed: other statics log from their destructors, whatever order they were built in.
LoggerState& State()
{
    static auto* const state = new LoggerState();
    return *state;
}

std::shared_ptr<spdlog::logger> CreateLogger(LoggerState& state, const std::string& name)
{
    auto logger = std::make_shared<spdlog::logger>(name, state.sink);
    logger->set_level(spdlog::level::info);
    logger->flush_on(spdlog::level::err);
    spdlog::register_logger(logger);
    state.loggers.emplace(name, logger);
    return logger;
}

bool TryOpenLogSinkInDirectory(
    const std::filesystem::path& directory,
    ScopedLogLock& outLock,
    spdlog::sink_ptr& outSink,
    std::filesystem::path& outFile,
    std::string& outError)
{
    outLock.Release();
    outError.clear();
    if (directory.empty())
    {
        outError = "empty log directory";
        return false;
    }

    std::error_code dirError;
    std::filesystem::create_directories(directory, dirError);

    ScopedLogLock candidateLock;
    std::filesystem::path candidateFile = directory / "HNMO-error.log";
    if (TryAcquireLogLock(directory / "HNMO-error.lock", candidateLock) == LockAttempt::Contended)
    {
        const std::string pidSuffix = std::to_string(CurrentProcessId());
        candidateFile = directory / ("HNMO-error." + pidSuffix + ".log");
        TryAcquireLogLock(directory / ("HNMO-error." + pidSuffix + ".lock"), candidateLock);
    }

    std::string candidatePathStr;
#ifdef _WIN32
    try
    {
        candidatePathStr = candidateFile.string();
    }
    catch (const std::exception&)
    {
        // Non-ACP directory names (e.g. accented Vietnamese user folders) throw in .string();
        // try the NTFS 8.3 short directory name before falling back to UTF-8.
        std::array<wchar_t, 4096> shortDir{};
        const DWORD shortLen = GetShortPathNameW(directory.c_str(), shortDir.data(),
                                                 static_cast<DWORD>(shortDir.size()));
        if (shortLen > 0 && shortLen < shortDir.size())
        {
            const std::filesystem::path shortFile =
                std::filesystem::path(std::wstring_view(shortDir.data(), shortLen)) / candidateFile.filename();
            try
            {
                candidatePathStr = shortFile.string();
            }
            catch (const std::exception&)
            {
                candidatePathStr = App::SafePathToUtf8(candidateFile);
            }
        }
        else
        {
            candidatePathStr = App::SafePathToUtf8(candidateFile);
        }
    }
#else
    candidatePathStr = App::SafePathToUtf8(candidateFile);
#endif

    try
    {
        outSink = std::make_shared<spdlog::sinks::rotating_file_sink_mt>(candidatePathStr, 5 * 1024 * 1024, 3);
        outFile = std::move(candidateFile);
        outLock = std::move(candidateLock);
        return true;
    }
    catch (const std::exception& exception)
    {
        outFile = std::move(candidateFile);
        outError = exception.what() ? exception.what() : "failed to open log sink";
        outSink.reset();
        return false;
    }
    catch (...)
    {
        outFile = std::move(candidateFile);
        outError = "unknown exception opening log sink";
        outSink.reset();
        return false;
    }
}

} // namespace

std::filesystem::path DefaultFallbackLogDirectory()
{
#ifdef _WIN32
    if (const wchar_t* localAppData = _wgetenv(L"LOCALAPPDATA"); localAppData != nullptr && localAppData[0] != L'\0')
    {
        return std::filesystem::path(localAppData) / "HNMO" / "logs";
    }
#elif defined(__APPLE__)
    if (const char* home = std::getenv("HOME"); home != nullptr && home[0] != '\0')
    {
        return std::filesystem::path(home) / "Library" / "Application Support" / "HNMO" / "logs";
    }
#else
    if (const char* xdgState = std::getenv("XDG_STATE_HOME"); xdgState != nullptr && xdgState[0] != '\0')
    {
        return std::filesystem::path(xdgState) / "HNMO" / "logs";
    }
    if (const char* home = std::getenv("HOME"); home != nullptr && home[0] != '\0')
    {
        return std::filesystem::path(home) / ".local" / "state" / "HNMO" / "logs";
    }
#endif
    std::error_code tempError;
    const std::filesystem::path tempDir = std::filesystem::temp_directory_path(tempError);
    return tempError ? std::filesystem::path{} : (tempDir / "HNMO" / "logs");
}

void Init(const std::filesystem::path& logDirectory, const std::filesystem::path& fallbackDirectory)
{
    LoggerState& state = State();
    std::lock_guard lock(state.mutex);
    if (state.explicitlyInitialized)
        return;

    std::error_code cwdError;
    const std::filesystem::path requestedDir =
        logDirectory.empty() ? std::filesystem::current_path(cwdError) : logDirectory;
#ifdef __APPLE__
    const bool insideMacAppBundle =
        mu::platform::IsPathInsideMacAppBundle(requestedDir) ||
        (logDirectory.empty() && mu::platform::IsPathInsideMacAppBundle(mu::platform::CurrentExecutablePathMac()));
#else
    constexpr bool insideMacAppBundle = false;
#endif

    std::filesystem::path directory = requestedDir;
    std::filesystem::path secondaryFallback = fallbackDirectory;
#ifdef __APPLE__
    if (insideMacAppBundle)
    {
        // Never write HNMO-error.log/.lock inside a macOS .app bundle: that invalidates its code signature.
        directory = (!fallbackDirectory.empty() && !mu::platform::IsPathInsideMacAppBundle(fallbackDirectory))
                        ? fallbackDirectory
                        : DefaultFallbackLogDirectory();
        secondaryFallback.clear();
        cwdError.clear();
    }
#endif

    ScopedLogLock primaryLock;
    std::filesystem::path file;
    std::string fileError;
    spdlog::sink_ptr sink;

    if (directory.empty())
    {
        fileError = cwdError
                        ? cwdError.message()
                        : (insideMacAppBundle ? "user log directory unavailable" : "working directory unavailable");
    }
    else
    {
        TryOpenLogSinkInDirectory(directory, primaryLock, sink, file, fileError);
    }

    std::string primaryWarning;
    if (!fileError.empty() && !secondaryFallback.empty() && secondaryFallback != directory)
    {
        const std::string primaryTarget = file.empty() ? directory.string() : file.string();
        const std::string primaryReason = fileError;
        ScopedLogLock fallbackLock;
        spdlog::sink_ptr fallbackSink;
        std::filesystem::path fallbackFile;
        std::string fallbackError;
        if (TryOpenLogSinkInDirectory(secondaryFallback, fallbackLock, fallbackSink, fallbackFile, fallbackError))
        {
            primaryLock = std::move(fallbackLock);
            sink = std::move(fallbackSink);
            file = std::move(fallbackFile);
            fileError.clear();
            primaryWarning = "Log folder '" + primaryTarget + "' is unavailable (" + primaryReason +
                             "); using fallback log '" + file.string() + "'";
        }
        else
        {
            fileError =
                primaryReason + "; fallback '" + secondaryFallback.string() + "' failed (" + fallbackError + ")";
        }
    }

    if (!sink)
    {
        sink = std::make_shared<spdlog::sinks::stderr_sink_mt>();
    }
    state.fileLock = std::move(primaryLock);
    // Without a file the early lines are on stderr already.
    const std::size_t dropped = state.early->ForwardTo(sink, fileError.empty());
    state.sink->set_sinks({sink});

    for (const char* name : kLoggerNames)
    {
        if (!state.loggers.contains(name))
            CreateLogger(state, name);
    }
    const auto& core = state.loggers.at("core");
    if (dropped > 0)
        core->warn("{} log lines from before the log opened were dropped", dropped);
    if (!primaryWarning.empty())
        core->warn("{}", primaryWarning);
    if (!fileError.empty())
        core->warn("No log file: {} could not be opened ({}); logging to stderr",
                   file.empty() ? directory.string() : file.string(), fileError);
    state.early = std::make_shared<EarlySink>();

    state.explicitlyInitialized = true;
}

void Shutdown()
{
    LoggerState& state = State();
    std::lock_guard lock(state.mutex);
    for (auto& entry : state.loggers)
    {
        try
        {
            entry.second->flush();
        }
        catch (const spdlog::spdlog_ex&)
        {
        }
    }
    state.loggers.clear();
    state.sink->set_sinks({state.early});
    spdlog::shutdown();
    state.fileLock.Release();
    state.explicitlyInitialized = false;
}

std::shared_ptr<spdlog::logger> Get(const std::string& name)
{
    LoggerState& state = State();
    std::lock_guard lock(state.mutex);
    const auto found = state.loggers.find(name);
    return found != state.loggers.end() ? found->second : CreateLogger(state, name);
}
} // namespace mu::log
