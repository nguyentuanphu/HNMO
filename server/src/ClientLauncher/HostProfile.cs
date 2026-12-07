// <copyright file="HostProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Globalization;

/// <summary>
/// The server a host bundles with its package: <c>hnmo-server.json</c> next to the launcher executable.
/// Every host ships the same launcher binary; only this small file differs.
/// </summary>
/// <param name="DisplayName">The name shown to the player.</param>
/// <param name="Host">The DNS host name or IP literal of the connect server.</param>
/// <param name="Port">The port of the connect server.</param>
public sealed record HostProfile(string DisplayName, string Host, int Port)
{
    /// <summary>
    /// The file name of the profile, looked up in the launcher's own folder.
    /// </summary>
    public const string FileName = "hnmo-server.json";

    /// <summary>
    /// The only schema version this launcher understands.
    /// </summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>
    /// The longest display name accepted.
    /// </summary>
    public const int MaxDisplayNameLength = 64;

    /// <summary>
    /// Gets the address as shown to the player, e.g. <c>play.host-a.vn:44406</c>.
    /// </summary>
    public string Endpoint => this.Host.Contains(':', StringComparison.Ordinal)
        ? $"[{this.Host}]:{this.Port.ToString(CultureInfo.InvariantCulture)}"
        : $"{this.Host}:{this.Port.ToString(CultureInfo.InvariantCulture)}";

    /// <inheritdoc />
    public override string ToString() => $"{this.DisplayName} ({this.Endpoint})";
}
