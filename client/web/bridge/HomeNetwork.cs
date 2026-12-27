// <copyright file="HomeNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using HNMO.Interfaces;

/// <summary>Finds the address of this computer in the home network, which players in the same house use.</summary>
internal static class HomeNetwork
{
    /// <summary>Finds the address.</summary>
    /// <returns>The address; <c>null</c>, if this computer is in no home network.</returns>
    public static IPAddress? FindAddress() => PhonePlayNetwork.FindHomeNetworkAddress();

    /// <summary>Chooses the address of the home network: the card which leads to the router, never a private network program.</summary>
    /// <param name="cards">The addresses of the network cards.</param>
    /// <returns>The address; <c>null</c>, if there is none.</returns>
    internal static IPAddress? Choose(IEnumerable<Card> cards) =>
        PhonePlayNetwork.ChooseHomeNetworkAddress(cards.Select(c => new PhonePlayNetwork.HomeNetworkCard(c.Address, c.Name, c.Type, c.HasRouter)));

    /// <summary>Reads the addresses of the cards which are on. One which can't be read doesn't lose the others.</summary>
    /// <param name="cards">The network cards.</param>
    /// <returns>Their addresses.</returns>
    internal static List<Card> ReadCards(IEnumerable<NetworkInterface> cards) =>
        PhonePlayNetwork.ReadHomeNetworkCards(cards)
            .Select(c => new Card(c.Address, c.Name, c.Type, c.HasRouter))
            .ToList();

    /// <summary>One address of a network card.</summary>
    /// <param name="Address">The address.</param>
    /// <param name="Name">The name and description of the card.</param>
    /// <param name="Type">The type of the card.</param>
    /// <param name="HasRouter">Whether the card leads to a router.</param>
    internal sealed record Card(IPAddress Address, string Name, NetworkInterfaceType Type, bool HasRouter);
}
