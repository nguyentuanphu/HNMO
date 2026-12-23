// <copyright file="HomeNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

/// <summary>Finds the address of this computer in the home network, which players in the same house use.</summary>
internal static class HomeNetwork
{
    // Private network programs: their address only works for people who joined the same private network.
    private static readonly string[] PrivateNetworkPrograms =
        ["tailscale", "zerotier", "radmin", "hamachi", "wireguard", "wintun", "openvpn", "tap-windows", "vpn", "nordlynx", "cloudflare warp", "netbird"];

    // Cards for virtual computers on this one; other computers can't reach them.
    private static readonly string[] VirtualCards = ["virtualbox", "vmware", "vethernet", "hyper-v virtual", "docker", "virbr", "podman"];

    /// <summary>Finds the address.</summary>
    /// <returns>The address; <c>null</c>, if this computer is in no home network.</returns>
    public static IPAddress? FindAddress()
    {
        try
        {
            return Choose(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(ReadCard));
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <summary>Chooses the address of the home network: the card which leads to the router, never a private network program.</summary>
    /// <param name="cards">The addresses of the network cards.</param>
    /// <returns>The address; <c>null</c>, if there is none.</returns>
    internal static IPAddress? Choose(IEnumerable<Card> cards)
        => cards.Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(c.Address)
                && !HNMO.Web.TailscaleHelper.IsTailscaleIpv4(c.Address)
                && !IsTunnel(c.Type)
                && !Names(c, PrivateNetworkPrograms))
            .OrderBy(c => Names(c, VirtualCards))
            .ThenBy(c => c.Address.GetAddressBytes() is [169, 254, ..])
            .ThenByDescending(c => c.HasRouter)
            .ThenByDescending(c => IsHomeRange(c.Address))
            .FirstOrDefault()?.Address;

    private static IEnumerable<Card> ReadCard(NetworkInterface card)
    {
        var properties = card.GetIPProperties();
        var hasRouter = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
        return properties.UnicastAddresses.Select(a => new Card(a.Address, $"{card.Name} {card.Description}", card.NetworkInterfaceType, hasRouter));
    }

    private static bool Names(Card card, string[] words) => words.Any(w => card.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static bool IsTunnel(NetworkInterfaceType type) => type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp;

    private static bool IsHomeRange(IPAddress address) => address.GetAddressBytes() is [192, 168, ..] or [10, ..] or [172, >= 16 and <= 31, ..];

    /// <summary>One address of a network card.</summary>
    /// <param name="Address">The address.</param>
    /// <param name="Name">The name and description of the card.</param>
    /// <param name="Type">The type of the card.</param>
    /// <param name="HasRouter">Whether the card leads to a router.</param>
    internal sealed record Card(IPAddress Address, string Name, NetworkInterfaceType Type, bool HasRouter);
}
