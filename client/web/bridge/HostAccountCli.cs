// The host account commands for a computer without a browser, run through the start script:
//   start-hnmo.sh --create-admin --email <address> --server-name "<name of your server>" [--name <login>] [--language en|vi] [--accept-disclaimer]
//   start-hnmo.sh --reset-admin-password [--name <login>]
// They talk to the HNMO that is running on this computer (the same /api/control/host-account the control page uses),
// ask for the password without showing it (or read HNMO_ADMIN_PASSWORD), and never print it.
using System.Net;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

internal sealed record HostAccountCliArguments(bool Create, bool Reset, string Name, string? Email, string? SaveDir, bool AcceptDisclaimer = false, string? Language = null, string? ServerName = null)
{
    public static HostAccountCliArguments? Parse(string[] args)
    {
        var create = args.Contains("--create-admin", StringComparer.OrdinalIgnoreCase);
        var reset = args.Contains("--reset-admin-password", StringComparer.OrdinalIgnoreCase);
        if (create == reset)
        {
            return null;
        }

        string? Value(string option)
        {
            var index = Array.FindIndex(args, a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        var acceptDisclaimer = args.Contains("--accept-disclaimer", StringComparer.OrdinalIgnoreCase);
        return new HostAccountCliArguments(create, reset, Value("--name") ?? (create ? "admin" : string.Empty), Value("--email"), Value("--save"), acceptDisclaimer, Value("--language"), Value("--server-name") ?? (create ? Environment.GetEnvironmentVariable("HNMO_SERVER_NAME") : null));
    }

    public static bool IsHostAccountCommand(string[] args)
        => args.Length > 0 && (string.Equals(args[0], "--create-admin", StringComparison.OrdinalIgnoreCase) || string.Equals(args[0], "--reset-admin-password", StringComparison.OrdinalIgnoreCase));
}

internal static class HostAccountCli
{
    public static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, Func<string?>? readPassword = null)
    {
        var parsed = HostAccountCliArguments.Parse(args);
        if (parsed is null)
        {
            await output.WriteLineAsync("Use --create-admin --email <address> --server-name \"<name of your server>\" [--name <login>] [--language en|vi], or --reset-admin-password [--name <login>].").ConfigureAwait(false);
            return 2;
        }

        if (parsed.Create && !IsEmail(parsed.Email))
        {
            await output.WriteLineAsync("--create-admin needs --email <address> (private; only for password resets, never sent anywhere).").ConfigureAwait(false);
            return 2;
        }

        if (parsed.Language is not null && HostAgreement.LanguageOf(parsed.Language) is null)
        {
            await output.WriteLineAsync("--language is en or vi. / --language là en hoặc vi.").ConfigureAwait(false);
            return 2;
        }

        // The language the agreement is shown in; it is recorded with the acceptance.
        var agreement = HostAgreement.Text(parsed.Language ?? SystemLanguage());
        var isVi = agreement.Language == HostAgreement.Vietnamese;
        var serverName = parsed.ServerName;
        if (parsed.Create && serverName is not null && !IsServerName(ref serverName, isVi, out var nameError))
        {
            await output.WriteLineAsync("--server-name: " + nameError).ConfigureAwait(false);
            return 2;
        }

        var saveDir = Path.GetFullPath(parsed.SaveDir ?? HnmoUpdater.DefaultDataDirFromBaseDirectory());
        var port = ReadWebPort(Path.Combine(saveDir, "hnmo-settings.json"));
        var baseUrl = $"http://127.0.0.1:{port}";
        var tokenFile = Path.Combine(saveDir, HostSetupSecret.FileName);
        if (parsed.Reset && !File.Exists(tokenFile))
        {
            await output.WriteLineAsync($"Can't find {tokenFile}. Run this command on the computer HNMO runs on, as the same user that starts it.").ConfigureAwait(false);
            return 1;
        }

        var hostToken = File.Exists(tokenFile)
            ? (await File.ReadAllTextAsync(tokenFile).ConfigureAwait(false)).Trim()
            : string.Empty;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        // Wait until HNMO runs and its database answers (the first start takes minutes).
        var state = await WaitForDatabaseAsync(http, baseUrl, hostToken, output).ConfigureAwait(false);
        if (state is null)
        {
            var startCmd = OperatingSystem.IsWindows() ? "Start HNMO.bat or the HNMO tray app" : "./start-hnmo.sh";
            await output.WriteLineAsync($"HNMO isn't answering on {baseUrl}. Start it first ({startCmd}), wait until it is ready, then run this command again.").ConfigureAwait(false);
            return 1;
        }

        if (parsed.Create && !state.Value.NeedsFirstAccount)
        {
            await output.WriteLineAsync("An admin account exists already. If its password is lost, use --reset-admin-password.").ConfigureAwait(false);
            return 1;
        }

        if (parsed.Create)
        {
            // The whole text every time, also with --accept-disclaimer: it is what the host accepts.
            await output.WriteLineAsync(agreement.Heading).ConfigureAwait(false);
            foreach (var point in agreement.Points)
            {
                await output.WriteLineAsync(point).ConfigureAwait(false);
            }

            await output.WriteLineAsync(agreement.AcceptSentence).ConfigureAwait(false);
            if (!parsed.AcceptDisclaimer)
            {
                await output.WriteAsync(isVi ? "Bạn có đồng ý không? [y/N]: " : "Do you accept this? [y/N]: ").ConfigureAwait(false);
                var answer = input.ReadLine()?.Trim();
                if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    await output.WriteLineAsync(isVi
                        ? "Chưa đồng ý bản cam kết của chủ server, nên chưa tạo tài khoản (trả lời y, hoặc thêm --accept-disclaimer)."
                        : "The host agreement was not accepted, so no account was made (answer y, or add --accept-disclaimer).").ConfigureAwait(false);
                    return 2;
                }
            }
        }

        if (parsed.Create && serverName is null)
        {
            // Every server has a name of its own; without one the account isn't made.
            await output.WriteAsync(isVi ? "Tên server của bạn: " : "Name of your server: ").ConfigureAwait(false);
            serverName = input.ReadLine();
            await output.WriteLineAsync().ConfigureAwait(false);
            if (!IsServerName(ref serverName, isVi, out var typedNameError))
            {
                await output.WriteLineAsync(typedNameError + " (--server-name)").ConfigureAwait(false);
                return 2;
            }
        }

        var password = Environment.GetEnvironmentVariable("HNMO_ADMIN_PASSWORD");
        string? confirmation;
        if (!string.IsNullOrEmpty(password))
        {
            confirmation = password;
        }
        else
        {
            await output.WriteAsync("Password (12 or more characters; not shown): ").ConfigureAwait(false);
            password = (readPassword ?? (() => input.ReadLine()))();
            await output.WriteAsync("Password again: ").ConfigureAwait(false);
            confirmation = (readPassword ?? (() => input.ReadLine()))();
            await output.WriteLineAsync().ConfigureAwait(false);
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            baseUrl + (parsed.Reset ? "/api/control/host-account/reset" : "/api/control/host-account"))
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    name = parsed.Name,
                    email = parsed.Email,
                    serverName,
                    password,
                    confirmation,
                    disclaimerAccepted = parsed.Create,
                    disclaimerVersion = HostAgreement.Version,
                    language = agreement.Language,
                }),
                Encoding.UTF8,
                "application/json"),
        };
        if (hostToken.Length > 0)
        {
            request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, hostToken);
        }

        try
        {
            using var response = await http.SendAsync(request).ConfigureAwait(false);
            var status = "Failed";
            var connection = string.Empty;
            try
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                status = document.RootElement.TryGetProperty("status", out var value) ? value.GetString() ?? status : status;
                connection = document.RootElement.TryGetProperty("websiteConnection", out var site) ? site.GetString() ?? string.Empty : string.Empty;
            }
            catch (JsonException)
            {
                // The text below covers it.
            }

            await output.WriteLineAsync(Describe(status, parsed, response.StatusCode, connection)).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException ex)
        {
            await output.WriteLineAsync("HNMO didn't answer: " + ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static bool IsServerName(ref string? name, bool isVi, out string error)
    {
        var isValid = HostSettingsValidator.ValidateServerName(name, isVi, out _, out _, out error, out var normalized);
        name = normalized;
        return isValid;
    }

    /// <summary>The language of the computer; the packaged launcher runs without culture data, then LANG says it.</summary>
    internal static string? SystemLanguage()
        => System.Globalization.CultureInfo.CurrentUICulture.Name is { Length: > 0 } name
            ? name
            : Environment.GetEnvironmentVariable("LC_ALL") is { Length: > 0 } all ? all : Environment.GetEnvironmentVariable("LANG");

    public static string Describe(string status, HostAccountCliArguments parsed, HttpStatusCode code, string websiteConnection = "") => status switch
    {
        "Done" when parsed.Reset => "The password was changed. Sign in to the admin panel with it. / Đã đổi mật khẩu.",
        "Done" => $"The admin account '{parsed.Name}' was created. Open the admin panel and sign in. / Đã tạo tài khoản quản trị '{parsed.Name}'."
            + websiteConnection switch
            {
                "created" => " The website connection was made too: players can register and sign in at once. / Đã tự tạo kết nối cho trang web: người chơi đăng ký và đăng nhập được ngay.",
                "kept" => " The website connection file (save/api-key.txt) already had a key and was kept. / Tệp kết nối trang web (save/api-key.txt) đã có khóa và được giữ nguyên.",
                _ => " The website still needs a key: finish first-run setup or open the admin panel and use API keys to create an Operator key. / Trang web còn cần một khóa: hoàn tất thiết lập lần đầu hoặc mở trang quản trị và dùng mục API keys để tạo khóa Operator.",
            },
        "DisclaimerRequired" => "You must accept the host agreement before the account is made. / Bạn phải đồng ý bản cam kết của chủ server trước khi tạo tài khoản.",
        "DisclaimerOutdated" => "The running HNMO has another text of the host agreement than this command. Restart HNMO, then run the command again. / HNMO đang chạy có nội dung bản cam kết khác với lệnh này. Hãy khởi động lại HNMO rồi chạy lại lệnh.",
        "AgreementNotSaved" => "Your acceptance could not be saved in the save folder, so no account was made. Check the free disk space and that HNMO may write there, then try again. / Chưa lưu được sự đồng ý vào thư mục save nên chưa tạo tài khoản. Hãy kiểm tra ổ đĩa còn trống và quyền ghi, rồi thử lại.",
        "NotAllowed" => parsed.Reset ? "No such Administrator (give --name <login>)." : "An admin account exists already.",
        "DatabaseNotReady" => "The database isn't ready yet. Wait a minute and try again.",
        "InvalidName" => "The name needs 3 to 100 characters: letters without accents, digits and - . _ @ +, no spaces. / Tên cần từ 3 đến 100 ký tự: chữ không dấu, số và các ký tự - . _ @ +, không có dấu cách.",
        "InvalidServerName" => "The name of the server isn't accepted; give another one with --server-name. / Tên server không dùng được; hãy đặt tên khác bằng --server-name.",
        "InvalidEmail" => "The e-mail address doesn't look like an address.",
        "WeakPassword" => "The password needs 12 to 100 characters.",
        "PasswordsDiffer" => "The two passwords differ.",
        "RateLimited" => "Too many tries. Wait a minute.",
        _ => $"It didn't work (HTTP {(int)code}). The server log says why.",
    };

    /// <summary>Reads a line without showing it (when input comes from a terminal); piped input is read as it is.</summary>
    public static string? ReadHidden()
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine();
        }

        var text = new StringBuilder();
        while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }

        return text.ToString();
    }

    public static bool IsEmail(string? email) => !string.IsNullOrWhiteSpace(email) && email.Length <= 254 && email.Contains('@') && !email.Any(char.IsWhiteSpace);

    public static bool TryReadPortFromUrls(string? urls, out int port)
    {
        port = 0;
        if (string.IsNullOrWhiteSpace(urls))
        {
            return false;
        }

        var firstUrl = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (firstUrl is not null
            && Uri.TryCreate(firstUrl.Replace("://*:", "://localhost:").Replace("://0.0.0.0:", "://localhost:"), UriKind.Absolute, out var webUri)
            && webUri.Port is >= 1 and <= 65535)
        {
            port = webUri.Port;
            return true;
        }

        return false;
    }

    public static bool TryReadWebPort(JsonElement root, out int port)
    {
        var found = false;
        port = 0;
        if (root.TryGetProperty("WebPort", out var value) && value.TryGetInt32(out var webPort) && webPort is >= 1 and <= 65535)
        {
            port = webPort;
            found = true;
        }

        if (root.TryGetProperty("WebUrls", out var urlsEl) && urlsEl.ValueKind == JsonValueKind.String
            && TryReadPortFromUrls(urlsEl.GetString(), out var urlPort))
        {
            port = urlPort;
            found = true;
        }

        return found;
    }

    public static int ReadWebPort(string settingsFile)
    {
        // Match Program.cs / stop-hnmo.sh: explicit ASPNETCORE_URLS overrides hnmo-settings.json.
        if (TryReadPortFromUrls(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"), out var envPort))
        {
            return envPort;
        }

        try
        {
            if (File.Exists(settingsFile))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(settingsFile));
                if (TryReadWebPort(document.RootElement, out var port))
                {
                    return port;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // The default below.
        }

        return 8080;
    }

    private static async Task<(bool DatabaseReady, bool NeedsFirstAccount)?> WaitForDatabaseAsync(HttpClient http, string baseUrl, string hostToken, TextWriter output)
    {
        var refused = 0;
        var announced = false;
        for (var i = 0; i < 240; i++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/api/control/host-account");
                if (hostToken.Length > 0)
                {
                    req.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, hostToken);
                }

                using var resp = await http.SendAsync(req).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.GetProperty("databaseReady").GetBoolean())
                {
                    return (true, document.RootElement.GetProperty("needsFirstAccount").GetBoolean());
                }

                refused = 0;
                if (!announced)
                {
                    announced = true;
                    await output.WriteLineAsync("HNMO is starting; waiting for its database (the first start takes minutes)...").ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                // Not running (yet): give up after a minute of nothing at all.
                if (++refused >= 6)
                {
                    return null;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(i < 6 ? 2 : 10)).ConfigureAwait(false);
        }

        return null;
    }
}
