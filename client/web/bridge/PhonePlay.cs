// <copyright file="PhonePlay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using QRCoder;

/// <summary>
/// The addresses with which a phone opens the web game: the one of the home network, and the one of Tailscale. The windows of the
/// host and the launcher of the players show them with a QR code.
/// </summary>
internal static class PhonePlay
{
    /// <summary>The address for phones in the same home network.</summary>
    internal const string Home = "home";

    /// <summary>The address for phones which joined the host's private network.</summary>
    internal const string Tailscale = "tailscale";

    /// <summary>The name of the list in the information for launchers.</summary>
    internal const string JsonName = "phonePlay";

    /// <summary>Finds the addresses of this computer. They change rarely and are slow to read, so they are kept for a minute.</summary>
    /// <param name="webPort">The port of the web game.</param>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The addresses; none, if this host doesn't have the function.</returns>
    internal static IReadOnlyList<PhoneAddress> ForHost(int webPort, string saveDirectory)
        => HostWindowSupport.Cached(
            $"phone-play|{webPort}|{saveDirectory}",
            TimeSpan.FromSeconds(60),
            () => SavedHostRules.IsAllowed(HostFeatureKeys.PhonePlay, saveDirectory)
                ? Create(webPort, HomeNetwork.FindAddress()?.ToString(), ControlEndpoints.FindTailscaleAddress(saveDirectory))
                : []);

    /// <summary>Creates the list.</summary>
    /// <param name="webPort">The port of the web game.</param>
    /// <param name="homeAddress">The address in the home network, if there is one.</param>
    /// <param name="tailscaleAddress">The address of Tailscale, if there is one.</param>
    /// <returns>The addresses.</returns>
    internal static IReadOnlyList<PhoneAddress> Create(int webPort, string? homeAddress, string? tailscaleAddress)
    {
        var result = new List<PhoneAddress>(2);
        Add(Home, homeAddress);
        Add(Tailscale, tailscaleAddress);
        return result;

        void Add(string kind, string? address)
        {
            // A phone which opens "localhost" looks for the game on itself.
            if (IPAddress.TryParse(address, out var ip) && !IPAddress.IsLoopback(ip))
            {
                var url = $"http://{ip}{(webPort == 80 ? string.Empty : ":" + webPort)}/";
                result.Add(new(kind, url, Convert.ToBase64String(DrawQr(url))));
            }
        }
    }

    /// <summary>Chooses what a player is told.</summary>
    /// <param name="addresses">The addresses of this computer.</param>
    /// <param name="isInHomeNetwork">Whether the player asks from the home network of this computer.</param>
    /// <param name="showTailscale">Whether the host shows the Tailscale address to players.</param>
    /// <returns>The addresses for this player.</returns>
    internal static IEnumerable<PhoneAddress> ForPlayer(IEnumerable<PhoneAddress> addresses, bool isInHomeNetwork, bool showTailscale)
        => addresses.Where(address => address.Kind == Tailscale ? showTailscale : isInHomeNetwork);

    /// <summary>
    /// Returns whether the request comes from the home network of this computer or from this computer. A tunnel or proxy makes
    /// everybody look so; it leaves its marks, and then nobody counts.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns><c>true</c>, if a phone beside the player reaches the home address.</returns>
    internal static bool IsInHomeNetwork(HttpContext context)
        => context.Connection.RemoteIpAddress is { } address
            && !HostOnly.HasForwardingHeaders(context)
            && HostSettingsValidator.IsPrivateOrLoopbackAddress(address)
            && !HostSettingsValidator.IsTailscaleIpv4(address);

    /// <summary>Writes the addresses for this player into the information for launchers.</summary>
    /// <param name="launcherInfo">The information.</param>
    /// <param name="context">The request.</param>
    /// <param name="webPort">The port of the web game.</param>
    /// <param name="settingsPath">The settings file of the host.</param>
    internal static void AddTo(JsonObject launcherInfo, HttpContext context, int webPort, string settingsPath)
    {
        var saveDirectory = Path.GetDirectoryName(settingsPath);
        launcherInfo.Remove(JsonName);
        if (string.IsNullOrEmpty(saveDirectory) || webPort is < 1 or > 65535)
        {
            return;
        }

        // The website draws a code of its own address by itself; it asks here whether this host has the function.
        launcherInfo["phonePlayAllowed"] = SavedHostRules.IsAllowed(HostFeatureKeys.PhonePlay, saveDirectory);
        var showTailscale = LiveHostSettings.Read(settingsPath).Settings?.ShowTailscaleToPlayers is true;
        var list = new JsonArray();
        foreach (var address in ForPlayer(ForHost(webPort, saveDirectory), IsInHomeNetwork(context), showTailscale))
        {
            list.Add((JsonNode)new JsonObject { ["kind"] = address.Kind, ["url"] = address.Url, ["qrPng"] = address.QrPng });
        }

        if (list.Count > 0)
        {
            launcherInfo[JsonName] = list;
        }
    }

    private static byte[] DrawQr(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(8);
    }

    /// <summary>An address for phones.</summary>
    /// <param name="Kind"><see cref="Home"/> or <see cref="Tailscale"/>.</param>
    /// <param name="Url">The address.</param>
    /// <param name="QrPng">The picture of the QR code, a PNG file as Base64.</param>
    internal sealed record PhoneAddress(string Kind, string Url, string QrPng);
}
