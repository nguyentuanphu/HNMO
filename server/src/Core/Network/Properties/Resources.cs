// <copyright file="Resources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Properties;

using System.Globalization;
using System.Resources;

/// <summary>
/// Strongly-typed EN/VI resource accessor for network resolver metadata.
/// </summary>
public static class Resources
{
    private static readonly ResourceManager Manager = new("HNMO.Network.Properties.Resources", typeof(Resources).Assembly);

    /// <summary>Gets the underlying <see cref="System.Resources.ResourceManager"/>.</summary>
    public static ResourceManager ResourceManager => Manager;

    /// <summary>Gets or sets the culture override used when fetching strings.</summary>
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the localized name for <c>Auto</c> resolver mode.</summary>
    public static string IpResolverType_Auto_Name => Get("IpResolverType_Auto_Name");

    /// <summary>Gets the localized description for <c>Auto</c> resolver mode.</summary>
    public static string IpResolverType_Auto_Description => Get("IpResolverType_Auto_Description");

    /// <summary>Gets the localized name for <c>Public</c> resolver mode.</summary>
    public static string IpResolverType_Public_Name => Get("IpResolverType_Public_Name");

    /// <summary>Gets the localized description for <c>Public</c> resolver mode.</summary>
    public static string IpResolverType_Public_Description => Get("IpResolverType_Public_Description");

    /// <summary>Gets the localized name for <c>Local</c> resolver mode.</summary>
    public static string IpResolverType_Local_Name => Get("IpResolverType_Local_Name");

    /// <summary>Gets the localized description for <c>Local</c> resolver mode.</summary>
    public static string IpResolverType_Local_Description => Get("IpResolverType_Local_Description");

    /// <summary>Gets the localized name for <c>Loopback</c> resolver mode.</summary>
    public static string IpResolverType_Loopback_Name => Get("IpResolverType_Loopback_Name");

    /// <summary>Gets the localized description for <c>Loopback</c> resolver mode.</summary>
    public static string IpResolverType_Loopback_Description => Get("IpResolverType_Loopback_Description");

    /// <summary>Gets the localized name for <c>Custom</c> resolver mode.</summary>
    public static string IpResolverType_Custom_Name => Get("IpResolverType_Custom_Name");

    /// <summary>Gets the localized description for <c>Custom</c> resolver mode.</summary>
    public static string IpResolverType_Custom_Description => Get("IpResolverType_Custom_Description");

    private static string Get(string name) => Manager.GetString(name, Culture) ?? name;
}
