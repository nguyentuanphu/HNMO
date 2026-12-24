// <copyright file="GameClientDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.Core.PlugIns;

/// <summary>
/// The definition of a game client.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class GameClientDefinition : IGameClientVersion
{
    /// <summary>Gets or sets the season.</summary>
    public byte Season { get; set; }

    /// <summary>Gets or sets the episode.</summary>
    public byte Episode { get; set; }

    /// <summary>Gets or sets the language.</summary>
    public ClientLanguage Language { get; set; }

    /// <summary>Gets or sets the version.</summary>
    public byte[]? Version { get; set; }

    /// <summary>Gets or sets the serial.</summary>
    public byte[]? Serial { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <inheritdoc />
    byte[] IGameClientVersion.Version => this.Version ?? throw new InvalidOperationException("Version not initialized.");

    /// <inheritdoc />
    byte[] IGameClientVersion.Serial => this.Serial ?? throw new InvalidOperationException("Serial not initialized.");

    /// <inheritdoc />
    public override string ToString() => this.Description;
}
