// <copyright file="PageLanguage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>
/// Keeps the language of a page when something outside of it (a game server, another page) makes it draw again. Such an
/// event arrives on a thread with the program's language, so a Vietnamese page turned partly English.
/// </summary>
public sealed class PageLanguage
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

    /// <summary>Runs an action on the page's dispatcher, in the language the page was made with.</summary>
    /// <param name="invoke">The component's <c>InvokeAsync</c>.</param>
    /// <param name="action">The action.</param>
    /// <returns>The task.</returns>
    public Task InvokeAsync(Func<Action, Task> invoke, Action action) => invoke(() =>
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        Use(this._culture, this._uiCulture);
        try
        {
            action();
        }
        finally
        {
            Use(culture, uiCulture);
        }
    });

    /// <summary>Runs an action on the page's dispatcher, in the language the page was made with.</summary>
    /// <param name="invoke">The component's <c>InvokeAsync</c>.</param>
    /// <param name="action">The action.</param>
    /// <returns>The task.</returns>
    public Task InvokeAsync(Func<Func<Task>, Task> invoke, Func<Task> action) => invoke(async () =>
    {
        Use(this._culture, this._uiCulture);
        await action().ConfigureAwait(true);
    });

    private static void Use(CultureInfo culture, CultureInfo uiCulture)
    {
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = uiCulture;
    }
}
