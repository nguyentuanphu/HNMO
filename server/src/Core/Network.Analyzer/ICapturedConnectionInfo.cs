// <copyright file="ICapturedConnectionInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Net;

/// <summary>A connection whose packets can be captured.</summary>
public interface ICapturedConnectionInfo
{
    /// <summary>Gets the identifier.</summary>
    Guid Id { get; }

    /// <summary>Gets the address of the client.</summary>
    EndPoint? RemoteEndPoint { get; }

    /// <summary>Gets the name of the account, after the login.</summary>
    string? AccountName { get; }

    /// <summary>Gets the name of the character, after it's selected.</summary>
    string? CharacterName { get; }

    /// <summary>Gets the identifier of the server.</summary>
    int ServerId { get; }

    /// <summary>Gets the version of the client, if it's known.</summary>
    (byte Season, byte Episode)? ClientVersion { get; }

    /// <summary>Gets a value indicating whether it's still connected.</summary>
    bool IsConnected { get; }
}
