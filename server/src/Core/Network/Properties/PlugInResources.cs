// <copyright file="PlugInResources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Properties;

using System.Globalization;
using System.Resources;

/// <summary>
/// Strongly-typed EN/VI resource accessor for network encryption plug-in metadata.
/// </summary>
public static class PlugInResources
{
    private static readonly ResourceManager Manager = new("HNMO.Network.Properties.PlugInResources", typeof(PlugInResources).Assembly);

    /// <summary>Gets the underlying <see cref="System.Resources.ResourceManager"/>.</summary>
    public static ResourceManager ResourceManager => Manager;

    /// <summary>Gets or sets the culture override used when fetching strings.</summary>
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the localized name of the open-source client encryption plug-in.</summary>
    public static string OpenSourceClientNetworkEncryptionFactoryPlugIn_Name => Get("OpenSourceClientNetworkEncryptionFactoryPlugIn_Name");

    /// <summary>Gets the localized description of the open-source client encryption plug-in.</summary>
    public static string OpenSourceClientNetworkEncryptionFactoryPlugIn_Description => Get("OpenSourceClientNetworkEncryptionFactoryPlugIn_Description");

    /// <summary>Gets the localized name of the Pre-Season 6 encryption plug-in.</summary>
    public static string PreSeason6NetworkEncryptionFactoryPlugIn_Name => Get("PreSeason6NetworkEncryptionFactoryPlugIn_Name");

    /// <summary>Gets the localized description of the Pre-Season 6 encryption plug-in.</summary>
    public static string PreSeason6NetworkEncryptionFactoryPlugIn_Description => Get("PreSeason6NetworkEncryptionFactoryPlugIn_Description");

    /// <summary>Gets the localized name of the Season 6 Episode 3 encryption plug-in.</summary>
    public static string Season6Episode3NetworkEncryptionFactoryPlugIn_Name => Get("Season6Episode3NetworkEncryptionFactoryPlugIn_Name");

    /// <summary>Gets the localized description of the Season 6 Episode 3 encryption plug-in.</summary>
    public static string Season6Episode3NetworkEncryptionFactoryPlugIn_Description => Get("Season6Episode3NetworkEncryptionFactoryPlugIn_Description");

    private static string Get(string name) => Manager.GetString(name, Culture) ?? name;
}
