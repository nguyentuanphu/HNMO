// The rescue command for a computer without the HNMO window (Linux, macOS, a server without a screen):
//   start-hnmo.sh --rescue [--yes]
// It does what the rescue buttons of the HNMO window do on Windows: it puts back the game data from before a restore that
// stopped halfway, or the save game from before an update, and starts the realms again. HNMO must be running.
using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>Where a host rescues the game data on this system; used in the messages of the launcher.</summary>
internal static class RescueText
{
    public static string RestoreEn(bool? windows = null) => windows ?? OperatingSystem.IsWindows()
        ? "in the HNMO window (Settings, Backups)"
        : "with ./start-hnmo.sh --rescue";

    public static string RestoreVi(bool? windows = null) => windows ?? OperatingSystem.IsWindows()
        ? "trong cửa sổ HNMO (Cài đặt, Sao lưu)"
        : "bằng lệnh ./start-hnmo.sh --rescue";

    public static string UndoEn(bool? windows = null) => windows ?? OperatingSystem.IsWindows()
        ? "press \"Get my data back\" in the HNMO window"
        : "run ./start-hnmo.sh --rescue";

    public static string UndoVi(bool? windows = null) => windows ?? OperatingSystem.IsWindows()
        ? "bấm \"Lấy lại dữ liệu\" trong cửa sổ HNMO"
        : "chạy lệnh ./start-hnmo.sh --rescue";
}

internal static class RescueCli
{
    public const string Command = "--rescue";

    public static bool IsRescueCommand(string[] args)
        => args.Length > 0 && string.Equals(args[0], Command, StringComparison.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, TimeSpan? pollEvery = null)
    {
        var saveIndex = Array.FindIndex(args, a => string.Equals(a, "--save", StringComparison.OrdinalIgnoreCase));
        var saveDir = Path.GetFullPath(saveIndex >= 0 && saveIndex + 1 < args.Length ? args[saveIndex + 1] : Path.Combine(AppContext.BaseDirectory, "..", "save"));
        var agreed = args.Contains("--yes", StringComparer.OrdinalIgnoreCase);
        var tokenFile = Path.Combine(saveDir, HostSetupSecret.FileName);
        if (!File.Exists(tokenFile))
        {
            await output.WriteLineAsync($"Can't find {tokenFile}. Start HNMO first, then run this command as the same user. / Hãy bật HNMO trước, rồi chạy lại lệnh này bằng đúng người dùng đó.").ConfigureAwait(false);
            return 1;
        }

        // Putting a large database back takes as long as it takes: the command never gives up halfway.
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan, BaseAddress = new Uri($"http://127.0.0.1:{HostAccountCli.ReadWebPort(Path.Combine(saveDir, "hnmo-settings.json"))}") };
        http.DefaultRequestHeaders.TryAddWithoutValidation(HostSetupSecret.HeaderName, (await File.ReadAllTextAsync(tokenFile).ConfigureAwait(false)).Trim());

        try
        {
            using var status = await http.GetAsync("/api/control/status").ConfigureAwait(false);
            if (!status.IsSuccessStatusCode)
            {
                await output.WriteLineAsync($"HNMO refused the request (HTTP {(int)status.StatusCode}). Run this command as the user that starts HNMO. / HNMO từ chối; hãy chạy lệnh bằng người dùng đã bật HNMO.").ConfigureAwait(false);
                return 1;
            }

            using var state = JsonDocument.Parse(await status.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (InterruptedRestore(state.RootElement) is { } snapshot)
            {
                await output.WriteLineAsync($"A restore of {snapshot.Time} stopped halfway. The game data from before it is safe and can be put back now. / Lần khôi phục lúc {snapshot.Time} bị dừng giữa chừng. Dữ liệu game trước đó vẫn còn và có thể lấy lại ngay.").ConfigureAwait(false);
                if (!agreed && !await AgreesAsync(input, output).ConfigureAwait(false))
                {
                    return 2;
                }

                if (!await PostAsync(http, output, "/api/control/restore-snapshots/rollback", new { snapshotId = snapshot.Id }).ConfigureAwait(false))
                {
                    return 1;
                }

                await output.WriteLineAsync("The data from before is back. Starting the realms... / Đã lấy lại dữ liệu. Đang bật lại các realm...").ConfigureAwait(false);
                return await RestartAsync(http, output, pollEvery ?? TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }

            if (UpdateApplier.IsSaveRestorePending(Path.GetFullPath(Path.Combine(saveDir, ".."))) is { } zip)
            {
                await output.WriteLineAsync($"HNMO went back from an update and needs the save game from before it: {zip}. / HNMO đã quay lại phiên bản trước và cần bản lưu trước khi cập nhật: {zip}.").ConfigureAwait(false);
                if (!agreed && !await AgreesAsync(input, output).ConfigureAwait(false))
                {
                    return 2;
                }

                // The restore starts the realms again by itself.
                return await PostAsync(http, output, "/api/control/restore", new { fileName = zip }).ConfigureAwait(false) ? 0 : 1;
            }

            await output.WriteLineAsync("There is nothing to rescue: no restore stopped halfway. If the realms don't start, run ./stop-hnmo.sh and ./start-hnmo.sh; save/logs says why. / Không có gì cần cứu. Nếu realm không chạy, hãy dùng ./stop-hnmo.sh rồi ./start-hnmo.sh; lý do nằm trong save/logs.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            await output.WriteLineAsync($"HNMO isn't answering on {http.BaseAddress}. Start it first (./start-hnmo.sh), then run this command again. / HNMO chưa chạy; hãy bật trước rồi chạy lại lệnh này. ({ex.Message})").ConfigureAwait(false);
            return 1;
        }
    }

    private static (string Id, string Time)? InterruptedRestore(JsonElement state)
    {
        if (!state.TryGetProperty("restoreSnapshots", out var snapshots) || snapshots.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var snapshot in snapshots.EnumerateArray())
        {
            if (snapshot.TryGetProperty("canRollback", out var can) && can.ValueKind == JsonValueKind.True
                && snapshot.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } value)
            {
                return (value, snapshot.TryGetProperty("createdSydney", out var time) && time.GetString() is { Length: > 0 } text ? text : value);
            }
        }

        return null;
    }

    private static async Task<bool> AgreesAsync(TextReader input, TextWriter output)
    {
        await output.WriteAsync("Put it back now? / Lấy lại ngay? [y/N]: ").ConfigureAwait(false);
        var answer = (await input.ReadLineAsync().ConfigureAwait(false))?.Trim();
        if (string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) || string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        await output.WriteLineAsync("Nothing was changed. / Chưa thay đổi gì.").ConfigureAwait(false);
        return false;
    }

    private static async Task<bool> PostAsync(HttpClient http, TextWriter output, string path, object body)
    {
        using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(path, content).ConfigureAwait(false);
        var (ok, message, _, _) = await ReadAsync(response).ConfigureAwait(false);
        if (message.Length > 0)
        {
            await output.WriteLineAsync(message).ConfigureAwait(false);
        }
        else if (!ok)
        {
            await output.WriteLineAsync($"It didn't work (HTTP {(int)response.StatusCode}). Nothing was deleted; save/logs says why. / Không thành công, chưa xóa gì; xem save/logs.").ConfigureAwait(false);
        }

        return ok;
    }

    private static async Task<int> RestartAsync(HttpClient http, TextWriter output, TimeSpan pollEvery)
    {
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("/api/control/restart", content).ConfigureAwait(false);
        var (ok, message, state, operation) = await ReadAsync(response).ConfigureAwait(false);

        // An operation which goes on says "ok": false as well: only its state tells it from a refusal.
        for (var i = 0; operation.Length > 0 && state == "accepted" && i < 900; i++)
        {
            await Task.Delay(pollEvery).ConfigureAwait(false);
            using var poll = await http.GetAsync($"/api/control/operations/{Uri.EscapeDataString(operation)}").ConfigureAwait(false);
            (ok, message, state, _) = await ReadAsync(poll).ConfigureAwait(false);
        }

        if (ok && state is "done" or "")
        {
            await output.WriteLineAsync("HNMO is running again. / HNMO đã chạy lại.").ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync($"The data is back, but the realms didn't start. Run ./stop-hnmo.sh and ./start-hnmo.sh. / Đã lấy lại dữ liệu nhưng realm chưa chạy; hãy dùng ./stop-hnmo.sh rồi ./start-hnmo.sh. {message}".TrimEnd()).ConfigureAwait(false);
        return 1;
    }

    private static async Task<(bool Ok, string Message, string State, string Operation)> ReadAsync(HttpResponseMessage response)
    {
        var ok = response.IsSuccessStatusCode;
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var root = document.RootElement;
            string Text(string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
            var refused = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var flag) && flag.ValueKind == JsonValueKind.False;
            return (ok && !refused, Text("message") is { Length: > 0 } message ? message : Text("error"), Text("state"), Text("operationId"));
        }
        catch (JsonException)
        {
            return (ok, string.Empty, string.Empty, string.Empty);
        }
    }
}
