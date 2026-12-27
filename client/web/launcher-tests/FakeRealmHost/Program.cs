using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

var exeName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty).ToLowerInvariant();
if (exeName is "pg_ctl" or "initdb" or "psql")
{
    return await RunFakePostgresToolAsync(exeName, args).ConfigureAwait(false);
}

var season = (Environment.GetEnvironmentVariable("HNMO_SEASON") ?? "s6").Trim().ToLowerInvariant();
// Next to a Shared Host, the Shared Host holds the connect ports; a season's own program has none.
var hostMode = Environment.GetEnvironmentVariable("HNMO_HOST_MODE")?.Trim().ToLowerInvariant();
if (hostMode == "shared")
{
    season = "shared";
}

var adminUrl = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:0";
var shutdownToken = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? string.Empty;
var settingsFile = Environment.GetEnvironmentVariable("HNMO_SETTINGS_FILE") ?? string.Empty;
var stateDir = Environment.GetEnvironmentVariable("FAKE_STATE_DIR") ?? AppContext.BaseDirectory;

Directory.CreateDirectory(stateDir);

string DirectivePath(string key)
{
    var specific = Path.Combine(stateDir, $"{season}.{key}");
    if (File.Exists(specific))
    {
        return specific;
    }

    return Path.Combine(stateDir, $"all.{key}");
}

int ReadIntDirective(string key, int defaultValue)
{
    var path = DirectivePath(key);
    return File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out var v) ? v : defaultValue;
}

bool HasDirective(string key) => File.Exists(DirectivePath(key));

var startingRemaining = -1;
var startingLock = new object();
bool TryConsumeStartingPage()
{
    lock (startingLock)
    {
        if (startingRemaining < 0)
        {
            startingRemaining = ReadIntDirective("save-players-starting-count", 0);
        }

        if (startingRemaining > 0)
        {
            startingRemaining--;
            return true;
        }

        return false;
    }
}

var sequenceLock = new object();
var loadedSequences = new Dictionary<string, Queue<(int StatusCode, int? RetryAfterSeconds)>>(StringComparer.OrdinalIgnoreCase);

(int StatusCode, int? RetryAfterSeconds)? TryDequeueFailure(string key)
{
    lock (sequenceLock)
    {
        if (!loadedSequences.TryGetValue(key, out var queue))
        {
            queue = new Queue<(int, int?)>();
            var path = DirectivePath(key);
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllText(path).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = raw.Split(':', 2, StringSplitOptions.TrimEntries);
                    if (int.TryParse(parts[0], out var code))
                    {
                        int? retryAfter = parts.Length == 2 && int.TryParse(parts[1], out var ra) ? ra : null;
                        queue.Enqueue((code, retryAfter));
                    }
                }
            }

            loadedSequences[key] = queue;
        }

        return queue.Count > 0 ? queue.Dequeue() : null;
    }
}

string FormatStatusLine(int code) => code switch
{
    200 => "HTTP/1.1 200 OK",
    400 => "HTTP/1.1 400 Bad Request",
    403 => "HTTP/1.1 403 Forbidden",
    404 => "HTTP/1.1 404 Not Found",
    429 => "HTTP/1.1 429 Too Many Requests",
    500 => "HTTP/1.1 500 Internal Server Error",
    502 => "HTTP/1.1 502 Bad Gateway",
    503 => "HTTP/1.1 503 Service Unavailable",
    504 => "HTTP/1.1 504 Gateway Timeout",
    _ => $"HTTP/1.1 {code} Status",
};

bool IsAuthorizedShutdownCaller(Dictionary<string, string> headers)
{
    if (headers.ContainsKey("Origin") || headers.ContainsKey("Sec-Fetch-Site"))
    {
        return false;
    }

    var provided = headers.TryGetValue("X-HNMO-Shutdown-Token", out var t) ? t : string.Empty;
    return !string.IsNullOrEmpty(shutdownToken) && string.Equals(provided, shutdownToken, StringComparison.Ordinal);
}

var baseConnectPort = 44406;
var settingsDbPassword = "<missing>";
if (!string.IsNullOrWhiteSpace(settingsFile) && File.Exists(settingsFile))
{
    try
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(settingsFile));
        if (doc.RootElement.TryGetProperty("ConnectServerPort", out var cp) && cp.TryGetInt32(out var port))
        {
            baseConnectPort = port;
        }

        if (doc.RootElement.TryGetProperty("DatabasePassword", out var dpw) && dpw.ValueKind == JsonValueKind.String)
        {
            settingsDbPassword = dpw.GetString() ?? string.Empty;
        }
    }
    catch
    {
    }
}

var offset = season switch
{
    "s9" => 100,
    "arena" => 200,
    "classic" => 300,
    _ => 0,
};
var connectPort = hostMode == "realm" ? 0 : baseConnectPort + offset;
var adminPort = Uri.TryCreate(adminUrl.Split(';')[0], UriKind.Absolute, out var parsedAdmin) ? parsedAdmin.Port : 0;

if (ReadIntDirective("start-delay-ms", 0) is > 0 and var startDelayMs)
{
    await Task.Delay(startDelayMs).ConfigureAwait(false);
}

if (HasDirective("fail-early-exit-once"))
{
    var oncePath = Path.Combine(stateDir, $"{season}.fail-early-exit-once");
    if (File.Exists(oncePath))
    {
        File.Delete(oncePath);
    }

    File.AppendAllLines(Path.Combine(stateDir, $"{season}.events.log"), [$"EARLY_EXIT:{Environment.ProcessId}"]);
    return ReadIntDirective("early-exit-code", 17);
}

if (HasDirective("fail-early-exit"))
{
    File.AppendAllLines(Path.Combine(stateDir, $"{season}.events.log"), [$"EARLY_EXIT:{Environment.ProcessId}"]);
    return ReadIntDirective("early-exit-code", 17);
}

void WriteTextAtomic(string path, string content)
{
    var temp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
    File.WriteAllText(temp, content);
    File.Move(temp, path, overwrite: true);
}

void AppendLinesShared(string path, IEnumerable<string> lines)
{
    for (var attempt = 0; attempt < 20; attempt++)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            foreach (var line in lines)
            {
                writer.WriteLine(line);
            }

            return;
        }
        catch (IOException) when (attempt < 19)
        {
            Thread.Sleep(15);
        }
    }
}

WriteTextAtomic(Path.Combine(stateDir, $"{season}.pid"), Environment.ProcessId.ToString());
AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"),
[
    $"STARTED:{Environment.ProcessId}:{connectPort}:{adminPort}",
    $"PROGRAM_COUNT:{Environment.ProcessId}:{Environment.GetEnvironmentVariable("HNMO_DB_PROGRAM_COUNT") ?? "unset"}",
    $"DB_ENV:{Environment.ProcessId}:{Environment.GetEnvironmentVariable("DB_ADMIN_PW") ?? "<unset>"}:{settingsDbPassword}",
]);

// After the lines above: an open port means "started" to the launcher, and a test reads them right after that.
using var connectListener = new TcpListener(IPAddress.Loopback, connectPort);
connectListener.Start();

TcpListener? adminListener = null;
if (adminPort > 0)
{
    adminListener = new TcpListener(IPAddress.Loopback, adminPort);
    adminListener.Start();
}

using var shutdownCts = new CancellationTokenSource();
var exitCode = 0;

var acceptConnectTask = Task.Run(async () =>
{
    while (!shutdownCts.IsCancellationRequested)
    {
        try
        {
            using var client = await connectListener.AcceptTcpClientAsync(shutdownCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch
        {
        }
    }
});

var acceptAdminTask = adminListener is null ? Task.CompletedTask : Task.Run(async () =>
{
    while (!shutdownCts.IsCancellationRequested)
    {
        TcpClient? client = null;
        try
        {
            client = await adminListener.AcceptTcpClientAsync(shutdownCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch
        {
            continue;
        }

        _ = Task.Run(async () =>
        {
            using var owned = client;
            try
            {
                using var stream = owned.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync().ConfigureAwait(false) ?? string.Empty;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 } line)
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0)
                    {
                        headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                    }
                }

                var requestBody = string.Empty;
                if (headers.TryGetValue("Content-Length", out var clText) && int.TryParse(clText, out var contentLength) && contentLength > 0)
                {
                    var sb = new StringBuilder(contentLength);
                    var buf = new char[Math.Min(contentLength, 4096)];
                    var totalBytes = 0;
                    while (totalBytes < contentLength)
                    {
                        var remaining = contentLength - totalBytes;
                        var read = await reader.ReadAsync(buf, 0, Math.Min(buf.Length, remaining)).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        sb.Append(buf, 0, read);
                        totalBytes += Encoding.UTF8.GetByteCount(buf, 0, read);
                    }

                    requestBody = sb.ToString();
                }

                string statusLine;
                string body;
                int? retryAfterSeconds = null;
                var startingHeader = false;
                var shouldCancelShutdown = false;
                var savedPlayerCount = ReadIntDirective("saved-player-count", 2);
                if (requestLine.StartsWith("POST /api/internal/shutdown", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsAuthorizedShutdownCaller(headers))
                    {
                        if (HasDirective("save-players-starting"))
                        {
                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SHUTDOWN_STARTING:{Environment.ProcessId}"]);
                            statusLine = FormatStatusLine(503);
                            retryAfterSeconds = 5;
                            startingHeader = true;
                            body = "starting";
                        }
                        else if (TryDequeueFailure("shutdown-fail-sequence") is { } injected)
                        {
                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"RETRY_FAIL:shutdown:{injected.StatusCode}"]);
                            statusLine = FormatStatusLine(injected.StatusCode);
                            retryAfterSeconds = injected.RetryAfterSeconds;
                            body = "{\"ok\":false}";
                        }
                        else if (HasDirective("hang-on-shutdown"))
                        {
                            statusLine = "HTTP/1.1 200 OK";
                            body = JsonSerializer.Serialize(new { ok = true, saved = 0 });
                            // Simulate player save hang: do NOT save or exit cleanly.
                        }
                        else
                        {
                            if (ReadIntDirective("save-delay-ms", 0) is > 0 and var delay)
                            {
                                await Task.Delay(delay).ConfigureAwait(false);
                            }

                            if (HasDirective("fail-save-exit"))
                            {
                                AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SAVE_FAILED:{Environment.ProcessId}"]);
                                exitCode = 9;
                                statusLine = "HTTP/1.1 500 Internal Server Error";
                                body = "{\"ok\":false}";
                                shouldCancelShutdown = true;
                            }
                            else
                            {
                                AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"),
                                [
                                    $"SAVED:{Environment.ProcessId}",
                                    $"SAVED_PLAYERS:{Environment.ProcessId}:{savedPlayerCount}",
                                ]);
                                WriteTextAtomic(Path.Combine(stateDir, $"{season}.last-saved-pid"), Environment.ProcessId.ToString());
                                statusLine = "HTTP/1.1 200 OK";
                                body = JsonSerializer.Serialize(new { ok = true, saved = savedPlayerCount });
                                shouldCancelShutdown = true;
                            }
                        }
                    }
                    else
                    {
                        statusLine = "HTTP/1.1 403 Forbidden";
                        body = "{\"ok\":false}";
                    }
                }
                else if (requestLine.StartsWith("POST /api/internal/host-window/message", StringComparison.OrdinalIgnoreCase))
                {
                    AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"NOTICE:{Environment.ProcessId}:{requestBody}"]);
                    statusLine = "HTTP/1.1 200 OK";
                    body = "{\"ok\":true}";
                }
                else if (requestLine.StartsWith("POST /api/internal/save-players", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsAuthorizedShutdownCaller(headers))
                    {
                        var forcedStatus = ReadIntDirective("save-players-status", 0);
                        if (HasDirective("save-players-starting") || TryConsumeStartingPage())
                        {
                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SAVE_PLAYERS_STARTING:{Environment.ProcessId}"]);
                            statusLine = FormatStatusLine(503);
                            retryAfterSeconds = 5;
                            startingHeader = true;
                            body = "starting";
                        }
                        else if (forcedStatus > 0)
                        {
                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SAVE_PLAYERS_STATUS:{Environment.ProcessId}:{forcedStatus}"]);
                            statusLine = FormatStatusLine(forcedStatus);
                            body = "{\"ok\":false}";
                        }
                        else if (TryDequeueFailure("save-players-fail-sequence") is { } injected)
                        {
                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"RETRY_FAIL:save-players:{injected.StatusCode}"]);
                            statusLine = FormatStatusLine(injected.StatusCode);
                            retryAfterSeconds = injected.RetryAfterSeconds;
                            body = "{\"ok\":false}";
                        }
                        else
                        {
                            var savePlayersDelay = ReadIntDirective("save-players-delay-ms", 0);
                            if (savePlayersDelay <= 0)
                            {
                                savePlayersDelay = ReadIntDirective("update-notice-delay-ms", 0);
                            }

                            if (savePlayersDelay > 0)
                            {
                                await Task.Delay(savePlayersDelay).ConfigureAwait(false);
                            }

                            AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SAVE_PLAYERS:{Environment.ProcessId}:{savedPlayerCount}"]);
                            statusLine = "HTTP/1.1 200 OK";
                            body = JsonSerializer.Serialize(new { ok = true, saved = savedPlayerCount });
                        }
                    }
                    else
                    {
                        statusLine = "HTTP/1.1 403 Forbidden";
                        body = "{\"ok\":false}";
                    }
                }
                else if (requestLine.StartsWith("GET /api/internal/health", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsAuthorizedShutdownCaller(headers))
                    {
                        statusLine = "HTTP/1.1 200 OK";
                        body = JsonSerializer.Serialize(new { ok = true, realm = season });
                    }
                    else
                    {
                        statusLine = "HTTP/1.1 403 Forbidden";
                        body = "{\"ok\":false}";
                    }
                }
                else if (requestLine.StartsWith("POST /api/host-setup/update-notice", StringComparison.OrdinalIgnoreCase))
                {
                    var forcedNoticeStatus = ReadIntDirective("update-notice-status", 0);
                    if (forcedNoticeStatus > 0)
                    {
                        AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"UPDATE_NOTICE_STATUS:{Environment.ProcessId}:{forcedNoticeStatus}"]);
                        statusLine = FormatStatusLine(forcedNoticeStatus);
                        body = "{\"ok\":false}";
                    }
                    else if (TryDequeueFailure("update-notice-fail-sequence") is { } injected)
                    {
                        AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"RETRY_FAIL:update-notice:{injected.StatusCode}"]);
                        statusLine = FormatStatusLine(injected.StatusCode);
                        retryAfterSeconds = injected.RetryAfterSeconds;
                        body = "{\"ok\":false}";
                    }
                    else
                    {
                        if (ReadIntDirective("update-notice-delay-ms", 0) is > 0 and var noticeDelay)
                        {
                            await Task.Delay(noticeDelay).ConfigureAwait(false);
                        }

                        AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"SAVE_REQ:{Environment.ProcessId}:{requestBody}"]);
                        statusLine = "HTTP/1.1 200 OK";
                        body = JsonSerializer.Serialize(new { players = savedPlayerCount, saved = savedPlayerCount });
                    }
                }
                else if (requestLine.StartsWith("GET /api/internal/endpoints", StringComparison.OrdinalIgnoreCase))
                {
                    statusLine = "HTTP/1.1 200 OK";
                    body = JsonSerializer.Serialize(new { realm = season, processId = Environment.ProcessId, endpoints = Array.Empty<object>() });
                }
                else
                {
                    statusLine = "HTTP/1.1 404 Not Found";
                    body = "{}";
                }

                var payload = Encoding.UTF8.GetBytes(body);
                var retryAfterHeaderLine = retryAfterSeconds.HasValue ? $"Retry-After: {retryAfterSeconds.Value}\r\n" : string.Empty;
                var startingHeaderLine = startingHeader ? "X-HNMO-Starting: 1\r\n" : string.Empty;
                var headerBytes = Encoding.ASCII.GetBytes($"{statusLine}\r\nContent-Type: application/json\r\n{retryAfterHeaderLine}{startingHeaderLine}Content-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(headerBytes).ConfigureAwait(false);
                await stream.WriteAsync(payload).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                if (shouldCancelShutdown)
                {
                    try
                    {
                        owned.Client.Shutdown(SocketShutdown.Send);
                    }
                    catch
                    {
                    }

                    shutdownCts.Cancel();
                }
            }
            catch
            {
            }
        });
    }
});

try
{
    await Task.Delay(Timeout.Infinite, shutdownCts.Token).ConfigureAwait(false);
}
catch (OperationCanceledException)
{
}

try { connectListener.Stop(); } catch { }
try { adminListener?.Stop(); } catch { }
await Task.WhenAll(acceptConnectTask, acceptAdminTask).ConfigureAwait(false);
AppendLinesShared(Path.Combine(stateDir, $"{season}.events.log"), [$"EXITED:{Environment.ProcessId}:{exitCode}"]);
return exitCode;

static async Task<int> RunFakePostgresToolAsync(string tool, string[] cliArgs)
{
    static string? ArgAfter(string[] a, string flag)
    {
        for (var i = 0; i < a.Length - 1; i++)
        {
            if (a[i] == flag)
            {
                return a[i + 1];
            }
        }

        return null;
    }

    var binDir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory) ?? AppContext.BaseDirectory;
    if (tool == "initdb")
    {
        var dataDir = ArgAfter(cliArgs, "-D") ?? Path.Combine(binDir, "pgdata");
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, "PG_VERSION"), "16");
        return 0;
    }

    if (tool == "psql")
    {
        var joined = string.Join(' ', cliArgs);
        if (joined.Contains("SHOW max_connections", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("100");
        }
        else if (joined.Contains("FROM pg_database", StringComparison.OrdinalIgnoreCase))
        {
            var dataDir = Environment.GetEnvironmentVariable("FAKE_PG_DATA_DIR");
            var createdDbFile = dataDir is null ? null : Path.Combine(dataDir, "databases.txt");
            var dbs = createdDbFile is not null && File.Exists(createdDbFile) ? File.ReadAllLines(createdDbFile) : [];
            var wantsExists = dbs.Any(d => joined.Contains(d, StringComparison.OrdinalIgnoreCase));
            Console.WriteLine(wantsExists ? "1" : "0");
        }
        else if (joined.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase))
        {
            var dataDir = Environment.GetEnvironmentVariable("FAKE_PG_DATA_DIR");
            if (dataDir is not null)
            {
                Directory.CreateDirectory(dataDir);
                File.AppendAllLines(Path.Combine(dataDir, "databases.txt"), [joined]);
            }
        }

        return 0;
    }

    // pg_ctl
    static int ParsePortFromOptions(string[] a)
    {
        var opt = ArgAfter(a, "-o");
        if (string.IsNullOrWhiteSpace(opt))
        {
            return 0;
        }

        var parts = opt.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i] == "-p" && int.TryParse(parts[i + 1], out var p) && p > 0)
            {
                return p;
            }
        }

        return 0;
    }

    static bool CanConnectLoopback(int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(IPAddress.Loopback, port);
            return task.Wait(100) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    static void StopListener(string listenerPidFile)
    {
        try
        {
            if (File.Exists(listenerPidFile) && int.TryParse(File.ReadAllText(listenerPidFile).Trim(), out var lpid) && lpid > 0)
            {
                try
                {
                    using var proc = System.Diagnostics.Process.GetProcessById(lpid);
                    proc.Kill(entireProcessTree: false);
                    proc.WaitForExit(2000);
                }
                catch
                {
                }
            }
        }
        finally
        {
            try { File.Delete(listenerPidFile); } catch { }
        }
    }

    static bool TellCtrl(int ctrlPort, string command)
    {
        try
        {
            using var client = new TcpClient();
            if (!client.ConnectAsync(IPAddress.Loopback, ctrlPort).Wait(TimeSpan.FromSeconds(5)))
            {
                return false;
            }

            var bytes = Encoding.ASCII.GetBytes(command + "\n");
            var stream = client.GetStream();
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
            var buf = new byte[8];
            _ = stream.Read(buf, 0, buf.Length);
            return true;
        }
        catch
        {
            return false;
        }
    }

    var action = cliArgs.Length > 0 ? cliArgs[0].ToLowerInvariant() : string.Empty;
    if (action == "--fake-pg-listen" && cliArgs.Length >= 3 && int.TryParse(cliArgs[1], out var listenPort))
    {
        var marker = cliArgs[2];
        var listener = new TcpListener(IPAddress.Loopback, listenPort);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        try
        {
            while (File.Exists(marker) && DateTime.UtcNow < deadline)
            {
                if (listener.Pending())
                {
                    using var conn = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(25).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            listener.Stop();
        }

        return 0;
    }

    var pgDataDir = ArgAfter(cliArgs, "-D") ?? Path.Combine(binDir, "pgdata");
    Directory.CreateDirectory(pgDataDir);
    var runningMarker = Path.Combine(pgDataDir, "pg.running");
    var pidFile = Path.Combine(pgDataDir, "postmaster.pid");
    var listenerPidFile = Path.Combine(pgDataDir, "pg.listener.pid");
    var ctrlPortFile = Path.Combine(pgDataDir, "pg.ctrl.port");
    if (!File.Exists(ctrlPortFile))
    {
        ctrlPortFile = Path.Combine(binDir, "pg.ctrl.port");
    }

    var configuredCtrlPort = 0;
    var hasCtrlPort = File.Exists(ctrlPortFile) && int.TryParse(File.ReadAllText(ctrlPortFile).Trim(), out configuredCtrlPort) && configuredCtrlPort > 0;
    if (action == "start")
    {
        StopListener(listenerPidFile);
        File.WriteAllText(pidFile, "999999");
        File.WriteAllText(runningMarker, DateTimeOffset.UtcNow.ToString("O"));
        if (hasCtrlPort)
        {
            TellCtrl(configuredCtrlPort, "START");
        }
        else
        {
            var dbPort = ParsePortFromOptions(cliArgs);
            if (dbPort > 0 && !CanConnectLoopback(dbPort) && Environment.ProcessPath is { Length: > 0 } selfPath)
            {
                // On Windows, UseShellExecute = true prevents child processes from inheriting GameLauncher's
                // redirected stdout/stderr pipes (which would otherwise keep RunAsync waiting until exit).
                var psi = OperatingSystem.IsWindows()
                    ? new System.Diagnostics.ProcessStartInfo(selfPath)
                    {
                        UseShellExecute = true,
                        WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    }
                    : new System.Diagnostics.ProcessStartInfo(selfPath)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                psi.ArgumentList.Add("--fake-pg-listen");
                psi.ArgumentList.Add(dbPort.ToString());
                psi.ArgumentList.Add(runningMarker);
                using var child = System.Diagnostics.Process.Start(psi);
                if (child is not null)
                {
                    if (!OperatingSystem.IsWindows())
                    {
                        try { child.StandardInput.Close(); } catch { }
                    }

                    File.WriteAllText(listenerPidFile, child.Id.ToString());
                    var waitDeadline = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < waitDeadline && !CanConnectLoopback(dbPort))
                    {
                        await Task.Delay(25).ConfigureAwait(false);
                    }
                }
            }
        }

        File.AppendAllLines(Path.Combine(pgDataDir, "pg.events.log"), ["PG_STARTED"]);
        return 0;
    }

    if (action == "status")
    {
        if (File.Exists(runningMarker))
        {
            return 0;
        }

        if (hasCtrlPort)
        {
            TellCtrl(configuredCtrlPort, "STOP");
        }
        else
        {
            StopListener(listenerPidFile);
        }

        return 3;
    }

    if (action == "stop")
    {
        if (File.Exists(Path.Combine(pgDataDir, "hang-pg-stop")))
        {
            File.AppendAllLines(Path.Combine(pgDataDir, "pg.events.log"), ["PG_STOP_HANG"]);
            await Task.Delay(30_000).ConfigureAwait(false);
            return 1;
        }

        if (File.Exists(Path.Combine(pgDataDir, "fail-pg-stop")))
        {
            File.AppendAllLines(Path.Combine(pgDataDir, "pg.events.log"), ["PG_STOP_FAIL"]);
            return 1;
        }

        try { File.Delete(runningMarker); } catch { }
        try { File.Delete(pidFile); } catch { }
        if (hasCtrlPort)
        {
            TellCtrl(configuredCtrlPort, "STOP");
        }
        else
        {
            StopListener(listenerPidFile);
        }

        File.AppendAllLines(Path.Combine(pgDataDir, "pg.events.log"), ["PG_STOPPED"]);
        return 0;
    }

    return 0;
}
