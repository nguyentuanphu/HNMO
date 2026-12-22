// <copyright file="WorldDataMoveBackCli.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// The command for a host who wants to go back to an HNMO older than 1.0.9, run through the start script:
/// <c>start-hnmo.sh --move-world-data-back</c>. It asks the running HNMO of this computer to bring the world data of
/// Season 6.3 back into the shared database, which the older version reads.
/// </summary>
internal static class WorldDataMoveBackCli
{
    /// <summary>The argument.</summary>
    internal const string Argument = "--move-world-data-back";

    /// <summary>The argument which stands for the host's "yes", for a start without a keyboard.</summary>
    internal const string YesArgument = "--yes";

    /// <summary>What the host has to know before the data goes back.</summary>
    private static readonly string[] WhatHappens =
    [
        "This puts the Season 6.3 data back where an HNMO older than 1.0.9 looks for it:",
        "- Everything played since the move comes along.",
        "- The settings of the shared admin panel come along too: the older version uses them as they are now, not as they were before the move.",
        "- All games stop for it and open again afterwards.",
        "Việc này đưa dữ liệu Season 6.3 về lại chỗ mà HNMO cũ hơn 1.0.9 sẽ đọc:",
        "- Mọi thứ đã chơi từ lúc chuyển đều được giữ.",
        "- Cài đặt trong trang quản trị chung cũng được đưa về: bản cũ sẽ dùng cài đặt như hiện tại, không phải như trước lúc chuyển.",
        "- Tất cả game tạm đóng, xong sẽ mở lại.",
        "Type yes to go on, anything else to stop. / Gõ yes để tiếp tục, gõ gì khác để dừng.",
    ];

    /// <summary>Gets or sets the time between two questions (tests).</summary>
    internal static TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Tells whether this start is the command.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns><c>true</c>, if so.</returns>
    internal static bool IsCommand(string[] args) => args.Length > 0 && string.Equals(args[0], Argument, StringComparison.OrdinalIgnoreCase);

    /// <summary>Runs the command.</summary>
    /// <param name="args">The arguments; <c>--save</c> names another save folder, <c>--yes</c> goes on without asking.</param>
    /// <param name="input">Gives the host's answer.</param>
    /// <param name="output">Receives the texts.</param>
    /// <returns>The exit code: 0 when the data is in the shared database.</returns>
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output)
    {
        var save = Array.IndexOf(args, "--save") is >= 0 and var index && index + 1 < args.Length ? args[index + 1] : Path.Combine(AppContext.BaseDirectory, "..", "save");
        var tokenFile = Path.Combine(Path.GetFullPath(save), HostSetupSecret.FileName);
        if (!File.Exists(tokenFile))
        {
            await output.WriteLineAsync($"Can't find {tokenFile}. Start HNMO first, and run this command as the same user. / Hãy mở HNMO trước, rồi chạy lệnh này bằng cùng tài khoản.").ConfigureAwait(false);
            return 1;
        }

        foreach (var line in WhatHappens)
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        if (!args.Contains(YesArgument, StringComparer.OrdinalIgnoreCase)
            && !string.Equals((await input.ReadLineAsync().ConfigureAwait(false))?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
        {
            await output.WriteLineAsync("Stopped, nothing was changed. / Đã dừng, chưa thay đổi gì.").ConfigureAwait(false);
            return 1;
        }

        using var http = new HttpClient
        {
            BaseAddress = new Uri($"http://127.0.0.1:{HostAccountCli.ReadWebPort(Path.Combine(save, HostSettingsStore.FileName))}"),
            Timeout = TimeSpan.FromMinutes(2),
        };
        http.DefaultRequestHeaders.TryAddWithoutValidation(HostSetupSecret.HeaderName, (await File.ReadAllTextAsync(tokenFile).ConfigureAwait(false)).Trim());
        await output.WriteLineAsync("Bringing the Season 6.3 data back. / Đang đưa dữ liệu Season 6.3 về lại.").ConfigureAwait(false);
        try
        {
            using var asked = await http.PostAsync("/api/control/world-data-move/back", content: null).ConfigureAwait(false);
            var answer = await ReadAsync(asked).ConfigureAwait(false);
            if (asked.StatusCode == System.Net.HttpStatusCode.Accepted && Text(answer, "operationId") is { } operation)
            {
                answer = await WaitAsync(http, operation, output).ConfigureAwait(false);
            }

            var ok = answer.TryGetProperty("ok", out var value) && value.ValueKind == JsonValueKind.True;
            await output.WriteLineAsync(Text(answer, "messageEn") ?? Text(answer, "error") ?? Text(answer, "message") ?? (ok ? "Done." : "It didn't work; the server log says why.")).ConfigureAwait(false);
            if (Text(answer, "messageVi") is { } vi)
            {
                await output.WriteLineAsync(vi).ConfigureAwait(false);
            }

            return ok ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            await output.WriteLineAsync($"HNMO doesn't answer ({ex.Message}). Start it and run this command again. / HNMO không trả lời. Hãy mở HNMO rồi chạy lại lệnh này.").ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<JsonElement> WaitAsync(HttpClient http, string operation, TextWriter output)
    {
        var shown = -1;
        while (true)
        {
            using (var response = await http.GetAsync($"/api/control/operations/{operation}").ConfigureAwait(false))
            {
                var answer = await ReadAsync(response).ConfigureAwait(false);
                if (Text(answer, "status") != "accepted")
                {
                    return answer;
                }
            }

            using (var response = await http.GetAsync("/api/control/status").ConfigureAwait(false))
            {
                var status = await ReadAsync(response).ConfigureAwait(false);
                if (status.TryGetProperty("worldDataMove", out var move) && move.ValueKind == JsonValueKind.Object
                    && Text(move, "state") == "moving" && move.GetProperty("percent").GetInt32() is var percent && percent != shown)
                {
                    shown = percent;
                    await output.WriteLineAsync($"{percent}%").ConfigureAwait(false);
                }
            }

            await Task.Delay(PollInterval).ConfigureAwait(false);
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        return document.RootElement.Clone();
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
