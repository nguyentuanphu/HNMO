// <copyright file="ServerEndpoint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The endpoint of a server.
/// </summary>
[Cloneable]
public partial class ServerEndpoint
{
    /// <summary>Initializes a new instance of the <see cref="ServerEndpoint"/> class.</summary>
    protected ServerEndpoint()
    {
    }

    /// <summary>Gets or sets the network port.</summary>
    public int NetworkPort { get; set; }

    /// <summary>Gets or sets the game client.</summary>
    [Required]
    public virtual GameClientDefinition? Client { get; set; }
}
