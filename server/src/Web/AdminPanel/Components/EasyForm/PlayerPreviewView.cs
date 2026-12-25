// <copyright file="PlayerPreviewView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.Globalization;

/// <summary>
/// For whom a <see cref="PlayerPreview"/> is drawn. The language is the one of the player, not the one of the panel.
/// </summary>
/// <param name="IsVietnamese">Whether the player reads Vietnamese; otherwise English.</param>
/// <param name="IsPhone">Whether the player looks at a phone.</param>
public sealed record PlayerPreviewView(bool IsVietnamese, bool IsPhone)
{
    /// <summary>Gets the player's language.</summary>
    public CultureInfo Culture => CultureInfo.GetCultureInfo(this.IsVietnamese ? "vi" : "en");

    /// <summary>Gets the text in the language of the player.</summary>
    /// <param name="en">English.</param>
    /// <param name="vi">Vietnamese.</param>
    /// <returns>The text.</returns>
    public string L(string en, string vi) => this.IsVietnamese ? vi : en;
}
