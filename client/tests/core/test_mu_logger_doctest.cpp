#include <doctest.h>

#include <filesystem>
#include <fstream>
#include <iterator>
#include <cstdio>
#include <cstdlib>

#ifdef _WIN32
#include <io.h>
#else
#include <unistd.h>
#endif

#include "Core/Platform/MacAppBundle.h"
#include "Core/Platform/WinCompat.h"
#include "Core/Platform/SecureCrt.h"
#include "Core/Platform/WinApiShims.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Core/Utilities/Log/SdlLogBridge.h"

#include <SDL3/SDL.h>

std::shared_ptr<spdlog::logger> GetEarlyLogger();
std::string GetEarlyLine();

namespace
{
std::filesystem::path TestDirectory(const char* name)
{
    return std::filesystem::temp_directory_path() /
           (std::string(name) + "_" + std::to_string(GetCurrentProcessId()));
}

std::string ReadFile(const std::filesystem::path& path)
{
    std::ifstream file(path);
    return std::string(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>());
}

class StreamCapture
{
public:
    explicit StreamCapture(FILE* stream = stdout)
        : m_stream(stream),
          m_capture(std::tmpfile())
    {
        REQUIRE(m_capture != nullptr);
        std::fflush(m_stream);
#ifdef _WIN32
        m_streamCopy = _dup(_fileno(m_stream));
        REQUIRE(m_streamCopy != -1);
        REQUIRE(_dup2(_fileno(m_capture), _fileno(m_stream)) == 0);
#else
        m_streamCopy = dup(fileno(m_stream));
        REQUIRE(m_streamCopy != -1);
        REQUIRE(dup2(fileno(m_capture), fileno(m_stream)) != -1);
#endif
    }

    ~StreamCapture()
    {
        std::fflush(m_stream);
#ifdef _WIN32
        _dup2(m_streamCopy, _fileno(m_stream));
        _close(m_streamCopy);
#else
        dup2(m_streamCopy, fileno(m_stream));
        close(m_streamCopy);
#endif
        std::fclose(m_capture);
    }

    std::string Read() const
    {
        std::fflush(m_stream);
        std::fseek(m_capture, 0, SEEK_END);
        const long size = std::ftell(m_capture);
        std::rewind(m_capture);
        std::string output(static_cast<std::size_t>(size), '\0');
        output.resize(std::fread(output.data(), 1, output.size(), m_capture));
        return output;
    }

private:
    FILE* m_stream = nullptr;
    FILE* m_capture = nullptr;
    int m_streamCopy = -1;
};
} // namespace

TEST_CASE("early logger adopts explicit log directory")
{
    const auto directory = TestDirectory("mu_logger_test");
    const auto ignoredDirectory = TestDirectory("mu_logger_test_ignored");
    std::filesystem::remove_all(directory);
    std::filesystem::remove_all(ignoredDirectory);

    const auto early = GetEarlyLogger();
    REQUIRE(early != nullptr);
    mu::log::Init(directory);
    mu::log::Init(ignoredDirectory);
    const auto core = mu::log::Get("core");
    const auto network = mu::log::Get("network");
    CHECK(core != nullptr);
    CHECK(network != nullptr);
    CHECK(core == early);
    CHECK(core != network);
    MU_LOG_ERROR(early, "mu logger early-init self-check");
    early->flush();
    mu::log::Shutdown();

    // The line logged during static init reaches the folder Init names, ahead of later lines, and nothing else.
    const std::string staticInitLine = GetEarlyLine();
    const std::string logContents = ReadFile(directory / "HNMO-error.log");
    const auto earlyAt = logContents.find(staticInitLine);
    CHECK(earlyAt != std::string::npos);
    CHECK(earlyAt < logContents.find("mu logger early-init self-check"));
    CHECK(logContents.find("mu logger early-init self-check") != std::string::npos);
    CHECK(ReadFile(std::filesystem::current_path() / "HNMO-error.log").find(staticInitLine) == std::string::npos);
    CHECK(ReadFile(std::filesystem::current_path() / "MuError.log").find(staticInitLine) == std::string::npos);
    CHECK_FALSE(std::filesystem::exists(directory / "MuError.log"));
    CHECK_FALSE(std::filesystem::exists(ignoredDirectory));
    std::filesystem::remove_all(directory);
}

TEST_CASE("logger shutdown allows explicit reinitialization")
{
    const auto firstDirectory = TestDirectory("mu_logger_reinit_first");
    const auto secondDirectory = TestDirectory("mu_logger_reinit_second");
    std::filesystem::remove_all(firstDirectory);
    std::filesystem::remove_all(secondDirectory);

    mu::log::Init(firstDirectory);
    mu::log::Shutdown();
    mu::log::Init(secondDirectory);
    const auto logger = mu::log::Get("core");
    REQUIRE(logger != nullptr);
    MU_LOG_ERROR(logger, "mu logger reinit self-check");
    logger->flush();
    mu::log::Shutdown();

    const std::string logContents = ReadFile(secondDirectory / "HNMO-error.log");
    CHECK(logContents.find("mu logger reinit self-check") != std::string::npos);
    std::filesystem::remove_all(firstDirectory);
    std::filesystem::remove_all(secondDirectory);
}

TEST_CASE("logger writes to HNMO-error.log without console output")
{
    const auto directory = TestDirectory("mu_logger_file_only");
    std::filesystem::remove_all(directory);

    std::string consoleOutput;
    {
        StreamCapture capture;
        mu::log::Init(directory);
        const auto logger = mu::log::Get("core");
        MU_LOG_ERROR(logger, "file-only logger self-check");
        logger->flush();
        mu::log::Shutdown();
        consoleOutput = capture.Read();
    }

    const std::string logContents = ReadFile(directory / "HNMO-error.log");
    CHECK(logContents.find("file-only logger self-check") != std::string::npos);
    CHECK(consoleOutput.empty());
    std::filesystem::remove_all(directory);
}

TEST_CASE("SDL bridge writes named diagnostics to HNMO-error.log")
{
    const auto directory = TestDirectory("sdl_log_bridge");
    std::filesystem::remove_all(directory);

    mu::log::Init(directory);
    {
        SDL_SetLogPriority(SDL_LOG_CATEGORY_VIDEO, SDL_LOG_PRIORITY_INFO);
        Core::Log::Sdl::ScopedLogOutput logOutput;
        SDL_LogInfo(SDL_LOG_CATEGORY_VIDEO, "SDL log bridge self-check");
        {
            Core::Log::Sdl::ScopedLogOutput nested;
        }
        SDL_LogInfo(SDL_LOG_CATEGORY_VIDEO, "SDL log bridge survives a nested guard");
    }
    mu::log::Shutdown();

    SDL_ResetLogPriorities();
    const std::string logContents = ReadFile(directory / "HNMO-error.log");
    CHECK(logContents.find("[sdl] [info] video: SDL log bridge self-check") != std::string::npos);
    CHECK(logContents.find("[sdl] [info] video: SDL log bridge survives a nested guard") != std::string::npos);
    std::filesystem::remove_all(directory);
}

TEST_CASE("logger keeps the first early lines and counts the rest")
{
    const auto directory = TestDirectory("mu_logger_early_cap");
    std::filesystem::remove_all(directory);
    // Start with no early lines: run alone, this case would also hold the static-init line.
    mu::log::Init(directory / "before");
    mu::log::Shutdown();

    std::string echoed;
    {
        StreamCapture capture(stderr);
        const auto logger = mu::log::Get("core");
        for (int line = 0; line < 1030; ++line)
            MU_LOG_INFO(logger, "early line {:04}", line);
        mu::log::Init(directory);
        mu::log::Shutdown();
        echoed = capture.Read();
    }

    const std::string logContents = ReadFile(directory / "HNMO-error.log");
    REQUIRE(!logContents.empty());
    CHECK(logContents.find("early line 1023") != std::string::npos);
    CHECK(logContents.find("early line 0000") < logContents.find("early line 1023"));
    CHECK(logContents.find("early line 1024") == std::string::npos);
    CHECK(logContents.find("6 log lines from before the log opened were dropped") != std::string::npos);
    CHECK(echoed.find("early line 1029") != std::string::npos);
    std::filesystem::remove_all(directory);
}

TEST_CASE("an unwritable log folder costs the file log, not the process")
{
    const auto directory = TestDirectory("mu_logger_unwritable");
    std::filesystem::remove_all(directory);
    std::filesystem::create_directories(directory);
    // A folder can't be created under a regular file, on any OS.
    const auto blocker = directory / "blocker";
    std::ofstream(blocker) << "not a folder";

    std::string warning;
    {
        StreamCapture capture(stderr);
        CHECK_NOTHROW(mu::log::Init(blocker / "logs"));
        const auto logger = mu::log::Get("core");
        CHECK_NOTHROW(MU_LOG_ERROR(logger, "logged without a log file"));
        logger->flush();
        mu::log::Shutdown();
        warning = capture.Read();
    }

    const bool fellBack = warning.find("using fallback log") != std::string::npos;
    const bool noLogFile = warning.find("No log file") != std::string::npos;
    CHECK((fellBack || noLogFile));
    CHECK(warning.find("logged without a log file") != std::string::npos);
    CHECK_FALSE(std::filesystem::exists(blocker / "logs" / "HNMO-error.log"));
    CHECK_FALSE(std::filesystem::exists(blocker / "logs" / "MuError.log"));
    std::filesystem::remove_all(directory);
}

TEST_CASE("logger falls back to pid-scoped HNMO-error log when primary lock is held")
{
    const auto directory = TestDirectory("mu_logger_lock_fallback");
    std::filesystem::remove_all(directory);
    std::filesystem::create_directories(directory);

#ifdef _WIN32
    const auto lockPath = directory / "HNMO-error.lock";
    HANDLE held = CreateFileW(lockPath.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS,
                              FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
    REQUIRE(held != INVALID_HANDLE_VALUE);

    mu::log::Init(directory);
    const auto logger = mu::log::Get("core");
    REQUIRE(logger != nullptr);
    MU_LOG_ERROR(logger, "multi-client fallback line");
    logger->flush();
    mu::log::Shutdown();

    CloseHandle(held);

    const std::filesystem::path fallbackFile =
        directory / ("HNMO-error." + std::to_string(GetCurrentProcessId()) + ".log");
    REQUIRE(std::filesystem::exists(fallbackFile));
    CHECK(ReadFile(fallbackFile).find("multi-client fallback line") != std::string::npos);
#endif
    std::filesystem::remove_all(directory);
}

TEST_CASE("logger falls back to writable appdata directory when primary directory is unwritable")
{
    const auto base = TestDirectory("mu_logger_appdata_fallback");
    const auto blocker = base / "blocker";
    const auto fallbackDir = base / "fallback_logs";
    std::filesystem::remove_all(base);
    std::filesystem::create_directories(base);
    std::ofstream(blocker) << "not a directory";

    mu::log::Init(blocker / "logs", fallbackDir);
    const auto logger = mu::log::Get("core");
    REQUIRE(logger != nullptr);
    MU_LOG_ERROR(logger, "startup error reaches fallback log");
    logger->flush();
    mu::log::Shutdown();

    CHECK_FALSE(std::filesystem::exists(blocker / "logs" / "HNMO-error.log"));
    CHECK_FALSE(std::filesystem::exists(fallbackDir / "MuError.log"));
    const std::string fallbackLog = ReadFile(fallbackDir / "HNMO-error.log");
    CHECK(fallbackLog.find("startup error reaches fallback log") != std::string::npos);
    CHECK(fallbackLog.find("using fallback log") != std::string::npos);
    const std::filesystem::path defaultFallback = mu::log::DefaultFallbackLogDirectory();
    CHECK_FALSE(defaultFallback.empty());
    CHECK(defaultFallback.filename() == "logs");
    CHECK(defaultFallback.parent_path().filename() == "HNMO");

#ifdef _WIN32
    const wchar_t* prevLocalAppData = _wgetenv(L"LOCALAPPDATA");
    const std::wstring savedLocalAppData = prevLocalAppData != nullptr ? std::wstring(prevLocalAppData) : std::wstring();
    const auto customAppData = base / "custom_localappdata";
    _wputenv_s(L"LOCALAPPDATA", customAppData.c_str());
    const std::filesystem::path resolvedFallback = mu::log::DefaultFallbackLogDirectory();
    _wputenv_s(L"LOCALAPPDATA", savedLocalAppData.c_str());
    CHECK(resolvedFallback == customAppData / "HNMO" / "logs");
#endif
    std::filesystem::remove_all(base);
}

#ifdef __APPLE__
namespace
{
class ScopedHomeEnv
{
public:
    explicit ScopedHomeEnv(const std::filesystem::path& homePath)
    {
        if (const char* current = std::getenv("HOME"); current != nullptr)
        {
            m_hadValue = true;
            m_savedValue = current;
        }
        setenv("HOME", homePath.c_str(), 1);
    }

    ~ScopedHomeEnv()
    {
        if (m_hadValue)
            setenv("HOME", m_savedValue.c_str(), 1);
        else
            unsetenv("HOME");
    }

private:
    bool m_hadValue = false;
    std::string m_savedValue;
};
} // namespace

TEST_CASE("macOS prefers user log and screenshot folders over .app bundle directories [macos][data]")
{
    const auto base = TestDirectory("mu_logger_mac_bundle");
    const auto bundleResources = base / "HNMO.app" / "Contents" / "Resources";
    const auto explicitFallback = base / "user_logs";
    const auto fakeHome = base / "home";
    const auto blockedPicturesHome = base / "home_blocked_pictures";
    const auto normalDir = base / "portable";
    const auto nonAppDir = base / "my.app.bak" / "Contents";
    const auto blocker = base / "blocker";
    std::filesystem::remove_all(base);
    std::filesystem::create_directories(bundleResources);
    std::filesystem::create_directories(fakeHome);
    std::filesystem::create_directories(blockedPicturesHome);
    std::filesystem::create_directories(normalDir);
    std::filesystem::create_directories(nonAppDir);
    std::ofstream(blocker) << "not a directory";
    std::ofstream(blockedPicturesHome / "Pictures") << "not a directory";

    // Explicit fallback wins over .app/Contents/Resources and leaves the bundle untouched.
    mu::log::Init(bundleResources, explicitFallback);
    MU_LOG_ERROR(mu::log::Get("core"), "bundle redirected to explicit user logs");
    mu::log::Get("core")->flush();
    mu::log::Shutdown();
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.log"));
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.lock"));
    CHECK(ReadFile(explicitFallback / "HNMO-error.log").find("bundle redirected to explicit user logs") !=
          std::string::npos);

    // Empty fallback uses DefaultFallbackLogDirectory() ($HOME/Library/Application Support/HNMO/logs).
    {
        ScopedHomeEnv homeGuard(fakeHome);
        mu::log::Init(bundleResources);
        MU_LOG_ERROR(mu::log::Get("core"), "bundle redirected to default user logs");
        mu::log::Get("core")->flush();
        mu::log::Shutdown();
    }
    const auto defaultUserLog = fakeHome / "Library" / "Application Support" / "HNMO" / "logs" / "HNMO-error.log";
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.log"));
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.lock"));
    CHECK(ReadFile(defaultUserLog).find("bundle redirected to default user logs") != std::string::npos);

    // Unwritable fallback must log to stderr instead of falling back inside the .app bundle.
    std::string stderrOutput;
    {
        StreamCapture capture(stderr);
        mu::log::Init(bundleResources, blocker / "logs");
        MU_LOG_ERROR(mu::log::Get("core"), "bundle unwritable fallback stays outside app");
        mu::log::Get("core")->flush();
        mu::log::Shutdown();
        stderrOutput = capture.Read();
    }
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.log"));
    CHECK_FALSE(std::filesystem::exists(bundleResources / "HNMO-error.lock"));
    CHECK(stderrOutput.find("bundle unwritable fallback stays outside app") != std::string::npos);

    // Non-bundle directory on macOS still writes to logDirectory first.
    mu::log::Init(normalDir, explicitFallback);
    MU_LOG_ERROR(mu::log::Get("core"), "non-bundle uses primary dir");
    mu::log::Get("core")->flush();
    mu::log::Shutdown();
    CHECK(ReadFile(normalDir / "HNMO-error.log").find("non-bundle uses primary dir") != std::string::npos);

    // Screenshots inside a .app bundle go to $HOME/Pictures/HNMO with a user-readable ~/Pictures/HNMO/... message.
    const auto shotInBundle =
        mu::platform::ResolveMacScreenshotLocation("Screen(12_27-11_55)-0000.jpg", bundleResources, {}, fakeHome);
    CHECK(shotInBundle.filePath == fakeHome / "Pictures" / "HNMO" / "Screen(12_27-11_55)-0000.jpg");
    CHECK(shotInBundle.displayText == "~/Pictures/HNMO/Screen(12_27-11_55)-0000.jpg");
    CHECK(std::filesystem::is_directory(fakeHome / "Pictures" / "HNMO"));

    // If Pictures cannot be created, fall back to Application Support/HNMO/screenshots (still outside .app).
    const auto shotFallback = mu::platform::ResolveMacScreenshotLocation(
        "Screen(12_27-11_55)-0001.jpg", bundleResources, {}, blockedPicturesHome);
    CHECK(shotFallback.filePath ==
          blockedPicturesHome / "Library" / "Application Support" / "HNMO" / "screenshots" /
              "Screen(12_27-11_55)-0001.jpg");
    CHECK(shotFallback.displayText == "~/Library/Application Support/HNMO/screenshots/Screen(12_27-11_55)-0001.jpg");

    // Non-bundle folders keep the relative screenshot filename unchanged.
    const auto shotPortable =
        mu::platform::ResolveMacScreenshotLocation("Screen(12_27-11_55)-0002.jpg", normalDir, {}, fakeHome);
    CHECK(shotPortable.filePath == "Screen(12_27-11_55)-0002.jpg");
    CHECK(shotPortable.displayText == "Screen(12_27-11_55)-0002.jpg");
    const auto shotNotApp =
        mu::platform::ResolveMacScreenshotLocation("Screen(12_27-11_55)-0003.jpg", nonAppDir, {}, fakeHome);
    CHECK(shotNotApp.filePath == "Screen(12_27-11_55)-0003.jpg");

    std::filesystem::remove_all(base);
}
#endif
