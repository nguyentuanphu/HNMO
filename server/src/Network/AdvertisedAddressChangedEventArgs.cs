// <copyright file="AdvertisedAddressChangedEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;

/// <summary>
/// The arguments of <see cref="ConfigurableIpResolver.AddressChanged"/>.
/// </summary>
/// <param name="OldAddress">The address which was advertised until now.</param>
/// <param name="NewAddress">The address found by the last lookup.</param>
public sealed record AdvertisedAddressChangedEventArgs(IPAddress OldAddress, IPAddress NewAddress);
