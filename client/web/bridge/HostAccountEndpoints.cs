// The host account: the first Administrator is made here (no default password ships), and a lost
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
    public const string FileName = HNMO.Interfaces.ControlOperations.HostSetupTokenFileName;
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
            WebsiteKeyFile.TryWriteAtomic(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The password reset command can't prove it runs on this computer then; the rest keeps working.
        }

        return token;
    }

    /// <summary>Reads the host setup token from the save folder when present; returns <c>null</c> if missing or unreadable.</summary>
    public static string? TryRead(string saveDir)
    {
        try
        {
            var path = Path.Combine(saveDir, FileName);
            if (!File.Exists(path))
            {
                return null;
            }

            var token = File.ReadAllText(path).Trim();
            return token.Length > 0 ? token : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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

    /// <summary>Returns whether a string is a syntactically valid header-safe API key.</summary>
    public static bool IsHeaderSafe(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (var ch in key)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether the file path is a symlink or reparse point.</summary>
    public static bool IsLinkOrReparsePoint(string path)
    {
        try
        {
            if (File.ResolveLinkTarget(path, false) is not null)
            {
                return true;
            }

            if (File.Exists(path))
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return true;
        }

        return false;
    }

    /// <summary>Atomically writes <paramref name="content"/> to <paramref name="path"/> with owner-only permissions.</summary>
    public static bool TryWriteAtomic(string path, string content)
    {
        try
        {
            if (IsLinkOrReparsePoint(path))
            {
                return false;
            }

            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir))
            {
                return false;
            }

            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var fs = HNMO.Web.OwnerOnlyPermissions.CreateOwnerOnlyFile(tempPath))
                {
                    var bytes = Encoding.UTF8.GetBytes(content);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tempPath, path, overwrite: true);
                HNMO.Web.OwnerOnlyPermissions.RestrictFile(path);
                return true;
            }
            catch
            {
                try { File.Delete(tempPath); } catch { }
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Writes the key only when the file is missing, empty, or unusable (never follows symlinks).</summary>
    public static Outcome SaveIfMissing(string path, string? key, Func<string, bool>? isKeyAccepted = null)
    {
        try
        {
            if (IsLinkOrReparsePoint(path))
            {
                return Outcome.Failed;
            }

            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path).Trim();
                if (IsHeaderSafe(existing) && (isKeyAccepted is null || isKeyAccepted(existing)))
                {
                    return Outcome.Kept;
                }
            }

            var trimmed = key?.Trim();
            if (!IsHeaderSafe(trimmed))
            {
                return Outcome.Failed;
            }

            return TryWriteAtomic(path, trimmed!) ? Outcome.Created : Outcome.Failed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Outcome.Failed;
        }
    }

    // The admin panel's one-time sign-in tokens are 43 base64url characters; anything else isn't passed on.
    private static bool IsSignInToken(string? token)
        => token is { Length: > 0 and <= 128 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Takes the key out of the admin panel's answer (it never goes on to the browser) and saves it.</summary>
    public static (string Body, Outcome? Outcome) Handle(string path, string responseText, int statusCode, Func<string, bool>? isKeyAccepted = null)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (responseText, null);
            }

            var hasKey = root.TryGetProperty("websiteKey", out var value);
            var isDone = statusCode == StatusCodes.Status200OK
                && root.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.GetString() == "Done";

            if (isDone)
            {
                var key = hasKey && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                var outcome = SaveIfMissing(path, key, isKeyAccepted);
                var websiteConnection = outcome.ToString().ToLowerInvariant();

                // The admin panel's one-time sign-in token goes on, so the control page signs the owner in
                // (/api/host-setup/auto-signin); the website key never does.
                var signInToken = root.TryGetProperty("signInToken", out var token) && token.ValueKind == JsonValueKind.String
                    ? token.GetString()
                    : null;
                if (IsSignInToken(signInToken) && !string.Equals(signInToken, key, StringComparison.Ordinal))
                {
                    return (JsonSerializer.Serialize(new { status = "Done", websiteConnection, signInToken }), outcome);
                }

                return (JsonSerializer.Serialize(new { status = "Done", websiteConnection }), outcome);
            }

            if (hasKey)
            {
                // Never forward websiteKey to the browser on any non-Done or non-200 response.
                var sanitized = new Dictionary<string, JsonElement>();
                foreach (var prop in root.EnumerateObject())
                {
                    if (!string.Equals(prop.Name, "websiteKey", StringComparison.Ordinal))
                    {
                        sanitized[prop.Name] = prop.Value;
                    }
                }

                return (JsonSerializer.Serialize(sanitized), null);
            }

            return (responseText, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (responseText, null);
        }
    }
}

internal static class HostAccountEndpoints
{
    private const int MaxBodyBytes = 8 * 1024;

    /// <summary>
    /// Written once the host account exists. Used by the launcher's first-run check.
    /// Kept separate from <c>setup-complete.json</c> (fallback game-name marker), which a packaged install never writes.
    /// </summary>
    public const string HostAccountReadyFileName = "host-account-ready.json";

    /// <param name="saveDir">The save folder. Read: <c>setup-complete.json</c>. Written: <see cref="HostAccountReadyFileName"/> only.</param>
    /// <param name="resolveAdminUrl">Optional live resolver for the active primary AdminPanel URL.</param>
    public static void Map(WebApplication app, LauncherOptions options, HttpClient http, string websiteKeyPath, string? saveDir = null, Func<string>? resolveAdminUrl = null)
    {
        var getAdminUrl = resolveAdminUrl ?? (() => options.PrimaryAdminUrl);
        var setupMarkerPath = string.IsNullOrEmpty(saveDir) ? null : Path.Combine(saveDir, "setup-complete.json");
        var hostAccountReadyPath = string.IsNullOrEmpty(saveDir) ? null : Path.Combine(saveDir, HostAccountReadyFileName);
        bool IsSetupComplete() => !string.IsNullOrEmpty(setupMarkerPath) && File.Exists(setupMarkerPath);
        bool IsHostAccountReady() => !string.IsNullOrEmpty(hostAccountReadyPath) && File.Exists(hostAccountReadyPath);

        app.MapGet("/api/control/host-account", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var adminUrl = getAdminUrl();
            var setupComplete = IsSetupComplete();
            var hostAccountReady = IsHostAccountReady();
            try
            {
                using var response = await SendAsync(http, options, adminUrl, HttpMethod.Get, null, ctx.RequestAborted).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return Results.Json(new { adminReachable = true, databaseReady = false, needsFirstAccount = false, setupComplete, hostAccountReady, launcherEnabled = options.Enabled, adminUrl });
                }

                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false));
                var databaseReady = document.RootElement.GetProperty("databaseReady").GetBoolean();
                var needsFirstAccount = document.RootElement.GetProperty("needsFirstAccount").GetBoolean();
                if (!hostAccountReady && databaseReady && !needsFirstAccount)
                {
                    // A3: an install from before host-account-ready.json already has its host account. Note it once, so later
                    // starts clear firstRun.
                    await TryWriteHostAccountReadyAsync(hostAccountReadyPath, app.Logger, ctx.RequestAborted).ConfigureAwait(false);
                    hostAccountReady = IsHostAccountReady();
                }

                return Results.Json(new
                {
                    adminReachable = true,
                    databaseReady,
                    needsFirstAccount,
                    setupComplete,
                    hostAccountReady,
                    launcherEnabled = options.Enabled,
                    adminUrl,
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
            {
                // The admin panel isn't up yet (first setup takes minutes): the page waits and asks again.
                return Results.Json(new { adminReachable = false, databaseReady = false, needsFirstAccount = false, setupComplete, hostAccountReady, launcherEnabled = options.Enabled, adminUrl });
            }
        });

        app.MapPost("/api/control/host-account", async (HttpContext ctx) =>
        {
            if (!HostOnly.HasHostToken(ctx, options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return await PassOnAsync(ctx, http, options, getAdminUrl(), string.Empty, websiteKeyPath, hostAccountReadyPath, saveDir, app.Logger).ConfigureAwait(false);
        });

        app.MapPost("/api/control/host-account/reset", async (HttpContext ctx) =>
        {
            // The command proves it runs on this computer by reading the secret file of the save folder.
            if (!HostOnly.IsHostRequest(ctx) || !HostSetupSecret.Matches(ctx.Request.Headers[HostSetupSecret.HeaderName].ToString(), options.HostSetupToken))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return await PassOnAsync(ctx, http, options, getAdminUrl(), "reset", websiteKeyPath, logger: app.Logger).ConfigureAwait(false);
        });
    }

    private static async Task<IResult> PassOnAsync(HttpContext ctx, HttpClient http, LauncherOptions options, string adminUrl, string kind, string websiteKeyPath, string? hostAccountReadyPath = null, string? saveDir = null, ILogger? logger = null)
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

        var rawBody = buffer.ToArray();
        string? wizardSettingsPath = null;
        HNMO.Interfaces.HostSettings? wizardSettings = null;
        var isVi = false;
        if (kind != "reset"
            && !TryPrepareWizardBrand(rawBody, options, saveDir, ctx, out wizardSettingsPath, out wizardSettings, out isVi, out var brandErrors))
        {
            return Results.Json(
                new
                {
                    status = "InvalidBrand",
                    error = "invalidBrand",
                    message = brandErrors[0],
                    errors = brandErrors,
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            using var content = new ByteArrayContent(rawBody);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await SendAsync(http, options, adminUrl, HttpMethod.Post, content, ctx.RequestAborted, kind).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ctx.RequestAborted).ConfigureAwait(false);
            if (kind != "reset")
            {
                // The key of the website comes back once, only here; it goes to the file and not on to the browser.
                text = WebsiteKeyFile.Handle(
                    websiteKeyPath,
                    text,
                    (int)response.StatusCode,
                    existing => IsKeyAccepted(http, adminUrl, existing)).Body;

                bool? brandSaved = null;
                string? brandSaveError = null;
                if (response.IsSuccessStatusCode)
                {
                    if (wizardSettings is not null && !string.IsNullOrEmpty(wizardSettingsPath))
                    {
                        brandSaved = TrySaveWizardBrand(wizardSettingsPath, wizardSettings, isVi, logger, out brandSaveError);
                    }

                    await TryWriteHostAccountReadyAsync(hostAccountReadyPath, logger, ctx.RequestAborted).ConfigureAwait(false);
                }
                else if ((int)response.StatusCode == StatusCodes.Status409Conflict)
                {
                    // Account already exists on AdminPanel: keep ready marker and initial unconfigured brand idempotent on retry.
                    await TryWriteHostAccountReadyAsync(hostAccountReadyPath, logger, ctx.RequestAborted).ConfigureAwait(false);
                    if (wizardSettings is not null && !string.IsNullOrEmpty(wizardSettingsPath))
                    {
                        var existing = HNMO.Interfaces.HostSettingsStore.TryLoad(wizardSettingsPath);
                        if (existing?.Brand is not { MigratedFromSeasonSix: true } && string.IsNullOrWhiteSpace(existing?.Brand?.Name))
                        {
                            brandSaved = TrySaveWizardBrand(wizardSettingsPath, wizardSettings, isVi, logger, out brandSaveError);
                        }
                    }
                }

                text = MergeBrandResult(text, brandSaved, brandSaveError);
            }

            return Results.Content(text, "application/json", Encoding.UTF8, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Results.Json(new { status = "DatabaseNotReady" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool TryPrepareWizardBrand(
        byte[] rawBody,
        LauncherOptions options,
        string? saveDir,
        HttpContext ctx,
        out string? settingsPath,
        out HNMO.Interfaces.HostSettings? updatedSettings,
        out bool isVi,
        out IReadOnlyList<string> errors)
    {
        settingsPath = null;
        updatedSettings = null;
        isVi = false;
        errors = [];

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return true;
            }

            var root = doc.RootElement;
            var brandName = root.TryGetProperty("brandName", out var bn) && bn.ValueKind == JsonValueKind.String ? bn.GetString()?.Trim() : null;
            var brandDesc = root.TryGetProperty("brandDescription", out var bd) && bd.ValueKind == JsonValueKind.String ? bd.GetString()?.Trim() : null;
            var brandAccent = root.TryGetProperty("brandAccent", out var ba) && ba.ValueKind == JsonValueKind.String ? ba.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(brandName) && string.IsNullOrWhiteSpace(brandDesc) && string.IsNullOrWhiteSpace(brandAccent))
            {
                return true;
            }

            var lang = root.TryGetProperty("language", out var bl) && bl.ValueKind == JsonValueKind.String
                ? bl.GetString()
                : ctx.Request.Headers.AcceptLanguage.ToString();
            isVi = lang?.StartsWith("vi", StringComparison.OrdinalIgnoreCase) == true;

            settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
                ? options.SettingsFilePath
                : (!string.IsNullOrWhiteSpace(saveDir) ? Path.Combine(saveDir, "hnmo-settings.json") : HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
            var settings = HNMO.Interfaces.HostSettingsStore.LoadOrCreateStrict(settingsPath);
            settings.Brand ??= new HNMO.Interfaces.HostBrandSettings();
            if (!string.IsNullOrWhiteSpace(brandName))
            {
                settings.Brand.Name = brandName;
            }

            if (!string.IsNullOrWhiteSpace(brandDesc))
            {
                settings.Brand.ShortDescription = brandDesc;
            }

            if (!string.IsNullOrWhiteSpace(brandAccent))
            {
                settings.Brand.AccentColor = brandAccent;
            }

            settings.Brand.MigratedFromSeasonSix = true;
            errors = HNMO.Interfaces.HostSettingsValidator.ValidateBrand(settings.Brand, requireName: false, vi: isVi);
            if (errors.Count > 0)
            {
                return false;
            }

            updatedSettings = settings;
            return true;
        }
        catch (HNMO.Interfaces.HostSettingsUnreadableException)
        {
            // Before the account is made: nothing of the host's settings may be replaced with defaults.
            errors = [isVi ? HNMO.Interfaces.HostSettingsUnreadableException.Vi : HNMO.Interfaces.HostSettingsUnreadableException.En];
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool TrySaveWizardBrand(
        string settingsPath,
        HNMO.Interfaces.HostSettings settings,
        bool isVi,
        ILogger? logger,
        out string? error)
    {
        try
        {
            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(ex, "Could not save initial host brand settings during host account setup.");
            error = isVi
                ? "Không thể lưu cài đặt thương hiệu do lỗi đọc/ghi tệp."
                : "Could not save brand settings due to a file I/O error.";
            return false;
        }
    }

    private static string MergeBrandResult(string responseText, bool? brandSaved, string? brandSaveError)
    {
        if (brandSaved is null && string.IsNullOrEmpty(brandSaveError))
        {
            return responseText;
        }

        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(responseText) is not System.Text.Json.Nodes.JsonObject node)
            {
                return responseText;
            }

            if (brandSaved is { } saved)
            {
                node["brandSaved"] = saved;
            }

            if (!string.IsNullOrEmpty(brandSaveError))
            {
                node["brandSaveError"] = brandSaveError;
            }

            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return responseText;
        }
    }

    private static async Task TryWriteHostAccountReadyAsync(string? hostAccountReadyPath, ILogger? logger, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(hostAccountReadyPath) || File.Exists(hostAccountReadyPath))
        {
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(hostAccountReadyPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(
                hostAccountReadyPath,
                JsonSerializer.Serialize(new { completedUtc = DateTimeOffset.UtcNow }),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger?.LogWarning(ex, "Could not write host-account-ready marker after host account setup.");
        }
    }

    /// <summary>
    /// Whether the host account exists, for the host window: <c>true</c> once <see cref="HostAccountReadyFileName"/>
    /// exists or the admin panel says the first account is made; <c>false</c> only when the admin panel answers that it
    /// still needs the first account; <c>null</c> while unknown (admin panel not up, database not ready).
    /// </summary>
    /// <param name="http">HTTP client.</param>
    /// <param name="options">Launcher options (host setup token).</param>
    /// <param name="adminUrl">The primary admin panel URL.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The state, or <c>null</c> when unknown.</returns>
    internal static async Task<bool?> ProbeHostAccountReadyAsync(HttpClient http, LauncherOptions options, string adminUrl, string saveDir, ILogger? logger, CancellationToken cancellationToken)
    {
        var readyPath = Path.Combine(saveDir, HostAccountReadyFileName);
        if (File.Exists(readyPath))
        {
            return true;
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var response = await SendAsync(http, options, adminUrl, HttpMethod.Get, null, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            if (!document.RootElement.GetProperty("databaseReady").GetBoolean())
            {
                return null;
            }

            if (document.RootElement.GetProperty("needsFirstAccount").GetBoolean())
            {
                return false;
            }

            await TryWriteHostAccountReadyAsync(readyPath, logger, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, LauncherOptions options, string adminUrl, HttpMethod method, HttpContent? content, CancellationToken cancellationToken, string kind = "")
    {
        var path = kind == "reset" ? "api/host-setup/reset-password" : "api/host-setup/first-account";
        using var request = new HttpRequestMessage(method, new Uri(new Uri(adminUrl.TrimEnd('/') + "/"), path)) { Content = content };
        if (!string.IsNullOrEmpty(options.HostSetupToken))
        {
            request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, options.HostSetupToken);
        }

        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsKeyAccepted(HttpClient http, string adminUrl, string candidateKey)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(adminUrl.TrimEnd('/') + "/"), "api/status"));
            req.Headers.TryAddWithoutValidation("X-Api-Key", candidateKey);
            using var resp = http.Send(req);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}
