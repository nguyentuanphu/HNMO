// <copyright file="ExternalBrowserOpener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Diagnostics;

/// <summary>
/// Safely opens validated <c>http://</c> / <c>https://</c> URLs in the user's default browser across macOS, Linux, and Windows.
/// </summary>
internal static class ExternalBrowserOpener
{
    /// <summary>
    /// Opens an <c>http</c> or <c>https</c> URL in the OS default browser, returning <c>false</c> if the URL scheme is rejected.
    /// </summary>
    /// <param name="rawUrl">Candidate URL string.</param>
    /// <returns><c>true</c> if launched cleanly; otherwise <c>false</c>.</returns>
    public static bool TryOpen(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo { FileName = "/usr/bin/open", UseShellExecute = false };
                psi.ArgumentList.Add(uri.AbsoluteUri);
                Process.Start(psi);
                return true;
            }

            if (OperatingSystem.IsLinux())
            {
                var psi = new ProcessStartInfo { FileName = "xdg-open", UseShellExecute = false };
                psi.ArgumentList.Add(uri.AbsoluteUri);
                Process.Start(psi);
                return true;
            }

            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
