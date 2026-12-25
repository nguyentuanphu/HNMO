// <copyright file="SystemConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.Network;

/// <summary>
/// The configuration of the system.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class SystemConfiguration
{
    /// <summary>Gets or sets how the address is found under which the players reach the server.</summary>
    public IpResolverType IpResolver { get; set; }

    /// <summary>Gets or sets the parameter of the IP resolver.</summary>
    public string? IpResolverParameter { get; set; }

    /// <summary>Gets or sets a value indicating whether the start is automatic.</summary>
    public bool AutoStart { get; set; }

    /// <summary>Gets or sets a value indicating whether the schema is updated automatically.</summary>
    public bool AutoUpdateSchema { get; set; }

    /// <summary>Gets or sets a value indicating whether the input of the console is read.</summary>
    public bool ReadConsoleInput { get; set; }

    /// <summary>Gets or sets the id of the time zone.</summary>
    public string? TimeZoneId { get; set; }

    /// <summary>Gets or sets the size of the live buffer of the network analyzer.</summary>
    public int NetworkAnalyzerLiveBufferSize { get; set; } = 5000;

    /// <summary>Gets or sets the path of the archive of the network observation.</summary>
    public string? NetworkObservationArchivePath { get; set; } = "captures";

    /// <summary>Gets or sets the maximum size of a session of the network observation, in MB.</summary>
    public int NetworkObservationMaxSessionSizeMb { get; set; } = 50;

    /// <summary>Gets or sets the maximum total size of the network observation, in MB.</summary>
    public int NetworkObservationMaxTotalSizeMb { get; set; } = 1000;

    /// <summary>Gets or sets the number of days for which the network observation is kept.</summary>
    public int NetworkObservationRetentionDays { get; set; } = 30;
}
