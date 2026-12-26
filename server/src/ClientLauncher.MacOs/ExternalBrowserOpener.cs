// <copyright file="ExternalBrowserOpener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Diagnostics;

/// <summary>
/// Safely opens validated <c>https://</c> URLs in the user's default browser across macOS, Linux, and Windows.
/// </summary>
internal static class ExternalBrowserOpener
{
    /// <summary>
    /// Validates that <paramref name="rawUrl"/> is an absolute <c>https://</c> URI.
    /// </summary>
    /// <param name="rawUrl">Candidate URL string.</param>
    /// <param name="uri">Parsed URI when allowed; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if the URL uses <c>https</c>; otherwise <c>false</c>.</returns>
    public static bool IsAllowedUrl(string? rawUrl, out Uri? uri)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = null;
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>
    /// Opens an <c>https</c> URL in the OS default browser, returning <c>false</c> if the URL scheme is rejected.
    /// </summary>
    /// <param name="rawUrl">Candidate URL string.</param>
    /// <returns><c>true</c> if launched cleanly; otherwise <c>false</c>.</returns>
    public static bool TryOpen(string? rawUrl)
    {
        if (!IsAllowedUrl(rawUrl, out var uri) || uri is null)
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo { FileName = "/usr/bin/open", UseShellExecute = false };
                psi.ArgumentList.Add(uri.AbsoluteUri);
                using var proc = Process.Start(psi);
                return proc is not null;
            }

            if (OperatingSystem.IsLinux())
            {
                var psi = new ProcessStartInfo { FileName = "xdg-open", UseShellExecute = false };
                psi.ArgumentList.Add(uri.AbsoluteUri);
                using var proc = Process.Start(psi);
                return proc is not null;
            }

            using var winProc = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return winProc is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
