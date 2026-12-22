// <copyright file="IGameClientVersion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The version of a game client.</summary>
/// <remarks>Unconfirmed: one spec also has a language as a number here. The data model has it only in its own class and with another type.</remarks>
public interface IGameClientVersion
{
    /// <summary>Gets the description.</summary>
    string Description { get; }

    /// <summary>Gets the season.</summary>
    byte Season { get; }

    /// <summary>Gets the episode.</summary>
    byte Episode { get; }

    /// <summary>Gets the version which the client sends.</summary>
    byte[] Version { get; }

    /// <summary>Gets the serial which the client sends.</summary>
    byte[] Serial { get; }
}
