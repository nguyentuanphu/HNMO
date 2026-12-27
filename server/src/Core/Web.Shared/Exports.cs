// <copyright file="Exports.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Static script and stylesheet exports for <c>HNMO.Web.Shared</c>.</summary>
public static class Exports
{
    /// <summary>Gets the script paths to include in the host page.</summary>
    public static IReadOnlyList<string> Scripts { get; } =
    [
        "_content/BlazorInputFile/inputfile.js",
    ];

    /// <summary>Gets the script mappings to include in the host page.</summary>
    public static IReadOnlyList<string> ScriptMappings { get; } = [];

    /// <summary>Gets the ordered stylesheet paths to include in the host page.</summary>
    public static IReadOnlyList<string> Stylesheets { get; } =
    [
        "_content/HNMO.Web.Shared/css/app.css",
        "_content/HNMO.Web.Shared/css/bootstrap/bootstrap.min.css",
        "_content/HNMO.Web.Shared/css/open-iconic/font/css/open-iconic-bootstrap.min.css",
        "_content/HNMO.Web.Shared/css/typeahead.css",
        "_content/HNMO.Web.Shared/css/breadcrumb.css",
        "_content/HNMO.Web.Shared/css/modal.css",
        "_content/HNMO.Web.Shared/css/toast.css",
        "_content/HNMO.Web.Shared/css/loading-overlay.css",
        "_content/HNMO.Web.Shared/css/map-editor.css",
        "_content/HNMO.Web.Shared/css/terrain-editor.css",
        "_content/HNMO.Web.Shared/css/theme.css",
        "_content/HNMO.Web.Shared/css/dark-contrast.css",
    ];
}
