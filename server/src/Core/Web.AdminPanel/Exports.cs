// <copyright file="Exports.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

/// <summary>Static script and stylesheet exports for <c>HNMO.Web.AdminPanel</c>.</summary>
public static class Exports
{
    /// <summary>Gets the script paths exported by AdminPanel.</summary>
    public static IReadOnlyList<string> Scripts { get; } =
    [
        "_content/HNMO.Web.AdminPanel/js/auth.js",
        "_content/HNMO.Web.AdminPanel/js/clipboard.js",
    ];

    /// <summary>Gets the stylesheet paths exported by AdminPanel.</summary>
    public static IReadOnlyList<string> Stylesheets { get; } =
    [
        "_content/HNMO.Web.AdminPanel/HNMO.Web.AdminPanel.bundle.scp.css",
    ];
}
