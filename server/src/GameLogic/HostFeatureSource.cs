// <copyright file="HostFeatureSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Integrity;

/// <summary>
/// The functions of this host in force: what a host without a linked account has, and what the hub switched. Without a
/// provider (tests, the demo) nothing is held back; the server sets it when it starts.
/// </summary>
public static class HostFeatureSource
{
    /// <summary>The start of the id <see cref="IHubFeatureGate.ResolveRouteFeatureId"/> gives for a page closed by these rules.</summary>
    public const string IdPrefix = "host:";

    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(5);
    private static readonly Lock Sync = new();
    private static Func<DateTimeOffset, HostFeatureRules>? _provider;
    private static HostFeatureRules? _rules;
    private static string? _signature;
    private static long _readAt;

    /// <summary>Sets where the rules come from.</summary>
    /// <param name="provider">Gives the rules for a time; <c>null</c>: nothing is held back.</param>
    public static void Use(Func<DateTimeOffset, HostFeatureRules>? provider)
    {
        lock (Sync)
        {
            _provider = provider;
            _rules = null;
            _signature = null;
        }

        HubFeatureGate.Default.NotifyChanged();
    }

    /// <summary>Clears cached rules so the next read reflects a newly linked account or updated policy without a restart.</summary>
    public static void Invalidate()
    {
        lock (Sync)
        {
            _rules = null;
            _signature = null;
        }

        HubFeatureGate.Default.NotifyChanged();
    }

    /// <summary>Gets the rules in force.</summary>
    /// <param name="nowUtc">The time to ask for; <c>null</c>: now.</param>
    /// <returns>The rules; <c>null</c> when nothing is held back.</returns>
    public static HostFeatureRules? Current(DateTime? nowUtc = null)
    {
        var provider = Volatile.Read(ref _provider);
        if (provider is null)
        {
            return null;
        }

        if (nowUtc is { } asked)
        {
            return provider(new DateTimeOffset(DateTime.SpecifyKind(asked, DateTimeKind.Utc)));
        }

        lock (Sync)
        {
            if (_rules is { } known && Environment.TickCount64 - _readAt < CacheTime.TotalMilliseconds)
            {
                return known;
            }
        }

        // Read outside of the lock: the provider takes the lock of the hub's state.
        var rules = provider(DateTimeOffset.UtcNow);
        var signature = SignatureOf(rules);
        bool isChanged;
        lock (Sync)
        {
            if (!ReferenceEquals(provider, _provider))
            {
                return rules;
            }

            isChanged = _signature is not null && _signature != signature;
            (_rules, _signature, _readAt) = (rules, signature, Environment.TickCount64);
        }

        if (isChanged)
        {
            // The notice time ended, or the host linked an account: the plug-ins follow. Not on the asking thread, which may hold a lock.
            _ = Task.Run(HubFeatureGate.Default.NotifyChanged);
        }

        return rules;
    }

    /// <summary>Whether this host has a function.</summary>
    /// <param name="key">One of <see cref="HostFeatureKeys"/>.</param>
    /// <returns><c>true</c>, if it isn't held back.</returns>
    public static bool IsAllowed(string key) => Current()?.IsAllowed(key) ?? true;

    private static string SignatureOf(HostFeatureRules rules)
        => $"{rules.PlayerLimit}|{rules.BotLimit}|{string.Join(',', HostFeatureRules.All.Where(f => rules.IsAllowed(f.Key)).Select(f => f.Key))}";
}
