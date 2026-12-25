// <copyright file="CashShopBannerLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

/// <summary>
/// The link of the host's cash shop banner: empty (the default), or a path on the host's own website. Only the path is
/// kept, and the clients put their own website's address in front of it, so a banner can never lead anywhere else.
/// The same check runs when the admin saves the link, when the stored file is read and when the bridge passes it on.
/// </summary>
public static class CashShopBannerLink
{
    /// <summary>The longest link that is kept.</summary>
    public const int MaximumLength = 512;

    private const string PlaceholderOrigin = "https://host.invalid";

    /// <summary>Checks what the admin typed: nothing, a path like <c>/topup.html</c>, or a full address of the host's own website.</summary>
    /// <param name="input">The text.</param>
    /// <param name="settings">The host settings with the website's public address and port; null when there are none.</param>
    /// <param name="path">The path to keep; empty for no link.</param>
    /// <returns><c>true</c> when the link may be used.</returns>
    public static bool TryParse(string? input, HostSettings? settings, out string path)
    {
        path = string.Empty;
        var text = input?.Trim(' ') ?? string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        if (!HasOnlySafeCharacters(text))
        {
            return false;
        }

        if (text[0] == '/')
        {
            return TryNormalizePath(text, out path);
        }

        // A full address: "http(s)://", then the host's own name, without a user name in front of it.
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return false;
        }

        var scheme = text[..schemeEnd];
        var afterScheme = text[(schemeEnd + 3)..];
        var authorityEnd = afterScheme.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd < 0 ? afterScheme : afterScheme[..authorityEnd];
        if (!(scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            || authority.Length == 0
            || authority.Contains('@')
            || !Uri.TryCreate(text, UriKind.Absolute, out var address)
            || !IsOwnWebsite(address, settings))
        {
            return false;
        }

        return TryNormalizePath(address.PathAndQuery + address.Fragment, out path);
    }

    /// <summary>Checks a stored or forwarded path. It must already have the form <see cref="TryParse"/> gives.</summary>
    /// <param name="stored">The path from the file or the server's answer.</param>
    /// <returns>The path, or an empty text when it isn't a path on the host's own website.</returns>
    public static string ReadStored(string? stored) =>
        !string.IsNullOrEmpty(stored) && HasOnlySafeCharacters(stored) && TryNormalizePath(stored, out var path) ? path : string.Empty;

    private static bool HasOnlySafeCharacters(string text) =>
        text.Length <= MaximumLength
        && !text.Any(c => char.IsControl(c) || c == '\\' || char.IsSurrogate(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c));

    private static bool TryNormalizePath(string text, out string path)
    {
        path = string.Empty;
        if (!TryResolve(text, out var once) || !TryResolve(once, out var twice) || once != twice)
        {
            return false;
        }

        path = once;
        return true;
    }

    // Resolves "." and ".." and escapes what needs it. "//name" (also after resolving, as in "/.//name") would be another website.
    private static bool TryResolve(string text, out string resolved)
    {
        resolved = string.Empty;
        if (text.Length == 0
            || text[0] != '/'
            || text.StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(PlaceholderOrigin + text, UriKind.Absolute, out var uri)
            || uri.GetLeftPart(UriPartial.Authority) != PlaceholderOrigin
            || uri.AbsolutePath.StartsWith("//", StringComparison.Ordinal)
            || HasEscapedSeparator(uri.AbsolutePath))
        {
            return false;
        }

        resolved = uri.PathAndQuery + uri.Fragment;
        return resolved.Length <= MaximumLength;
    }

    // An escaped slash, backslash or control character in the path: some servers unescape it before they redirect.
    private static bool HasEscapedSeparator(string path)
    {
        for (var i = path.IndexOf('%'); i >= 0 && i + 2 < path.Length; i = path.IndexOf('%', i + 1))
        {
            if (byte.TryParse(path.AsSpan(i + 1, 2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && (value < 0x20 || value is 0x7F or (byte)'/' or (byte)'\\'))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOwnWebsite(Uri address, HostSettings? settings)
    {
        if (settings is null || ParsePublicAddress(settings.PublicAddress) is not { } own)
        {
            return false;
        }

        var sameName = address.IdnHost.Equals(own.IdnHost, StringComparison.OrdinalIgnoreCase)
            || (address.IsLoopback && own.IsLoopback);
        var ports = new HashSet<int> { 80, 443, own.Port, settings.WebPort };
        return sameName && ports.Contains(address.Port);
    }

    private static Uri? ParsePublicAddress(string? publicAddress)
    {
        var text = publicAddress?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            var isBareIpV6 = text[0] != '[' && IPAddress.TryParse(text, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
            text = isBareIpV6 ? $"https://[{text}]" : $"https://{text}";
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.Host.Length > 0
                ? uri
                : null;
    }
}
