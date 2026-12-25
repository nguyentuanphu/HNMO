// <copyright file="PageSave.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>For pages with several save buttons, which can't use <see cref="SaveBar"/>: makes a save one which can be undone.</summary>
internal static class PageSave
{
    /// <summary>Whatever the page writes until the result is disposed belongs to one save.</summary>
    /// <param name="services">The services.</param>
    /// <param name="navigation">Knows the page.</param>
    /// <returns>The end of the save, or <c>null</c> when saves aren't remembered.</returns>
    public static IDisposable? Begin(IServiceProvider services, NavigationManager navigation) =>
        services.GetService<PanelSaveHistory>()?.Begin(SettingsTools.PageOf(navigation));
}
