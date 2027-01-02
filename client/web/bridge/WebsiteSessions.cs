using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

/// <summary>Authentication method recorded server-side on a website session.</summary>
internal enum WebsiteAuthMethod
{
    /// <summary>Signed in with account login name and password.</summary>
    Password,

    /// <summary>Signed in with a verified Google ID token in this session.</summary>
    Google,

    /// <summary>Single-purpose desktop ticket session restricted to live-event spectating.</summary>
    DesktopSpectate,
}

/// <summary>Short-lived, bounded website sessions. Credentials never leave bridge memory through this API.</summary>
internal sealed class WebsiteSessions(TimeProvider clock, int capacity = 10000, int spectateCapacity = WebsiteSessions.MaxSpectateSessions)
{
    internal const string CookieName = "hnmo.website.session";
    internal const string AuthMethodHeaderName = "X-HNMO-Auth-Method";
    internal const string SessionIdHeaderName = "X-HNMO-Session-Id";
    internal const int MaxSpectateSessions = 256;
    internal static readonly TimeSpan SpectateIdleLifetime = TimeSpan.FromMinutes(10);
    private readonly object _gate = new();
    private readonly Dictionary<string, Session> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Session> _spectateEntries = new(StringComparer.Ordinal);

    /// <summary>Creates a new random session after the caller has verified the account with the server.</summary>
    internal string? Create(
        string loginName,
        string password,
        WebsiteAuthMethod authMethod = WebsiteAuthMethod.Password,
        DateTimeOffset? googleVerifiedAtUtc = null)
    {
        lock (this._gate)
        {
            var now = clock.GetUtcNow();
            if (authMethod == WebsiteAuthMethod.DesktopSpectate)
            {
                foreach (var key in this._spectateEntries.Where(pair => pair.Value.IdleUntil <= now || pair.Value.Until <= now).Select(pair => pair.Key).ToArray())
                {
                    if (this._spectateEntries.Remove(key, out var expired))
                    {
                        expired.Revoke();
                    }
                }

                var trimmed = loginName.Trim();
                foreach (var key in this._spectateEntries.Where(pair => string.Equals(pair.Value.LoginName, trimmed, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
                {
                    if (this._spectateEntries.Remove(key, out var previous))
                    {
                        previous.Revoke();
                    }
                }

                if (this._spectateEntries.Count >= spectateCapacity) return null;
                var spectateToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                this._spectateEntries.Add(Hash(spectateToken), new Session(trimmed, password, now.AddHours(8), now.Add(SpectateIdleLifetime), authMethod, googleVerifiedAtUtc));
                return spectateToken;
            }

            foreach (var key in this._entries.Where(pair => pair.Value.IdleUntil <= now || pair.Value.Until <= now).Select(pair => pair.Key).ToArray())
            {
                if (this._entries.Remove(key, out var expired))
                {
                    expired.Revoke();
                }
            }
            if (this._entries.Count >= capacity) return null;
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            this._entries.Add(Hash(token), new Session(loginName, password, now.AddHours(8), now.AddHours(1), authMethod, googleVerifiedAtUtc));
            return token;
        }
    }

    /// <summary>Resolves and refreshes a valid session, without extending its absolute lifetime.</summary>
    internal bool TryGet(string? token, [NotNullWhen(true)] out Session? session)
    {
        session = null;
        if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit)) return false;
        lock (this._gate)
        {
            var key = Hash(token);
            var now = clock.GetUtcNow();
            var target = this._entries;
            if (!target.TryGetValue(key, out var found))
            {
                target = this._spectateEntries;
                if (!target.TryGetValue(key, out found)) return false;
            }

            if (found.IdleUntil <= now || found.Until <= now) { target.Remove(key); found.Revoke(); return false; }
            found.IdleUntil = now.Add(found.AuthMethod == WebsiteAuthMethod.DesktopSpectate ? SpectateIdleLifetime : TimeSpan.FromHours(1));
            session = found;
            return true;
        }
    }

    /// <summary>Extends the idle deadline of an active desktop spectate session without extending its absolute lifetime.</summary>
    internal void TouchSpectate(string? token)
    {
        if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit)) return;
        lock (this._gate)
        {
            var key = Hash(token);
            if (!this._spectateEntries.TryGetValue(key, out var found)) return;
            var now = clock.GetUtcNow();
            if (found.IdleUntil <= now || found.Until <= now)
            {
                this._spectateEntries.Remove(key);
                found.Revoke();
                return;
            }

            found.IdleUntil = now.Add(SpectateIdleLifetime);
        }
    }

    /// <summary>Whether the token still names the same, unexpired session (it may have been revoked meanwhile).</summary>
    internal bool IsStillCurrent(string? token, Session session) => this.TryGet(token, out var current) && ReferenceEquals(current, session);

    /// <summary>Revokes an opaque session.</summary>
    internal void Remove(string? token)
    {
        if (token is not { Length: 64 }) return;
        Session? removed;
        lock (this._gate)
        {
            var key = Hash(token);
            if (!this._entries.Remove(key, out removed))
            {
                this._spectateEntries.Remove(key, out removed);
            }
        }

        removed?.Revoke();
    }

    /// <summary>Revokes every active session belonging to <paramref name="loginName"/> (e.g. after a password change).</summary>
    internal void RevokeAccount(string? loginName)
    {
        var trimmed = loginName?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        List<Session> revoked = [];
        lock (this._gate)
        {
            foreach (var key in this._entries.Where(pair => string.Equals(pair.Value.LoginName, trimmed, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
            {
                if (this._entries.Remove(key, out var session))
                {
                    revoked.Add(session);
                }
            }

            foreach (var key in this._spectateEntries.Where(pair => string.Equals(pair.Value.LoginName, trimmed, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToArray())
            {
                if (this._spectateEntries.Remove(key, out var session))
                {
                    revoked.Add(session);
                }
            }
        }

        foreach (var session in revoked)
        {
            session.Revoke();
        }
    }

    /// <summary>
    /// Handles a password change: ends running live streams and updates credentials/ID on the caller's matching session while revoking all other sessions for <paramref name="loginName"/>.
    /// </summary>
    internal void OnPasswordChanged(string? loginName, string? callerToken, string? newPassword)
    {
        var trimmed = loginName?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        var callerHash = callerToken is { Length: 64 } && callerToken.All(Uri.IsHexDigit) ? Hash(callerToken) : null;
        Session? callerSession = null;
        List<Session> revoked = [];
        lock (this._gate)
        {
            foreach (var key in this._entries.Keys.ToArray())
            {
                var session = this._entries[key];
                if (!string.Equals(session.LoginName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (callerHash is not null && string.Equals(key, callerHash, StringComparison.Ordinal))
                {
                    callerSession = session;
                }
                else if (this._entries.Remove(key, out var other))
                {
                    revoked.Add(other);
                }
            }

            foreach (var key in this._spectateEntries.Keys.ToArray())
            {
                var session = this._spectateEntries[key];
                if (!string.Equals(session.LoginName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (this._spectateEntries.Remove(key, out var watchSession))
                {
                    revoked.Add(watchSession);
                }
            }
        }

        callerSession?.RotateForPasswordChange(newPassword);
        foreach (var other in revoked)
        {
            other.Revoke();
        }
    }

    /// <summary>Only same-origin JSON requests explicitly opting into cookie authentication may mutate account data.</summary>
    internal static bool IsSameOrigin(HttpContext context)
    {
        if (context.Request.Headers["X-HNMO-Session"] != "1") return false;
        var site = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0 && site != "same-origin" && site != "none") return false;
        var origin = context.Request.Headers.Origin.ToString();
        return origin.Length == 0 || (Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && Uri.TryCreate(Origin(context), UriKind.Absolute, out var requestUri)
            && string.Equals(uri.GetLeftPart(UriPartial.Authority), requestUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsAccountPath(PathString path) => path.StartsWithSegments("/portal/account") || path.StartsWithSegments("/portal/gift-box")
        || path.StartsWithSegments("/portal/gift-codes") || path.StartsWithSegments("/portal/resets") || path.StartsWithSegments("/portal/safety")
        || path.StartsWithSegments("/portal/topup-milestones") || path.StartsWithSegments("/portal/market") || path.StartsWithSegments("/portal/jewel-bank")
        || path.StartsWithSegments("/portal/lucky-number") || path.StartsWithSegments("/portal/escrow") || path == "/portal/login-ticket"
        || path == "/portal/desktop-ticket";

    internal static int MaxBodyLengthFor(PathString path) =>
        path.Equals("/portal/escrow/direct/receipt", StringComparison.OrdinalIgnoreCase)
            ? 1_048_576
            : path.Equals("/test-topup/stripe/webhook", StringComparison.OrdinalIgnoreCase)
                ? 131_072
                : 65_536;

    internal static async Task<MemoryStream?> ReadBoundedBodyAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        if (request.ContentLength > maxBytes)
        {
            return null;
        }

        var bounded = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (bounded.Length + read > maxBytes)
            {
                await bounded.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            await bounded.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        bounded.Position = 0;
        return bounded;
    }

    internal void UpdatePassword(string? token, string newPassword)
    {
        if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit) || string.IsNullOrEmpty(newPassword))
        {
            return;
        }

        Session? found;
        lock (this._gate)
        {
            this._entries.TryGetValue(Hash(token), out found);
        }

        found?.RotateForPasswordChange(newPassword);
    }

    internal static string AuthMethodHeaderValue(WebsiteAuthMethod method) => method switch
    {
        WebsiteAuthMethod.Google => "google",
        WebsiteAuthMethod.DesktopSpectate => "desktop_spectate",
        _ => "password",
    };

    /// <summary>Adapts existing password-verified handlers; the server still rechecks password, bans and ownership on every operation.</summary>
    internal async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        // Always strip client-supplied auth headers so downstream handlers trust only server-stamped values.
        context.Request.Headers.Remove(AuthMethodHeaderName);
        context.Request.Headers.Remove(SessionIdHeaderName);
        if (!IsAccountPath(context.Request.Path) || context.Request.Headers["X-HNMO-Session"] != "1") { await next().ConfigureAwait(false); return; }
        context.Response.Headers.CacheControl = "no-store";
        if (!IsSameOrigin(context)) { context.Response.StatusCode = 403; return; }
        var token = context.Request.Cookies[CookieName];
        if (!this.TryGet(token, out var session)) { context.Response.StatusCode = 401; return; }
        context.Request.Headers[AuthMethodHeaderName] = AuthMethodHeaderValue(session.AuthMethod);
        context.Request.Headers[SessionIdHeaderName] = session.Id;
        if (session.AuthMethod == WebsiteAuthMethod.DesktopSpectate)
        {
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"error\":\"forbidden\"}", context.RequestAborted).ConfigureAwait(false);
            return;
        }
        if (session.AuthMethod == WebsiteAuthMethod.Google && !IsPasswordlessPath(context.Request.Path))
        {
            // The game server would refuse the empty password as a wrong one. The page has to ask for the password instead.
            context.Response.StatusCode = 403;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("{\"error\":\"password_required\"}", context.RequestAborted).ConfigureAwait(false);
            return;
        }

        // Parse a bounded body before adding the account-bound identity. Caller fields cannot select another account.
        var maxBodyLength = MaxBodyLengthFor(context.Request.Path);
        var original = context.Request.Body;
        var originalLength = context.Request.ContentLength;
        using var bounded = await ReadBoundedBodyAsync(context.Request, maxBodyLength, context.RequestAborted).ConfigureAwait(false);
        if (bounded is null) { context.Response.StatusCode = 413; return; }

        Dictionary<string, JsonElement>? body;
        try { body = bounded.Length == 0 ? [] : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bounded.ToArray()); }
        catch (JsonException) { context.Response.StatusCode = 400; return; }
        if (body is null) { context.Response.StatusCode = 400; return; }
        // Reading the body may take a while (a slow upload). The session is checked again right before the handler gets the
        // request: a sign-out, a newer sign-in that replaced it, or an expiry in the meantime must not still act for it.
        if (!this.IsStillCurrent(token, session)) { context.Response.StatusCode = 401; return; }
        foreach (var key in body.Keys.Where(key => key.Equals("loginName", StringComparison.OrdinalIgnoreCase) || key.Equals("password", StringComparison.OrdinalIgnoreCase)).ToArray()) body.Remove(key);
        body["loginName"] = JsonSerializer.SerializeToElement(session.LoginName);
        body["password"] = JsonSerializer.SerializeToElement(session.Password);
        using var injected = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(body));
        context.Request.Body = injected;
        context.Request.ContentLength = injected.Length;
        context.Response.OnStarting(() =>
        {
            // A session without a password can't have a wrong one: whatever was refused, it stays.
            if (context.Response.StatusCode == 401 && session.AuthMethod == WebsiteAuthMethod.Password) this.Remove(token);
            return Task.CompletedTask;
        });
        try { await next().ConfigureAwait(false); }
        finally { context.Request.Body = original; context.Request.ContentLength = originalLength; }
    }

    internal static void SetCookie(HttpContext context, string token, TimeSpan? maxAge = null) => context.Response.Cookies.Append(CookieName, token,
        new CookieOptions { HttpOnly = true, Secure = IsSecure(context), SameSite = SameSiteMode.Strict, Path = "/", MaxAge = maxAge ?? TimeSpan.FromHours(8), IsEssential = true });

    // Revocation is server-side. A late response for an old token must not erase a newer browser cookie.

    // Everything else of the account is checked with the password again by the game server.
    private static bool IsPasswordlessPath(PathString path) => path.StartsWithSegments("/portal/account/live");

    // Only a local reverse proxy may supply origin metadata. Internet-supplied forwarding headers are ignored.
    private static bool IsLocalProxy(HttpContext context) => context.Connection.RemoteIpAddress is { } address
        && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static bool IsSecure(HttpContext context) => context.Request.IsHttps || (IsLocalProxy(context)
        && context.Request.Headers["X-Forwarded-Proto"].Count == 1 && context.Request.Headers["X-Forwarded-Proto"] == "https");

    private static string Origin(HttpContext context)
    {
        var host = context.Request.Host.Value;
        if (IsLocalProxy(context) && context.Request.Headers["X-Forwarded-Host"].Count == 1
            && context.Request.Headers["X-Forwarded-Host"].ToString() is { Length: > 0 and <= 300 } forwarded
            && !forwarded.Any(character => char.IsWhiteSpace(character) || character is '/' or '\\' or '@' or ',' or '?' or '#')) host = forwarded;
        return $"{(IsSecure(context) ? "https" : context.Request.Scheme)}://{host}";
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    // Deliberately not a record: diagnostic ToString must never print its credential fields.
    internal sealed class Session(
        string loginName,
        string password,
        DateTimeOffset until,
        DateTimeOffset idleUntil,
        WebsiteAuthMethod authMethod = WebsiteAuthMethod.Password,
        DateTimeOffset? googleVerifiedAtUtc = null)
    {
        private readonly object _gate = new();
        private readonly CancellationTokenSource _revoked = new();
        private CancellationTokenSource _streamsRevoked = new();
        private string _id = Guid.NewGuid().ToString("N");
        private string _password = password;

        internal string Id { get { lock (this._gate) return this._id; } }
        internal string LoginName { get; } = loginName;
        internal string Password { get { lock (this._gate) return this._password; } set { lock (this._gate) this._password = value; } }
        internal DateTimeOffset Until { get; } = until;
        internal DateTimeOffset IdleUntil { get; set; } = idleUntil;
        internal WebsiteAuthMethod AuthMethod { get; } = authMethod;
        internal DateTimeOffset? GoogleVerifiedAtUtc { get; } = googleVerifiedAtUtc;
        internal CancellationToken RevokedToken => this._revoked.Token;
        internal CancellationToken StreamRevokedToken { get { lock (this._gate) return this._streamsRevoked.Token; } }

        internal void RotateForPasswordChange(string? newPassword)
        {
            CancellationTokenSource previous;
            lock (this._gate)
            {
                if (!string.IsNullOrEmpty(newPassword) && this.AuthMethod == WebsiteAuthMethod.Password)
                {
                    this._password = newPassword;
                }

                this._id = Guid.NewGuid().ToString("N");
                previous = this._streamsRevoked;
                this._streamsRevoked = new CancellationTokenSource();
            }

            try { previous.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        internal void Revoke()
        {
            try { this._revoked.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }
}
