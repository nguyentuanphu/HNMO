// <copyright file="WebsiteThemePictures.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>
/// The pictures of the public website themes (<c>images/portal-themes/*.webp</c>), shown on the Website appearance
/// page (i117). They are not copied: the admin host serves the website's own folder under the same path the website
/// uses, and only that folder. A theme without its picture gets the colour preview instead.
/// </summary>
public sealed class WebsiteThemePictures
{
    /// <summary>The path of the pictures, on the website and on the admin host.</summary>
    public const string RequestPath = "/images/portal-themes";

    /// <summary>
    /// Initializes a new instance of the <see cref="WebsiteThemePictures"/> class.
    /// </summary>
    /// <param name="directory">The website's picture folder, or <c>null</c> when it wasn't found.</param>
    public WebsiteThemePictures(string? directory)
    {
        this.Directory = directory is not null && System.IO.Directory.Exists(directory) ? Path.GetFullPath(directory) : null;
    }

    /// <summary>Gets the website's picture folder, or <c>null</c> when it wasn't found.</summary>
    public string? Directory { get; }

    /// <summary>
    /// Gets the picture file of a theme, as in <c>client/web/public/website-themes.css</c> (<c>--theme-art</c>):
    /// Classic has no picture of its own and uses Ember's.
    /// </summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The file name.</returns>
    public static string FileName(WebsiteTheme theme) =>
        (theme == WebsiteTheme.Classic ? WebsiteTheme.Ember : theme).ToString().ToLowerInvariant() + ".webp";

    /// <summary>
    /// Finds the website's picture folder: the package's <c>web/&lt;WebRoot&gt;</c> next to the server folder, or
    /// <c>client/web/public</c> of the repository when run from the sources.
    /// </summary>
    /// <param name="baseDirectory">The folder of the server program.</param>
    /// <param name="currentDirectory">The current folder.</param>
    /// <param name="webRoot">The web root of the host settings (<see cref="HostSettings.WebRoot"/>).</param>
    /// <returns>The folder, or <c>null</c>.</returns>
    public static string? FindDirectory(string baseDirectory, string currentDirectory, string? webRoot)
    {
        var relative = Path.Combine("images", "portal-themes");
        var root = string.IsNullOrWhiteSpace(webRoot) ? "wwwroot" : webRoot;
        foreach (var start in new[] { baseDirectory, currentDirectory })
        {
            var packaged = Path.GetFullPath(Path.Combine(start, "..", "web", root, relative));
            if (System.IO.Directory.Exists(packaged))
            {
                return packaged;
            }
        }

        foreach (var start in new[] { currentDirectory, baseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "client", "web", "public", relative);
                if (System.IO.Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Finds the folder of this host.</summary>
    /// <returns>The pictures.</returns>
    public static WebsiteThemePictures Resolve()
    {
        string? webRoot = null;
        try
        {
            webRoot = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.WebRoot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Without readable host settings the default web root is used.
        }

        return new WebsiteThemePictures(FindDirectory(AppContext.BaseDirectory, System.IO.Directory.GetCurrentDirectory(), webRoot));
    }

    /// <summary>
    /// Gets the address of a theme's picture, relative to the admin panel's base (so it also works under the admin
    /// path of the public website), or <c>null</c> when the picture is missing.
    /// </summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The address, or <c>null</c>.</returns>
    public string? UrlFor(WebsiteTheme theme)
    {
        var fileName = FileName(theme);
        return this.Directory is { } directory && File.Exists(Path.Combine(directory, fileName))
            ? RequestPath.TrimStart('/') + "/" + fileName
            : null;
    }
}
