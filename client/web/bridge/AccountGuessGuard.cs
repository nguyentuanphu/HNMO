using System.Collections.Concurrent;
using HNMO.Integrity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

/// <summary>
/// Password guessing on the website, per account (audit 2.8): the per-visitor rate limit stops one address, not many
/// addresses trying one account. After <see cref="MaximumFailures"/> refused passwords for an account within
/// <see cref="Window"/>, the website's account requests for it are refused for <see cref="LockTime"/>.
/// </summary>
internal sealed class AccountGuessGuard(TimeProvider clock)
{
    /// <summary>Refused passwords an account may get within <see cref="Window"/>.</summary>
    public const int MaximumFailures = 10;

    /// <summary>How long failures are counted.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>How long an account stays locked on the website.</summary>
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    public const int MaximumTrackedEntries = 10_000;

    internal const string RateLimitLoginNameKey = "HNMO.RateLimit.LoginName";

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The guard of this web server.</summary>
    public static AccountGuessGuard Shared { get; } = new(TimeProvider.System);

    /// <summary>Gets the number of currently tracked entries (for diagnostics and tests).</summary>
    internal int TrackedCount => this._entries.Count;

    /// <summary>Whether the website refuses requests for the account now.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> while it's locked.</returns>
    public bool IsLocked(string loginName)
    {
        var key = loginName.Trim();
        if (!this._entries.TryGetValue(key, out var entry))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        if (entry.LockedUntil > now)
        {
            return true;
        }

        if (now - entry.WindowStart > Window)
        {
            this._entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
        }

        return false;
    }

    /// <summary>Counts a refused password for the account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> if the account is locked now.</returns>
    public bool RecordFailure(string loginName)
    {
        var now = clock.GetUtcNow();
        this.PruneIfNeeded(now);
        var entry = this._entries.AddOrUpdate(
            loginName.Trim(),
            _ => new Entry(now, 1, DateTimeOffset.MinValue),
            (_, old) =>
            {
                var fresh = now - old.WindowStart > Window ? new Entry(now, 0, old.LockedUntil) : old;
                var failures = fresh.Failures + 1;
                return fresh with { Failures = failures, LockedUntil = failures >= MaximumFailures ? now + LockTime : fresh.LockedUntil };
            });
        return entry.LockedUntil > now;
    }

    /// <summary>Forgets the account's failures after a right password.</summary>
    /// <param name="loginName">The login name.</param>
    public void RecordSuccess(string loginName)
    {
        var key = loginName.Trim();
        if (this._entries.TryGetValue(key, out var entry) && entry.LockedUntil <= clock.GetUtcNow())
        {
            this._entries.TryRemove(key, out _);
        }
    }

    private void PruneIfNeeded(DateTimeOffset now)
    {
        if (this._entries.Count < 1024)
        {
            return;
        }

        foreach (var (key, entry) in this._entries)
        {
            if (entry.LockedUntil <= now && now - entry.WindowStart > Window)
            {
                this._entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
            }
        }

        if (this._entries.Count >= MaximumTrackedEntries)
        {
            foreach (var key in this._entries.OrderBy(kv => kv.Value.WindowStart).Take(this._entries.Count - MaximumTrackedEntries + 128).Select(kv => kv.Key))
            {
                this._entries.TryRemove(key, out _);
            }
        }
    }

    internal static async Task InvokeWithBodyLimitAsync(
        HttpContext context,
        Func<Task> next,
        ILogger? logger = null,
        AccountGuessGuard? guard = null,
        Func<bool>? isShieldEnabled = null)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isPortalOrWebsite = path.StartsWith("/portal/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/website/", StringComparison.OrdinalIgnoreCase);
        var isStripeWebhook = path.Equals("/test-topup/stripe/webhook", StringComparison.OrdinalIgnoreCase);
        if (!HttpMethods.IsPost(context.Request.Method) || (!isPortalOrWebsite && !isStripeWebhook))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var maxBytes = WebsiteSessions.MaxBodyLengthFor(context.Request.Path);
        if (context.Request.ContentLength > maxBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        var originalBody = context.Request.Body;
        var originalLength = context.Request.ContentLength;
        using var bounded = await WebsiteSessions.ReadBoundedBodyAsync(context.Request, maxBytes, context.RequestAborted).ConfigureAwait(false);
        if (bounded is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        context.Request.Body = bounded;
        context.Request.ContentLength = bounded.Length;
        try
        {
            string? login = null;
            if (isPortalOrWebsite
                && bounded.Length <= 65_536
                && context.Request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                try
                {
                    using var document = await System.Text.Json.JsonDocument.ParseAsync(bounded, cancellationToken: context.RequestAborted).ConfigureAwait(false);
                    if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        foreach (var prop in document.RootElement.EnumerateObject())
                        {
                            if (prop.Name.Equals("loginName", StringComparison.OrdinalIgnoreCase)
                                && prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                login = prop.Value.GetString();
                                break;
                            }
                        }
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                    // Not ours to judge: the endpoint answers it.
                }

                bounded.Position = 0;
            }

            if (string.IsNullOrWhiteSpace(login))
            {
                await next().ConfigureAwait(false);
                return;
            }

            context.Items[RateLimitLoginNameKey] = login.Trim().ToLowerInvariant();

            var shieldActive = isShieldEnabled is not null
                ? isShieldEnabled()
                : BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield");
            if (!shieldActive)
            {
                await next().ConfigureAwait(false);
                return;
            }

            var activeGuard = guard ?? Shared;
            if (activeGuard.IsLocked(login))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.Response.WriteAsJsonAsync(
                    new
                    {
                        error = "locked",
                        message = "Too many wrong passwords for this account. Try again in 15 minutes.",
                        messageVi = "Nhập sai mật khẩu quá nhiều lần. Hãy thử lại sau 15 phút.",
                    },
                    context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await next().ConfigureAwait(false);
            if (context.Response.StatusCode == StatusCodes.Status401Unauthorized)
            {
                if (activeGuard.RecordFailure(login))
                {
                    logger?.LogWarning("Website requests for an account are locked for 15 minutes after too many wrong passwords.");
                }
            }
            else if (context.Response.StatusCode is >= 200 and < 300)
            {
                activeGuard.RecordSuccess(login);
            }
        }
        finally
        {
            context.Request.Body = originalBody;
            context.Request.ContentLength = originalLength;
        }
    }

    private sealed record Entry(DateTimeOffset WindowStart, int Failures, DateTimeOffset LockedUntil);
}
