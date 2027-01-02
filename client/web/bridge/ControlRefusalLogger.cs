// <copyright file="ControlRefusalLogger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace HNMO.Web;

/// <summary>
/// Logs refused control API requests with at most one line per remote address and refusal reason per minute.
/// Writes only the refusal reason, request path, and remote address (never tokens, codes, headers, or query strings).
/// </summary>
internal sealed class ControlRefusalLogger
{
    /// <summary>Minimum interval between two logged refusals for the same address and reason.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private const int MaxTrackedKeys = 4096;

    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<(string Address, ControlAccessDenyReason Reason), long> _lastLoggedUtcMs = new();

    /// <summary>Initializes a new instance of the <see cref="ControlRefusalLogger"/> class.</summary>
    /// <param name="timeProvider">Optional clock override for tests.</param>
    public ControlRefusalLogger(TimeProvider? timeProvider = null)
    {
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Logs a refusal if no entry for the same address and reason was logged within <see cref="Window"/>.</summary>
    /// <param name="logger">Destination logger.</param>
    /// <param name="context">The refused HTTP request context.</param>
    /// <param name="reason">The structured denial reason.</param>
    /// <returns><see langword="true"/> if a warning was emitted; <see langword="false"/> if rate-limited.</returns>
    public bool LogRefusal(ILogger logger, HttpContext context, ControlAccessDenyReason reason)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(context);

        var address = ResolveAddress(context);
        var path = context.Request.Path.HasValue ? context.Request.Path.Value! : "/";
        var nowMs = this._timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var windowMs = (long)Window.TotalMilliseconds;
        var key = (address, reason);

        if (this._lastLoggedUtcMs.Count >= MaxTrackedKeys)
        {
            this.PruneExpired(nowMs, windowMs);
        }

        if (this._lastLoggedUtcMs.TryGetValue(key, out var lastMs) && nowMs - lastMs < windowMs)
        {
            return false;
        }

        if (this._lastLoggedUtcMs.TryGetValue(key, out var existingMs))
        {
            if (nowMs - existingMs < windowMs)
            {
                return false;
            }

            if (!this._lastLoggedUtcMs.TryUpdate(key, nowMs, existingMs))
            {
                return false;
            }
        }
        else if (!this._lastLoggedUtcMs.TryAdd(key, nowMs))
        {
            return false;
        }

        logger.LogWarning(
            "Control request refused: reason={Reason}, path={Path}, address={Address}.",
            reason,
            path,
            address);
        return true;
    }

    private static string ResolveAddress(HttpContext context)
    {
        if (context.Items.TryGetValue(ControlAccessPolicy.RawRemoteIpItemKey, out var rawObj) && rawObj is IPAddress rawIp)
        {
            return rawIp.ToString();
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private void PruneExpired(long nowMs, long windowMs)
    {
        foreach (var entry in this._lastLoggedUtcMs)
        {
            if (nowMs - entry.Value >= windowMs)
            {
                this._lastLoggedUtcMs.TryRemove(entry.Key, out _);
            }
        }
    }
}
