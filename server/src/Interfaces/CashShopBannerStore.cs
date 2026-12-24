// <copyright file="CashShopBannerStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

/// <summary>The host's cash shop banner.</summary>
/// <param name="Image">The picture: a JPEG of <see cref="CashShopBannerStore.Width"/> x <see cref="CashShopBannerStore.Height"/>.</param>
/// <param name="LinkPath">A path on the host's own website, or empty for no link.</param>
public sealed record CashShopBanner(byte[] Image, string LinkPath)
{
    /// <summary>Gets the version of the picture (a part of its hash): a new picture has a new address, so no client shows an old one.</summary>
    public string Version { get; } = Convert.ToHexStringLower(SHA256.HashData(Image))[..16];
}

/// <summary>
/// Keeps the host's cash shop banner in <c>save/brand/cash-shop-banner.json</c>, next to the host settings which the launcher
/// and the servers of all seasons share. Picture and link are in one file that is replaced as a whole: a reader sees the old
/// banner or the new one, and a write that fails leaves the old one.
/// </summary>
public static class CashShopBannerStore
{
    /// <summary>The width of the banner's place in the shop, in pixels.</summary>
    public const int Width = 152;

    /// <summary>The height of the banner's place in the shop, in pixels.</summary>
    public const int Height = 62;

    /// <summary>The largest picture the clients accept, in bytes (it must be smaller than 64 KB).</summary>
    public const int MaximumImageBytes = (64 * 1024) - 1;

    /// <summary>The file's name inside <c>save/brand</c>.</summary>
    public const string FileName = "cash-shop-banner.json";

    private const int MaximumFileBytes = 128 * 1024;
    private const int ReadAttempts = 5;

    // A virus scanner can hold a file just written for more than half a second; the admin rather waits than sees an error.
    private const int WriteAttempts = 10;

    /// <summary>Reads the banner.</summary>
    /// <param name="settingsPathOrBaseDirectory">The host settings file, the <c>save</c> folder or the folder that holds it.</param>
    /// <returns>The banner, or null when there is none or the file isn't valid.</returns>
    public static CashShopBanner? Load(string settingsPathOrBaseDirectory)
    {
        try
        {
            // While a new banner takes the file's place, Windows can refuse to open it for a moment: that isn't "no banner".
            using var stream = Retry(() => new FileStream(FilePath(settingsPathOrBaseDirectory), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), ReadAttempts);
            if (stream.Length is 0 or > MaximumFileBytes)
            {
                return null;
            }

            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("image", out var image)
                || image.ValueKind != JsonValueKind.String
                || !image.TryGetBytesFromBase64(out var bytes)
                || !IsBannerImage(bytes))
            {
                return null;
            }

            var link = root.TryGetProperty("linkPath", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return new CashShopBanner(bytes, CashShopBannerLink.ReadStored(link));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Saves the banner. When it fails, the banner saved before stays.</summary>
    /// <param name="settingsPathOrBaseDirectory">The host settings file, the <c>save</c> folder or the folder that holds it.</param>
    /// <param name="banner">The banner; its picture must pass <see cref="IsBannerImage"/> and its link come from <see cref="CashShopBannerLink.TryParse"/>.</param>
    /// <exception cref="ArgumentException">The picture or the link isn't valid.</exception>
    /// <exception cref="IOException">The file can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public static void Save(string settingsPathOrBaseDirectory, CashShopBanner banner)
    {
        ArgumentNullException.ThrowIfNull(banner);
        if (!IsBannerImage(banner.Image) || CashShopBannerLink.ReadStored(banner.LinkPath) != banner.LinkPath)
        {
            throw new ArgumentException("The banner's picture or link isn't valid.", nameof(banner));
        }

        var path = FilePath(settingsPathOrBaseDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // The name ends with .tmp: backups leave such files out.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteString("linkPath", banner.LinkPath);
                    writer.WriteBase64String("image", banner.Image);
                    writer.WriteEndObject();
                }

                stream.Flush(flushToDisk: true);
            }

            Retry(() => File.Move(temporary, path, overwrite: true));
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A left over temporary file does no harm.
            }
        }
    }

    /// <summary>Removes the banner: the shop shows the game's own one again.</summary>
    /// <param name="settingsPathOrBaseDirectory">The host settings file, the <c>save</c> folder or the folder that holds it.</param>
    /// <exception cref="IOException">The file can't be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be deleted.</exception>
    public static void Delete(string settingsPathOrBaseDirectory)
    {
        var path = FilePath(settingsPathOrBaseDirectory);
        if (File.Exists(path))
        {
            Retry(() => File.Delete(path));
        }
    }

    /// <summary>Whether bytes are a picture the clients can show as the banner: a JPEG of the right size below 64 KB.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns><c>true</c> when they are.</returns>
    public static bool IsBannerImage(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 4 or > MaximumImageBytes || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return false;
        }

        // Every segment up to the frame header (SOF0, baseline) has a marker and a length.
        var position = 2;
        while (position + 4 <= bytes.Length && bytes[position] == 0xFF)
        {
            var marker = bytes[position + 1];
            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 2)..]);
            if (marker == 0xC0)
            {
                return position + 9 <= bytes.Length
                    && BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 5)..]) == Height
                    && BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 7)..]) == Width;
            }

            if (length < 2 || marker is 0xDA or 0xD9)
            {
                return false;
            }

            position += 2 + length;
        }

        return false;
    }

    private static string FilePath(string settingsPathOrBaseDirectory) =>
        Path.Combine(HostBrandLogoProcessor.ResolveBrandDirectory(settingsPathOrBaseDirectory), FileName);

    private static void Retry(Action action) => Retry(() =>
    {
        action();
        return true;
    }, WriteAttempts);

    // On Windows a virus scanner, a reader or a writer can hold the file for a moment. A file that isn't there is an answer.
    private static T Retry<T>(Func<T> action, int attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (attempt < attempts
                && ex is IOException or UnauthorizedAccessException
                && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(40 * attempt);
            }
        }
    }
}
