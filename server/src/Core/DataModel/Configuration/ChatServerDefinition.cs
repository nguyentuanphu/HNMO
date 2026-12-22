// <copyright file="ChatServerDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The definition of a chat server.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class ChatServerDefinition
{
    /// <summary>Gets or sets the id of the server.</summary>
    public byte ServerId { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the maximum number of connections.</summary>
    public int MaximumConnections { get; set; } = int.MaxValue;

    /// <summary>Gets or sets the timeout of clients.</summary>
    public TimeSpan ClientTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the interval in which clients are cleaned up.</summary>
    public TimeSpan ClientCleanUpInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the interval in which rooms are cleaned up.</summary>
    public TimeSpan RoomCleanUpInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets the endpoints.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ChatServerEndpoint> Endpoints { get; protected set; } = null!;
}
