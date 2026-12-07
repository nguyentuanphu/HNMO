// <copyright file="WebsiteThemePicturesExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

/// <summary>Serves the website theme pictures on the admin host.</summary>
public static class WebsiteThemePicturesExtensions
{
    /// <summary>Serves the website's theme picture folder, and nothing else of the website, at <see cref="WebsiteThemePictures.RequestPath"/>.</summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IApplicationBuilder UseWebsiteThemePictures(this IApplicationBuilder app)
    {
        if (app.ApplicationServices.GetService<WebsiteThemePictures>()?.Directory is { } directory)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(directory),
                RequestPath = WebsiteThemePictures.RequestPath,
            });
        }

        return app;
    }
}
