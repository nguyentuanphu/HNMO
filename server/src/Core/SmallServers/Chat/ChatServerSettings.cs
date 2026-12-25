// <copyright file="ChatServerSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using HNMO.Network;

/// <summary>
/// Runtime configuration settings for a <see cref="ChatServer"/> instance.
/// </summary>
public class ChatServerSettings
{
    /// <summary>
    /// Default maximum simultaneous chat client connections when unconfigured or set to <see cref="int.MaxValue"/>.
    /// </summary>
    public const int DefaultMaximumConnections = 1000;

    /// <summary>
    /// Gets or sets the persistent configuration identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the manageable server identifier (typically <c>0x20000 + definition.ServerId</c>).
    /// </summary>
    public int ServerId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable description of the chat server.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the maximum concurrent connections permitted on this chat server.
    /// </summary>
    public int MaximumConnections { get; set; } = DefaultMaximumConnections;

    /// <summary>
    /// Gets or sets the inactivity duration after which idle chat clients are disconnected.
    /// </summary>
    public TimeSpan ClientTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the sweep interval for checking inactive chat clients.
    /// </summary>
    public TimeSpan ClientCleanUpInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the sweep interval for closing under-populated expired chat rooms.
    /// </summary>
    public TimeSpan RoomCleanUpInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets the configured network listener endpoints.
    /// </summary>
    public IList<ChatServerEndpoint> Endpoints { get; set; } = new List<ChatServerEndpoint>();

    /// <summary>
    /// Gets or sets the limits for clients before their login; the environment can change each of them.
    /// </summary>
    public PreAuthGateOptions PreAuthGate { get; set; } = new();

    /// <summary>
    /// Normalizes a raw maximum-connections setting, replacing non-positive values and <see cref="int.MaxValue"/> with <see cref="DefaultMaximumConnections"/>.
    /// </summary>
    /// <param name="rawLimit">The configured maximum connection value.</param>
    /// <returns>The normalized positive connection cap.</returns>
    public static int NormalizeMaximumConnections(int rawLimit) =>
        rawLimit <= 0 || rawLimit == int.MaxValue ? DefaultMaximumConnections : rawLimit;
}
