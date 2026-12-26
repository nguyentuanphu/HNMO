// <copyright file="PhonePlayAddress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Text.Json;

/// <summary>An address with which a phone opens the web game of a server.</summary>
/// <param name="Kind"><c>home</c> for the same Wi-Fi, <c>tailscale</c> for phones in the host's private network.</param>
/// <param name="Url">The address.</param>
/// <param name="QrPng">The picture of its QR code, a PNG file.</param>
public sealed record PhonePlayAddress(string Kind, string Url, byte[] QrPng)
{
    private const int MaximumPictureBytes = 64 * 1024;

    /// <summary>Gets a value indicating whether the address needs Tailscale on the phone.</summary>
    public bool NeedsTailscale => this.Kind == "tailscale";

    /// <summary>Reads the addresses which a server tells to launchers. A server before 1.0.9 tells none.</summary>
    /// <param name="launcherInfo">The information for launchers.</param>
    /// <returns>The addresses.</returns>
    public static List<PhonePlayAddress> Read(JsonElement launcherInfo)
    {
        var result = new List<PhonePlayAddress>();
        if (launcherInfo.ValueKind != JsonValueKind.Object || !launcherInfo.TryGetProperty("phonePlay", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
                && kindElement.GetString() is "home" or "tailscale"
                && item.TryGetProperty("url", out var urlElement) && urlElement.ValueKind == JsonValueKind.String
                && Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var url)
                && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps) && !url.IsLoopback
                && item.TryGetProperty("qrPng", out var qr) && qr.ValueKind == JsonValueKind.String
                && qr.TryGetBytesFromBase64(out var png) && png.Length is > 0 and <= MaximumPictureBytes
                && result.TrueForAll(known => known.Kind != kindElement.GetString()))
            {
                result.Add(new(kindElement.GetString()!, url.AbsoluteUri, png));
            }
        }

        return result;
    }
}
