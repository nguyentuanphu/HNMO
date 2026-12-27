// <copyright file="FakeHnmo.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using NUnit.Framework;

/// <summary>An HNMO folder and what its launcher answers, without HNMO.</summary>
internal sealed class FakeHnmo : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly int _port = FreePort();
    private Process? _program;

    public FakeHnmo(string language = "en")
    {
        Directory.CreateDirectory(Path.Combine(this.Root, "save"));
        File.WriteAllText(Path.Combine(this.Root, "save", "hnmo-settings.json"), $$"""{"WebPort": {{this._port}}, "AdminPort": {{this._port}} }""");
        File.WriteAllText(Path.Combine(this.Root, "save", "tray-settings.json"), $$"""{"Language": "{{language}}" }""");
        this.Listen();
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("hnmo-window-test-").FullName;

    public JsonObject Summary { get; } = JsonNode.Parse(
        """
        {
          "gameName": "HNMO test server", "version": "1.0.9", "webGame": true, "desktopReady": true, "database": true, "hostAccountReady": true,
          "showTailscaleToPlayers": false,
          "phonePlay": [
            { "kind": "home", "url": "http://10.0.0.5:8080/", "qrPng": "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==" },
            { "kind": "tailscale", "url": "http://100.64.0.9:8080/", "qrPng": "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==" }
          ],
          "maintenanceMode": false, "weekendBoost": true, "ramUsedMb": 3120, "disk": { "freeDriveBytes": 91268055040, "isLowDisk": false },
          "addresses": { "lanUrl": "http://lan.example:8080", "internetUrl": "http://play.example:8080", "tailscaleUrl": "http://tail.example:8080" },
          "snapshots": [
            { "realm": "s6", "onlineCount": 2, "uptimeSeconds": 93600, "serverTime": "2026-12-23 14:00", "timeZone": "Australia/Sydney", "players": [ { "name": "Hero", "season": "s6", "map": "Lorencia" }, { "name": "Muse", "season": "s6", "map": "Noria" } ] },
            { "realm": "s9", "onlineCount": 1, "players": [ { "name": "Rage", "season": "s9", "map": "Devias" } ] },
            { "realm": "arena", "onlineCount": 0 },
            { "realm": "classic", "onlineCount": 0 }
          ],
          "realmStatuses": [
            { "season": "s6", "name": "Season 6.3", "state": "ready", "onlineCount": 2 },
            { "season": "s9", "name": "Season 9", "state": "ready", "onlineCount": 1 },
            { "season": "arena", "name": "Arena", "state": "starting", "onlineCount": 0, "elapsedSeconds": 42 },
            { "season": "classic", "name": "Classic 0.97d", "state": "stopped", "onlineCount": 0 }
          ],
          "realmSwitches": [
            { "season": "s6", "enabled": true, "canToggle": false, "reasonEn": "Arena needs this season.", "reasonVi": "Arena cần season này." },
            { "season": "s9", "enabled": true, "canToggle": true },
            { "season": "arena", "enabled": true, "canToggle": true },
            { "season": "classic", "enabled": false, "canToggle": true }
          ],
          "backups": [
            { "fileName": "hnmo-backup-20261223-040012.zip", "sizeBytes": 48234496, "createdSydney": "2026-12-23 04:00:12", "hasDatabaseDump": true },
            { "fileName": "hnmo-backup-20261222-040009.zip", "sizeBytes": 47185920, "createdSydney": "2026-12-22 04:00:09", "hasDatabaseDump": false }
          ],
          "recentEvents": [ { "time": "13:40", "message": "Season 9 started" }, { "time": "13:39", "message": "HNMO started" } ]
        }
        """)!.AsObject();

    /// <summary>Gets what is answered to a path; a POST gets {"ok":true} when nothing is set.</summary>
    public ConcurrentDictionary<string, (int Status, string Body)> Answers { get; } = [];

    public ConcurrentQueue<(string Path, string Body)> Posts { get; } = [];

    /// <summary>Puts a program in the place of HNMO's and a start script which starts it, so that the window sees it run.</summary>
    /// <param name="startScript">What start-hnmo.sh does.</param>
    /// <returns>The program's process.</returns>
    public Process RunProgram(string startScript = "exit 0")
    {
        var program = Path.Combine(Directory.CreateDirectory(Path.Combine(this.Root, "web")).FullName, "HNMO");
        File.Copy(new FileInfo("/bin/sh").ResolveLinkTarget(true)?.FullName ?? "/bin/sh", program);
        File.WriteAllText(Path.Combine(this.Root, "start-hnmo.sh"), $"echo started >> started.txt\n{startScript}\n");
        return this._program = RunWaiting(program);
    }

    /// <summary>
    /// Runs a copy of the shell which waits until it's killed. A copy of "sleep" isn't enough: on newer Linux systems it's one
    /// program for many commands, which goes by its own name and ends at once under another one.
    /// </summary>
    /// <param name="program">The copy.</param>
    /// <returns>The running process.</returns>
    public static Process RunWaiting(string program)
    {
        var process = Process.Start(new ProcessStartInfo(program, ["-c", "read line"]) { RedirectStandardInput = true })!;
        Assert.That(process.WaitForExit(200), Is.False, "the stand-in for HNMO runs");
        return process;
    }

    public int Starts => File.Exists(Path.Combine(this.Root, "started.txt")) ? File.ReadAllLines(Path.Combine(this.Root, "started.txt")).Length : 0;

    public void GoAway() => this._listener.Stop();

    public void Listen()
    {
        this._listener.Prefixes.Clear();
        this._listener.Prefixes.Add($"http://127.0.0.1:{this._port}/");
        this._listener.Start();
        _ = this.AnswerAsync();
    }

    public void Dispose()
    {
        this._listener.Close();
        if (this._program is { HasExited: false } program)
        {
            program.Kill();
            program.WaitForExit();
        }

        Directory.Delete(this.Root, true);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private async Task AnswerAsync()
    {
        try
        {
            while (this._listener.IsListening)
            {
                var context = await this._listener.GetContextAsync().ConfigureAwait(false);
                var path = context.Request.Url!.AbsolutePath;
                if (context.Request.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(context.Request.InputStream);
                    var postBody = await reader.ReadToEndAsync().ConfigureAwait(false);
                    this.Posts.Enqueue((path, postBody));
                    if (path == "/api/control/host-window/theme" && !this.Answers.ContainsKey(path))
                    {
                        var posted = JsonNode.Parse(postBody)?["theme"]?.GetValue<string>();
                        var key = HNMO.Tray.HostWindowTheme.NormalizePresetKey(posted);
                        var preset = HNMO.Tray.HostWindowTheme.Presets.First(p => string.Equals(p.Key, key, StringComparison.Ordinal));
                        this.Summary["windowTheme"] = preset.Key;
                        if (this.Summary["hasCustomBrand"]?.GetValue<bool>() != true)
                        {
                            this.Summary["accentColor"] = preset.AccentHex ?? string.Empty;
                            this.Summary["backgroundColor"] = preset.BackgroundHex ?? string.Empty;
                            this.Summary["panelColor"] = preset.PanelHex ?? string.Empty;
                            this.Summary["textColor"] = preset.TextHex ?? string.Empty;
                        }
                    }
                }

                var (status, body) = this.Answers.TryGetValue(path, out var set) ? set
                    : path == "/api/control/host-window/summary" ? (200, this.Summary.ToJsonString())
                    : context.Request.HttpMethod == "POST" || path == "/health" ? (200, """{"ok":true}""")
                    : (404, "{}");
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body)).ConfigureAwait(false);
                context.Response.Close();
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Went away.
        }
    }
}
