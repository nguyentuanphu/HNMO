// <copyright file="WebsiteThemePalette.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic.PlugIns;

/// <summary>
/// The colours and corner shape of one public website theme, for the preview on the Website appearance page (i117).
/// The values are those of <c>client/web/public/website-themes.css</c>; a test keeps the two the same.
/// </summary>
/// <param name="Theme">The theme.</param>
/// <param name="Background">The page background (<c>--bg</c>).</param>
/// <param name="Panel">The panels and header (<c>--panel</c>).</param>
/// <param name="Accent">The accent of titles and buttons (<c>--gold</c>).</param>
/// <param name="Text">The text (<c>--text</c>).</param>
/// <param name="Muted">The secondary text (<c>--muted</c>).</param>
/// <param name="Line">The borders (<c>--line</c>).</param>
/// <param name="Radius">The corner shape (<c>--theme-radius</c>).</param>
/// <param name="DescriptionEn">What the theme looks like, in English.</param>
/// <param name="DescriptionVi">What the theme looks like, in Vietnamese.</param>
public sealed record WebsiteThemePalette(
    WebsiteTheme Theme,
    string Background,
    string Panel,
    string Accent,
    string Text,
    string Muted,
    string Line,
    string Radius,
    string DescriptionEn,
    string DescriptionVi)
{
    /// <summary>Gets the six themes in the order of the setting.</summary>
    public static IReadOnlyList<WebsiteThemePalette> All { get; } =
    [
        new(WebsiteTheme.Classic, "#10120f", "#191c17", "#d9b773", "#ece9dd", "#9b9f92", "#35392d", "4px", "Dark, with gold titles. The original look.", "Tối, tiêu đề vàng. Giao diện gốc."),
        new(WebsiteTheme.Azure, "#091626", "#10253b", "#7bd8fa", "#edf6ff", "#afc5db", "#345570", "18px 4px", "Deep blue with ice-blue accents and rounded panels.", "Xanh đậm, điểm xanh băng và khung bo tròn."),
        new(WebsiteTheme.Ember, "#21100d", "#321b16", "#ffb17a", "#fff0e6", "#d4b0a2", "#754439", "3px", "Dark red with warm orange accents and big titles.", "Đỏ sẫm, điểm cam ấm và tiêu đề lớn."),
        new(WebsiteTheme.Jade, "#081d18", "#103329", "#d6c48b", "#e9fff2", "#a9ccbb", "#356650", "30px 4px", "Dark green with soft gold, centred and very rounded.", "Xanh lục đậm, vàng nhạt, căn giữa và bo tròn nhiều."),
        new(WebsiteTheme.Violet, "#170f27", "#291c40", "#d8b0ff", "#f7efff", "#c8b5de", "#644880", "3px 22px", "Night purple with lilac accents.", "Tím đêm với điểm tím nhạt."),
        new(WebsiteTheme.Parchment, "#f3ebd8", "#fff8e9", "#795015", "#302819", "#655844", "#b8a782", "2px", "Light, like old paper, with brown ink. The only light theme.", "Sáng như giấy cổ, chữ nâu. Giao diện sáng duy nhất."),
    ];

    /// <summary>Gets the id the website uses for the theme (<c>data-website-theme</c>).</summary>
    public string Id => this.Theme.ToString().ToLowerInvariant();

    /// <summary>Gets the localized theme name, as in the settings editor.</summary>
    public string Name => this.Theme switch
    {
        WebsiteTheme.Azure => WebsiteThemeLabels.Azure,
        WebsiteTheme.Ember => WebsiteThemeLabels.Ember,
        WebsiteTheme.Jade => WebsiteThemeLabels.Jade,
        WebsiteTheme.Violet => WebsiteThemeLabels.Violet,
        WebsiteTheme.Parchment => WebsiteThemeLabels.Parchment,
        _ => WebsiteThemeLabels.Classic,
    };

    /// <summary>Gets the localized description.</summary>
    public string Description =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? this.DescriptionVi : this.DescriptionEn;

    /// <summary>Gets the CSS custom properties of the preview.</summary>
    public string Style =>
        $"--wa-bg:{this.Background};--wa-panel:{this.Panel};--wa-accent:{this.Accent};--wa-text:{this.Text};--wa-muted:{this.Muted};--wa-line:{this.Line};--wa-radius:{this.Radius}";
}
