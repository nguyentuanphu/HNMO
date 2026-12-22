// <copyright file="CashShopBannerRefusedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Why an uploaded banner can't be used.</summary>
public enum CashShopBannerRefusal
{
    /// <summary>It can be used.</summary>
    None,

    /// <summary>The file is empty.</summary>
    Empty,

    /// <summary>The file is larger than <see cref="CashShopBannerConverter.MaximumUploadBytes"/>.</summary>
    FileTooLarge,

    /// <summary>The file is neither a PNG nor a JPEG.</summary>
    UnknownType,

    /// <summary>The picture has more pixels than <see cref="CashShopBannerConverter.MaximumPixels"/>.</summary>
    TooManyPixels,

    /// <summary>A JPEG in the colours of a printer (CMYK).</summary>
    Cmyk,

    /// <summary>The file is damaged or not complete.</summary>
    Damaged,
}

/// <summary>Stops the reading of a picture which is fine but can't be used.</summary>
/// <param name="refusal">Why.</param>
internal sealed class CashShopBannerRefusedException(CashShopBannerRefusal refusal) : Exception(refusal.ToString())
{
    /// <summary>Gets why the picture can't be used.</summary>
    public CashShopBannerRefusal Refusal { get; } = refusal;
}
