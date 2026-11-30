// The host account on the control page: the first Administrator is made here (no default password ships), and a lost
// password is reset by a command on this computer. Everything goes through the admin panel, which owns the admin users
// (server/src/Web/AdminPanel/Auth/HostSetupEndpoints.cs); this program only passes the request on, from this computer
// only (HostOnly), and never logs what is sent (it holds a password).
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>The secret between the launcher and the admin panel it starts, and the file the host's command reads.</summary>
internal static class HostSetupSecret
{
    public const string FileName = "host-setup.token";
    public const string EnvironmentVariableName = "HNMO_HOST_SETUP_TOKEN";
    public const string HeaderName = "X-HNMO-Host-Token";

    /// <summary>Makes a new secret and stores it in the save folder (readable by the host's user only where the system allows).</summary>
    public static string Create(string saveDir)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        try
        {
            Directory.CreateDirectory(saveDir);
            var path = Path.Combine(saveDir, FileName);
            if (!OperatingSystem.IsWindows())
            {
                File.WriteAllText(path, string.Empty);
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.WriteAllText(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The password reset command can't prove it runs on this computer then; the rest keeps working.
        }

        return token;
    }

    public static bool Matches(string? given, string expected)
        => !string.IsNullOrEmpty(given) && !string.IsNullOrEmpty(expected)
           && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
}

/// <summary>The API key file the player website (Portal) reads, written once when the host account is created.</summary>
internal static class WebsiteKeyFile
{
    public enum Outcome
    {
        /// <summary>The key was written; the website works at once.</summary>
        Created,

        /// <summary>The file already holds a key; it is never overwritten.</summary>
        Kept,

        /// <summary>No key arrived, or it could not be written; the host makes one by hand.</summary>
        Failed,
    }

    /// <summary>Writes the key only when the file is missing or empty (same permissions as the other secrets of the save folder).</summary>
    public static Outcome SaveIfMissing(string path, string? key)
    {
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Trim().Length > 0)
            {
                return Outcome.Kept;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                return Outcome.Failed;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!OperatingSystem.IsWindows())
            {
                File.WriteAllText(path, string.Empty);
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.WriteAllText(path, key.Trim());
            return Outcome.Created;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Outcome.Failed;
        }
    }

    /// <summary>Takes the key out of the admin panel's answer (it never goes on to the browser) and saves it.</summary>
    public static (string Body, Outcome? Outcome) Handle(string path, string responseText, int statusCode)
    {
        if (statusCode != StatusCodes.Status200OK)
        {
            return (responseText, null);
        }

        try
        {
            using var document = JsonDocument.Parse(responseText);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("status", out var status) || status.GetString() != "Done")
            {
                return (responseText, null);
            }

            var key = root.TryGetProperty("websiteKey", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            var outcome = SaveIfMissing(path, key);
            return (JsonSerializer.Serialize(new { status = "Done", websiteConnection = outcome.ToString().ToLowerInvariant() }), outcome);
        }
        catch (JsonException)
        {
            return (responseText, null);
        }
    }
}

internal static class HostAccountEndpoints
{
    private const int MaxBodyBytes = 8 * 1024;

    public static void Map(WebApplication app, LauncherOptions options, HttpClient http, string websiteKeyPath)
    {
        app.MapGet("/api/control/host-account", async (HttpContext ctx) =>
        {
            if (!HostOnly.IsHostRequest(ctx))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                using var response = await SendAsync(http, options, HttpMethod.Get, null, ctx.RequestAborted).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return Results.Json(new { adminReachable = true, databaseReady = false, needsFirstAccount = false, adminUrl = options.AdminUrl });
                }

                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false));
                return Results.Json(new
                {
                    adminReachable = true,
                    databaseReady = document.RootElement.GetProperty("databaseReady").GetBoolean(),
                    needsFirstAccount = document.RootElement.GetProperty("needsFirstAccount").GetBoolean(),
                    adminUrl = options.AdminUrl,
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
            {
                // The admin panel isn't up yet (first setup takes minutes): the page waits and asks again.
                return Results.Json(new { adminReachable = false, databaseReady = false, needsFirstAccount = false, adminUrl = options.AdminUrl });
            }
        });

        app.MapPost("/api/control/host-account", async (HttpContext ctx) =>
        {
            if (!HostOnly.IsHostRequest(ctx))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return await PassOnAsync(ctx, http, options, string.Empty, websiteKeyPath).ConfigureAwait(false);
        });

        app.MapPost("/api/control/host-account/reset", async (HttpContext ctx) =>
        {
            // The command proves it runs on this computer by reading the secret file of the save folder.
            if (!HostOnly.IsHostRequest(ctx) || !HostSetupSecret.Matches(ctx.Request.Headers[HostSetupSecret.HeaderName].ToString(), options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return await PassOnAsync(ctx, http, options, "reset", websiteKeyPath).ConfigureAwait(false);
        });
    }

    private static async Task<IResult> PassOnAsync(HttpContext ctx, HttpClient http, LauncherOptions options, string kind, string websiteKeyPath)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await ctx.Request.Body.ReadAsync(chunk, ctx.RequestAborted).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
        }

        try
        {
            using var content = new ByteArrayContent(buffer.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await SendAsync(http, options, HttpMethod.Post, content, ctx.RequestAborted, kind).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false);
            if (kind != "reset")
            {
                // The key of the website comes back once, only here; it goes to the file and not on to the browser.
                text = WebsiteKeyFile.Handle(websiteKeyPath, text, (int)response.StatusCode).Body;
            }

            return Results.Content(text, "application/json", Encoding.UTF8, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Results.Json(new { status = "DatabaseNotReady" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, LauncherOptions options, HttpMethod method, HttpContent? content, CancellationToken cancellationToken, string kind = "")
    {
        var path = kind == "reset" ? "api/host-setup/reset-password" : "api/host-setup/first-account";
        using var request = new HttpRequestMessage(method, new Uri(new Uri(options.AdminUrl.TrimEnd('/') + "/"), path)) { Content = content };
        if (!string.IsNullOrEmpty(options.HostSetupToken))
        {
            request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
        }

        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
