// <copyright file="CashShopBannerConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Turns the PNG or JPG file a host uploads into the cash shop's banner: a JPEG of 152 x 62 pixels below 64 KB, without the
/// file's other data (place, camera, comments). The file isn't trusted: its size is checked before memory is used for it, and
/// whatever is wrong with it ends in a <see cref="CashShopBannerRefusal"/>.
/// </summary>
public static class CashShopBannerConverter
{
    /// <summary>The largest file that may be uploaded, in bytes.</summary>
    public const int MaximumUploadBytes = 8 * 1024 * 1024;

    /// <summary>The most pixels a picture may have (6000 x 4000).</summary>
    public const int MaximumPixels = 24_000_000;

    private const int MaximumSide = 16_384;

    // One picture at a time: a progressive JPEG with the most pixels needs more than 200 MB while it is read.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Converts a file, away from the calling thread and one at a time.</summary>
    /// <param name="file">The uploaded file's bytes.</param>
    /// <param name="cancellationToken">The cancellation token (while waiting for another picture).</param>
    /// <returns>The banner's picture, or why there is none.</returns>
    public static async Task<(byte[]? Image, CashShopBannerRefusal Refusal)> ConvertAsync(byte[] file, CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Convert(file), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Converts a file.</summary>
    /// <param name="file">The uploaded file's bytes. Its name and type don't matter, only what is in it.</param>
    /// <returns>The banner's picture, or why there is none.</returns>
    public static (byte[]? Image, CashShopBannerRefusal Refusal) Convert(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length == 0)
        {
            return (null, CashShopBannerRefusal.Empty);
        }

        if (file.Length > MaximumUploadBytes)
        {
            return (null, CashShopBannerRefusal.FileTooLarge);
        }

        var isPng = file.AsSpan().StartsWith(CashShopBannerPng.Signature);
        if (!isPng && !file.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return (null, CashShopBannerRefusal.UnknownType);
        }

        try
        {
            var rows = (isPng ? CashShopBannerPng.Read(file) : CashShopBannerJpeg.Read(file)).ToRows();
            foreach (var quality in (ReadOnlySpan<int>)[92, 80, 60, 40])
            {
                var image = CashShopBannerJpeg.Write(rows, quality);
                if (CashShopBannerStore.IsBannerImage(image))
                {
                    return (image, CashShopBannerRefusal.None);
                }
            }

            return (null, CashShopBannerRefusal.Damaged);
        }
        catch (CashShopBannerRefusedException refused)
        {
            return (null, refused.Refusal);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or ThreadInterruptedException))
        {
            // The JPEG library answers some damaged files with an index or null error instead of its own one.
            return (null, CashShopBannerRefusal.Damaged);
        }
    }

    /// <summary>Checks the size of a picture before it is unpacked.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <exception cref="InvalidDataException">There are no pixels.</exception>
    /// <exception cref="CashShopBannerRefusedException">There are too many pixels.</exception>
    internal static void CheckSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException("The picture has no pixels.");
        }

        if (width > MaximumSide || height > MaximumSide || (long)width * height > MaximumPixels)
        {
            throw new CashShopBannerRefusedException(CashShopBannerRefusal.TooManyPixels);
        }
    }
}
