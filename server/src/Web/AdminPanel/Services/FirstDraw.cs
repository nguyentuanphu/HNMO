// <copyright file="FirstDraw.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Hands what a component loaded for the first draw of a page (on the server, before the page is live) to the same
/// component of the live page. Without it the live page starts empty and loads everything again: the menu fell back to
/// "Loading…" and the dashboard shrank and grew at every page load and season change.
/// </summary>
/// <remarks>
/// The values stay in this program's memory; the page only carries a random key, which works once and for a minute.
/// Without a key (or without the services, e.g. in a test) a component loads as before.
/// </remarks>
public sealed class FirstDraw
{
    /// <summary>How many values wait at most; the oldest make place for new ones.</summary>
    internal const int Capacity = 500;

    /// <summary>How long the values wait for the live page.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, (object Value, DateTimeOffset Expires)> _waiting = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="FirstDraw"/> class.</summary>
    /// <param name="clock">The clock; none: the system's.</param>
    public FirstDraw(TimeProvider? clock = null) => this._clock = clock ?? TimeProvider.System;

    /// <summary>Gets the number of waiting values.</summary>
    internal int Count => this._waiting.Count;

    /// <summary>Takes what the first draw loaded, if there is something for this component.</summary>
    /// <typeparam name="T">The kind of the values.</typeparam>
    /// <param name="services">The services of the component.</param>
    /// <param name="name">The component's name in the page.</param>
    /// <returns>The values, or <see langword="null"/>: load them.</returns>
    public static T? Take<T>(IServiceProvider services, string name)
        where T : class
        => services.GetService<FirstDraw>() is { } store
            && services.GetService<PersistentComponentState>() is { } page
            && page.TryTakeFromJson<string>(KeyOf(name), out var id)
                ? store.Take(id) as T
                : null;

    /// <summary>Keeps what a component loaded, when the first draw of the page is finished.</summary>
    /// <param name="services">The services of the component.</param>
    /// <param name="name">The component's name in the page.</param>
    /// <param name="values">Gets the values; <see langword="null"/> as long as they aren't complete.</param>
    /// <returns>The registration, to dispose with the component; none without the services.</returns>
    public static IDisposable? Keep(IServiceProvider services, string name, Func<object?> values)
    {
        if (services.GetService<FirstDraw>() is not { } store || services.GetService<PersistentComponentState>() is not { } page)
        {
            return null;
        }

        return page.RegisterOnPersisting(
            () =>
            {
                if (values() is { } loaded)
                {
                    page.PersistAsJson(KeyOf(name), store.Put(loaded));
                }

                return Task.CompletedTask;
            },
            RenderMode.InteractiveServer);
    }

    /// <summary>Lets values wait for the live page.</summary>
    /// <param name="value">The values.</param>
    /// <returns>The key, which works once.</returns>
    internal string Put(object value)
    {
        var now = this._clock.GetUtcNow();
        foreach (var (key, waiting) in this._waiting)
        {
            if (waiting.Expires < now)
            {
                this._waiting.TryRemove(key, out _);
            }
        }

        while (this._waiting.Count >= Capacity && this._waiting.MinBy(w => w.Value.Expires).Key is { } oldest)
        {
            this._waiting.TryRemove(oldest, out _);
        }

        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        this._waiting[id] = (value, now + Lifetime);
        return id;
    }

    /// <summary>Takes waiting values.</summary>
    /// <param name="id">The key.</param>
    /// <returns>The values; <see langword="null"/> when the key is unknown, used or too old.</returns>
    internal object? Take(string? id)
        => !string.IsNullOrEmpty(id) && this._waiting.TryRemove(id, out var found) && found.Expires >= this._clock.GetUtcNow()
            ? found.Value
            : null;

    private static string KeyOf(string name) => "first-draw-" + name;
}
