// <copyright file="SteadyPageEvents.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using Bunit.Rendering;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Events on a page which renders again by itself, e.g. because it asks for the state of the seasons. An element found just before
/// such a render has no handler any more; the event wasn't delivered then, so the element is looked up again. When the test looks
/// at the page in the very moment of a render, the renderer can also keep the elements of before until the next render, so a page
/// which is quiet afterwards would never have a handler again. That's why it's rendered once more before the next try.
/// </summary>
internal static class SteadyPageEvents
{
    /// <summary>Long enough for a busy computer; a steady page needs one try.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>Changes the value of an element and waits for its handler.</summary>
    /// <typeparam name="TComponent">The type of the page.</typeparam>
    /// <param name="page">The page.</param>
    /// <param name="selector">The selector of the element.</param>
    /// <param name="value">The new value.</param>
    /// <returns>The task.</returns>
    public static Task ChangeWhenSteadyAsync<TComponent>(this IRenderedComponent<TComponent> page, string selector, object value)
        where TComponent : IComponent
        => WhenSteadyAsync(page, () => page.InvokeAsync(() => page.Find(selector).ChangeAsync(new ChangeEventArgs { Value = value })));

    /// <summary>Clicks an element and waits for its handler.</summary>
    /// <typeparam name="TComponent">The type of the page.</typeparam>
    /// <param name="page">The page.</param>
    /// <param name="selector">The selector of the element.</param>
    /// <returns>The task.</returns>
    public static Task ClickWhenSteadyAsync<TComponent>(this IRenderedComponent<TComponent> page, string selector)
        where TComponent : IComponent
        => WhenSteadyAsync(page, () => page.InvokeAsync(() => page.Find(selector).ClickAsync(new())));

    private static async Task WhenSteadyAsync<TComponent>(IRenderedComponent<TComponent> page, Func<Task> action)
        where TComponent : IComponent
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                await action().ConfigureAwait(false);
                return;
            }
            catch (UnknownEventHandlerIdException) when (watch.Elapsed < Limit)
            {
                await Task.Delay(20).ConfigureAwait(false);
                page.Render();
            }
        }
    }
}
