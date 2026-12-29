using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

/// <summary>
/// Password guessing on the website, per account (audit 2.8): the per-visitor rate limit stops one address, not many
/// addresses trying one account. After <see cref="MaximumFailures"/> refused passwords for an account within
/// <see cref="Window"/>, the website's account requests for it are refused for <see cref="LockTime"/>. An address from which
/// the right password came lately is counted on its own, so guessing by others doesn't lock the owner of the account out.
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

    /// <summary>How long an address counts as one of the account's owner after the right password.</summary>
    public static readonly TimeSpan KnownAddressTime = TimeSpan.FromDays(30);

    internal const string RateLimitLoginNameKey = "HNMO.RateLimit.LoginName";

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _knownAddresses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The guard of this web server.</summary>
    public static AccountGuessGuard Shared { get; } = new(TimeProvider.System);

    /// <summary>Gets the number of currently tracked entries (for diagnostics and tests).</summary>
    internal int TrackedCount => this._entries.Count;

    /// <summary>Whether the website refuses requests for the account now.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="address">The address of the visitor, if it's known.</param>
    /// <returns><c>true</c> while it's locked.</returns>
    public bool IsLocked(string loginName, IPAddress? address = null)
    {
        var key = this.GetKey(loginName, address);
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
    /// <param name="address">The address of the visitor, if it's known.</param>
    /// <returns><c>true</c> if the account is locked now.</returns>
    public bool RecordFailure(string loginName, IPAddress? address = null)
    {
        var now = clock.GetUtcNow();
        this.PruneIfNeeded(now);
        var entry = this._entries.AddOrUpdate(
            this.GetKey(loginName, address),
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
    /// <param name="address">The address of the visitor, if it's known.</param>
    public void RecordSuccess(string loginName, IPAddress? address = null)
    {
        var key = this.GetKey(loginName, address);
        if (GetAddressKey(loginName, address) is { } addressKey)
        {
            this.PruneAddressesIfNeeded();
            this._knownAddresses[addressKey] = clock.GetUtcNow();
        }

        if (this._entries.TryGetValue(key, out var entry) && entry.LockedUntil <= clock.GetUtcNow())
        {
            this._entries.TryRemove(key, out _);
        }
    }

    private static string? GetAddressKey(string loginName, IPAddress? address)
        => address is null || IPAddress.IsLoopback(address) ? null : $"{loginName.Trim()}|{address}";

    private string GetKey(string loginName, IPAddress? address)
        => GetAddressKey(loginName, address) is { } addressKey
           && this._knownAddresses.TryGetValue(addressKey, out var since)
           && clock.GetUtcNow() - since <= KnownAddressTime
            ? addressKey
            : loginName.Trim();

    private void PruneAddressesIfNeeded()
    {
        if (this._knownAddresses.Count >= MaximumTrackedEntries)
        {
            foreach (var key in this._knownAddresses.OrderBy(known => known.Value).Take(MaximumTrackedEntries / 10).Select(known => known.Key))
            {
                this._knownAddresses.TryRemove(key, out _);
            }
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
        AccountGuessGuard? guard = null)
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

            // The protection of passwords is part of every server and doesn't depend on an add-on.
            var activeGuard = guard ?? Shared;
            var address = context.Connection.RemoteIpAddress;
            if (activeGuard.IsLocked(login, address))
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
                if (activeGuard.RecordFailure(login, address))
                {
                    logger?.LogWarning("Website requests for an account are locked for 15 minutes after too many wrong passwords.");
                }
            }
            else if (context.Response.StatusCode is >= 200 and < 300
                     && !path.StartsWith("/portal/google", StringComparison.OrdinalIgnoreCase))
            {
                // A sign-in with Google says nothing about the password of the login name in the request.
                activeGuard.RecordSuccess(login, address);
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
