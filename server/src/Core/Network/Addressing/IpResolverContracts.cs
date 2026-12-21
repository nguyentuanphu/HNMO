// <copyright file="IpResolverContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.ComponentModel.DataAnnotations;
using System.Net;
using HNMO.Network.Properties;

/// <summary>
/// Resolves an advertised IPv4 address for ConnectServer and GameServer endpoints.
/// </summary>
public interface IIpAddressResolver
{
    /// <summary>Resolves the IPv4 address to advertise to clients.</summary>
    /// <returns>The resolved IPv4 address.</returns>
    ValueTask<IPAddress> ResolveIPv4Async();
}

/// <summary>
/// Supported advertised-address resolution modes.
/// </summary>
public enum IpResolverType
{
    /// <summary>Selects <see cref="Loopback"/> in Development, <see cref="Public"/> otherwise.</summary>
    [Display(Name = nameof(Resources.IpResolverType_Auto_Name), Description = nameof(Resources.IpResolverType_Auto_Description), ResourceType = typeof(Resources))]
    Auto = 0,

    /// <summary>Discovers public IPv4 address via ordered HTTPS endpoints.</summary>
    [Display(Name = nameof(Resources.IpResolverType_Public_Name), Description = nameof(Resources.IpResolverType_Public_Description), ResourceType = typeof(Resources))]
    Public = 1,

    /// <summary>Uses a private local interface IPv4 address.</summary>
    [Display(Name = nameof(Resources.IpResolverType_Local_Name), Description = nameof(Resources.IpResolverType_Local_Description), ResourceType = typeof(Resources))]
    Local = 2,

    /// <summary>Advertises <c>127.0.0.1</c>.</summary>
    [Display(Name = nameof(Resources.IpResolverType_Loopback_Name), Description = nameof(Resources.IpResolverType_Loopback_Description), ResourceType = typeof(Resources))]
    Loopback = 3,

    /// <summary>Uses an explicit IPv4 literal or DNS host name.</summary>
    [Display(Name = nameof(Resources.IpResolverType_Custom_Name), Description = nameof(Resources.IpResolverType_Custom_Description), ResourceType = typeof(Resources))]
    Custom = 4,
}

/// <summary>
/// Event payload raised when the resolved advertised IPv4 address changes.
/// </summary>
/// <param name="OldAddress">Previous advertised address.</param>
/// <param name="NewAddress">Updated advertised address.</param>
public sealed record AdvertisedAddressChangedEventArgs(IPAddress OldAddress, IPAddress NewAddress);
