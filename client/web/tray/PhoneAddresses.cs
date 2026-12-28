// <copyright file="PhoneAddresses.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Text.Json;

/// <summary>The addresses with which a phone opens the web game, as the summary of HNMO tells them to the host window.</summary>
/// <param name="HomeUrl">The address in the home network; <c>null</c> without one.</param>
/// <param name="HomeQr">The picture of its QR code.</param>
/// <param name="TailscaleUrl">The address of Tailscale; <c>null</c> without Tailscale.</param>
/// <param name="TailscaleQr">The picture of its QR code.</param>
/// <param name="ShownToPlayers">Whether players are told the Tailscale address; <c>null</c>, if HNMO doesn't know the switch.</param>
internal sealed record PhoneAddresses(string? HomeUrl, byte[]? HomeQr, string? TailscaleUrl, byte[]? TailscaleQr, bool? ShownToPlayers, bool? PhonePlayAllowed = null, bool? TailscaleAllowed = null)
{
    /// <summary>No address.</summary>
    public static readonly PhoneAddresses None = new(null, null, null, null, null);

    /// <summary>Reads the addresses.</summary>
    /// <param name="summary">The summary of HNMO.</param>
    /// <returns>The addresses.</returns>
    public static PhoneAddresses Read(JsonElement summary)
    {
        var result = None;
        if (summary.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        if (summary.TryGetProperty("phonePlayAllowed", out var phoneAllowed) && phoneAllowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            result = result with { PhonePlayAllowed = phoneAllowed.GetBoolean() };
        }

        if (summary.TryGetProperty("tailscaleAllowed", out var tsAllowed) && tsAllowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            result = result with { TailscaleAllowed = tsAllowed.GetBoolean() };
        }

        if (summary.TryGetProperty("showTailscaleToPlayers", out var shown) && shown.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            result = result with { ShownToPlayers = shown.GetBoolean() };
        }

        if (summary.TryGetProperty("phonePlay", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("qrPng", out var qr) || qr.ValueKind != JsonValueKind.String || !qr.TryGetBytesFromBase64(out var png)
                    || !item.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                result = kind.GetString() switch
                {
                    "home" => result with { HomeUrl = url.GetString(), HomeQr = png },
                    "tailscale" => result with { TailscaleUrl = url.GetString(), TailscaleQr = png },
                    _ => result,
                };
            }
        }

        return result;
    }
}
