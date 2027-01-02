// <copyright file="LiveEventsWatchProcess.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
#pragma once

#include <atomic>
#include <cstdint>
#include <functional>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

namespace UI::QoL
{

struct WatchProcessConfig
{
    std::string wsUrl;
    std::string sessionCookie;
    std::string origin;
    std::string realm;
    std::string roomId;
    int mapId = -1;
    std::uint32_t parentPid = 0;
};

/// Returns the command-line arguments passed to the `--watch` child process.
/// Never includes URLs, cookies, tokens, or room identifiers.
[[nodiscard]] std::vector<std::string> BuildWatchChildArgs();

/// Security policy derived from command-line arguments.
/// When watch mode is active, normal game entry paths are strictly forbidden.
struct WatchModePolicy
{
    bool isWatchMode = false;
    bool AllowsGameSocket = true;
    bool AllowsLogin = true;
    bool AllowsCharacterScene = true;
};

/// Splits a raw command-line string on ASCII whitespace, stripping double quotes
/// from tokens, suitable for passing to ShouldEnterWatchMode / EvaluateWatchModePolicy.
[[nodiscard]] std::vector<std::string> SplitWatchCommandLine(std::string_view cmdLine);

/// Returns true if `--watch` is present as a standalone argument in `args`,
/// regardless of any extra flags such as `--connect`, `--server=...`, or `--login`.
[[nodiscard]] bool ShouldEnterWatchMode(const std::vector<std::string>& args) noexcept;

/// Evaluates WatchModePolicy for the given command-line arguments.
/// When `--watch` is present, AllowsGameSocket, AllowsLogin, and AllowsCharacterScene
/// are all forced to false.
[[nodiscard]] WatchModePolicy EvaluateWatchModePolicy(const std::vector<std::string>& args) noexcept;

/// Serializes WatchProcessConfig as a single newline-terminated JSON object.
[[nodiscard]] std::string SerializeWatchPipePayload(const WatchProcessConfig& cfg);

/// Parses and validates a single JSON line produced by SerializeWatchPipePayload.
/// Requires `ws://` or `wss://` scheme, non-empty sessionCookie and roomId,
/// mapId >= 0, and parentPid > 0.
bool ParseWatchPipePayload(std::string_view line, WatchProcessConfig& out);

/// Overwrites the contents of a sensitive string buffer using volatile writes
/// and clears it so credentials do not linger in memory.
void WipeWatchSecret(std::string& s) noexcept;

/// Launches and manages at most one separate `--watch` child process.
/// Configuration (including the session cookie) is passed exclusively over an
/// anonymous stdin pipe — never on the command line or via temp files.
class WatchProcessLauncher
{
public:
    WatchProcessLauncher() = default;
    ~WatchProcessLauncher();

    WatchProcessLauncher(const WatchProcessLauncher&) = delete;
    WatchProcessLauncher& operator=(const WatchProcessLauncher&) = delete;
    WatchProcessLauncher(WatchProcessLauncher&&) = delete;
    WatchProcessLauncher& operator=(WatchProcessLauncher&&) = delete;

    /// Stops any previously running watch child, spawns `<self> --watch`,
    /// attaches it to a kill-on-close Job Object (Windows), and sends the
    /// serialized config over stdin.
    bool Launch(const WatchProcessConfig& cfg, std::string* errorOut = nullptr);

    /// Closes the liveness pipe, waits briefly for graceful exit, terminates
    /// the child if still running, and releases all OS handles.
    void Stop();

    [[nodiscard]] bool IsRunning() const noexcept;
    [[nodiscard]] std::uint32_t ChildPid() const noexcept { return m_ChildPid; }

private:
    std::uint32_t m_ChildPid = 0;
#ifdef _WIN32
    void* m_ProcessHandle = nullptr;
    void* m_JobHandle = nullptr;
    void* m_StdinWriteHandle = nullptr;
#else
    int m_StdinWriteFd = -1;
#endif
};

/// Child-side helper for `--watch` mode: reads the initial config JSON line
/// from stdin and watches both the parent liveness pipe and parent PID.
class WatchModeChildMonitor
{
public:
    WatchModeChildMonitor() = default;
    ~WatchModeChildMonitor();

    WatchModeChildMonitor(const WatchModeChildMonitor&) = delete;
    WatchModeChildMonitor& operator=(const WatchModeChildMonitor&) = delete;
    WatchModeChildMonitor(WatchModeChildMonitor&&) = delete;
    WatchModeChildMonitor& operator=(WatchModeChildMonitor&&) = delete;

    /// Reads a single newline-terminated config line from stdin, validates it,
    /// and wipes the temporary read buffer immediately after parsing.
    bool ReadInitialConfig(WatchProcessConfig& out);

    /// Starts a background thread that invokes `onParentGone` once if stdin
    /// hits EOF/broken pipe or the parent process exits.
    void StartExitWatcher(std::uint32_t parentPid, std::function<void()> onParentGone);

    /// Stops and joins the exit watcher thread cleanly.
    void Stop();

private:
    std::atomic<bool> m_StopRequested{false};
    std::atomic<bool> m_Fired{false};
    std::thread m_WatcherThread;
#ifdef _WIN32
    void* m_StopEventHandle = nullptr;
#endif
};

} // namespace UI::QoL
