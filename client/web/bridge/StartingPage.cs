// The "HNMO is starting" page: the bridge listens on its web port from the very first second, but the database and the
// game server take minutes on a first start (and the default start has no console window). /starting shows a progress
// bar fed by the same state as the console bar (LaunchProgress); /starting/progress is its small JSON answer.
// Only progress is exposed: a percentage, a step name, the elapsed time and where to go next. The error text and the
// log folder's name go to the host's own computer only (HostOnly), as the control page does.

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

/// <summary>Where the launcher is: not launching (or a stop was asked), starting, ready, or failed.</summary>
internal enum StartupStage
{
    /// <summary>Not launching: plain bridge mode, or the game was stopped on purpose. Nothing to wait for.</summary>
    Idle,

    /// <summary>The database and game server are coming up.</summary>
    Starting,

    /// <summary>HNMO is ready.</summary>
    Ready,

    /// <summary>The start failed.</summary>
    Failed,
}

/// <summary>What the launcher knows right now, read together.</summary>
/// <param name="Stage">Where it is.</param>
/// <param name="Percent">0 to 100.</param>
/// <param name="Phase">The step.</param>
/// <param name="Text">The step in English (the page translates the step's key).</param>
/// <param name="Elapsed">Time since the start began.</param>
/// <param name="FirstRun">True when the owner's first-time setup has not been done yet.</param>
/// <param name="Error">Why the start failed (null otherwise).</param>
internal sealed record StartupSnapshot(StartupStage Stage, int Percent, LaunchPhase Phase, string Text, TimeSpan Elapsed, bool FirstRun, string? Error);

/// <summary>The JSON the page polls. Nothing else is ever added to it (a test pins the field names).</summary>
internal sealed record StartingInfo(int Percent, string Phase, string Text, bool Ready, bool Failed, bool FirstRun, string NextUrl, string? Error, string? LogHint, int ElapsedSeconds);

internal static class StartingPage
{
    /// <summary>The page, and its progress answer.</summary>
    public const string PagePath = "/starting";

    public const string ProgressPath = "/starting/progress";

    /// <summary>The folder the host looks in when the start failed (relative to the HNMO folder: no full path is ever sent).</summary>
    public const string LogHint = "save/logs";

    /// <summary>The step's name for the page: its text is translated there (EN and VI).</summary>
    /// <param name="phase">The step.</param>
    /// <returns>A lower camel case key.</returns>
    public static string PhaseKey(LaunchPhase phase) => phase switch
    {
        LaunchPhase.Preparing => "preparing",
        LaunchPhase.CreatingDatabase => "creatingDatabase",
        LaunchPhase.StartingDatabase => "startingDatabase",
        LaunchPhase.StartingServer => "startingServer",
        LaunchPhase.WaitingPorts => "waitingPorts",
        _ => "ready",
    };

    /// <summary>Whether a request for the game's own pages should be sent to the starting page instead.</summary>
    /// <param name="stage">The launcher's stage.</param>
    /// <returns>True while the database and game server are coming up (not after a failure: the pages work then, and the control page says why).</returns>
    public static bool ShouldRedirect(StartupStage stage) => stage == StartupStage.Starting;

    /// <summary>Whether a path is one of the game's entry pages that is held back while the server starts.</summary>
    /// <param name="path">The request path.</param>
    /// <returns>True for the entry pages only (never the control page, its API, the admin gateway or any asset).</returns>
    public static bool IsEntryPage(string? path) =>
        path is "/" or "/index.html" or "/home.html";

    /// <summary>Builds the answer for one visitor.</summary>
    /// <param name="snapshot">The launcher's state.</param>
    /// <param name="isHost">True when the request comes from the person at the host computer (HostOnly).</param>
    /// <param name="adminUrl">Optional loopback AdminPanel base URL (defaults to <c>http://127.0.0.1:8095</c>).</param>
    /// <returns>The answer; a public visitor never gets the error text, the log folder or the control/admin address.</returns>
    public static StartingInfo Describe(StartupSnapshot snapshot, bool isHost, string? adminUrl = null)
    {
        var ready = snapshot.Stage is StartupStage.Ready or StartupStage.Idle;
        var failed = snapshot.Stage == StartupStage.Failed;
        var percent = ready ? 100 : Math.Clamp(snapshot.Percent, 0, 99);
        var phase = ready ? "ready" : PhaseKey(snapshot.Phase);
        // First run goes directly to AdminPanel's /create-host-account; startup failure uses /control (control-recovery.html when admin is down).
        var firstRun = isHost && snapshot.FirstRun;
        var next = "/";
        if (isHost && snapshot.FirstRun)
        {
            var adminBase = NormalizeLoopbackAdminBase(adminUrl);
            next = $"{adminBase}/create-host-account";
        }
        else if (isHost && failed)
        {
            next = "/control";
        }

        return new StartingInfo(
            percent,
            failed ? "failed" : phase,
            ready ? "HNMO is ready" : snapshot.Text,
            ready,
            failed,
            firstRun,
            next,
            failed && isHost ? snapshot.Error ?? "The start failed." : null,
            failed && isHost ? LogHint : null,
            (int)Math.Max(0, snapshot.Elapsed.TotalSeconds));
    }

    private static string NormalizeLoopbackAdminBase(string? adminUrl)
    {
        if (Uri.TryCreate(adminUrl, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttp
            && (uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var addr) && IPAddress.IsLoopback(addr))))
        {
            return $"{uri.Scheme}://{uri.Authority}";
        }

        return "http://127.0.0.1:8095";
    }

    internal static string? TryReadSetupGameName(string? saveDir)
    {
        if (string.IsNullOrWhiteSpace(saveDir))
        {
            return null;
        }

        var path = Path.Combine(saveDir, "setup-complete.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("gameName", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String)
                {
                    return NormalizeRealmName(prop.Value.GetString());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Ignore malformed or concurrently rotated setup marker and fall back to generic HNMO heading.
        }

        return null;
    }

    internal static string? NormalizeRealmName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return null;
        }

        var clean = rawName.Trim();
        if (clean.Equals("HNMO", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("HenryN Mu Online", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return clean;
    }

    public static void Map(
        WebApplication app,
        GameLauncher launcher,
        string webRoot,
        Func<string>? expectedHostToken = null,
        Func<string?>? resolveRealmName = null,
        Func<string>? resolveAdminUrl = null)
    {
        app.MapGet(PagePath, async (HttpContext context) =>
        {
            var file = Path.Combine(webRoot, "starting.html");
            if (!File.Exists(file))
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            context.Response.ContentType = "text/html; charset=utf-8";

            var cleanRealm = NormalizeRealmName(resolveRealmName?.Invoke())
                ?? TryReadSetupGameName(launcher.SaveFullPath);
            if (cleanRealm is null)
            {
                await context.Response.SendFileAsync(file, context.RequestAborted).ConfigureAwait(false);
                return Results.Empty;
            }

            var heading = WebUtility.HtmlEncode($"HNMO \u2014 {cleanRealm} is starting");
            var html = await File.ReadAllTextAsync(file, context.RequestAborted).ConfigureAwait(false);
            html = html
                .Replace("<title>HNMO is starting</title>", $"<title>{heading}</title>", StringComparison.Ordinal)
                .Replace("<h1 id=\"title\">HNMO is starting</h1>", $"<h1 id=\"title\">{heading}</h1>", StringComparison.Ordinal);
            await context.Response.WriteAsync(html, context.RequestAborted).ConfigureAwait(false);
            return Results.Empty;
        });

        app.MapGet(ProgressPath, (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var isHost = HostOnly.HasHostToken(context, expectedHostToken?.Invoke() ?? string.Empty);
            return Results.Json(Describe(launcher.GetStartupSnapshot(), isHost, resolveAdminUrl?.Invoke()));
        }).RequireRateLimiting("per-visitor");
    }

    /// <summary>Sends the game's entry pages to the starting page while the server comes up (before the static files).</summary>
    /// <param name="app">The web application.</param>
    /// <param name="launcher">The launcher.</param>
    public static void UseRedirect(WebApplication app, GameLauncher launcher)
    {
        app.Use(async (context, next) =>
        {
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && IsEntryPage(context.Request.Path.Value)
                && ShouldRedirect(launcher.Stage))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Redirect(PagePath);
                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }
}
