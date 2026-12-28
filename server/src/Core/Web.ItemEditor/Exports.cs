// <copyright file="Exports.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

/// <summary>Static stylesheet exports for <c>HNMO.Web.ItemEditor</c>.</summary>
public static class Exports
{
    /// <summary>Gets the stylesheet paths for the item editor components.</summary>
    public static IReadOnlyList<string> Stylesheets { get; } =
    [
        "_content/HNMO.Web.ItemEditor/HNMO.Web.ItemEditor.bundle.scp.css",
        "_content/HNMO.Web.ItemEditor/css/item-editor.css",
        "_content/HNMO.Web.ItemEditor/css/storage.css",
    ];
}
