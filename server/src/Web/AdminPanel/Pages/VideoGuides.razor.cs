// <copyright file="VideoGuides.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Models;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Backing code for <see cref="VideoGuides"/> (<c>/video-guides</c>).
/// </summary>
public partial class VideoGuides
{
    private string _query = string.Empty;
    private string _categoryId = "all";

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = default!;

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private IVideoGuideCatalogClient Client =>
        (this.ServiceProvider.GetService(typeof(IVideoGuideCatalogClient)) as IVideoGuideCatalogClient)
        ?? new VideoGuideCatalogClient();

    private IReadOnlyList<VideoGuideCategory> Categories => this.Client.GetCategories();

    private IReadOnlyList<VideoGuideEntry> FilteredGuides => this.Client.Search(this._query, this._categoryId);

    private static string L(string en, string vi) => IsVi ? vi : en;
}
