// <copyright file="LoginRenameRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The change of a login name which the host asked for.</summary>
/// <param name="OldName">The login name before.</param>
/// <param name="NewName">The new login name.</param>
/// <param name="State">How far it is.</param>
/// <param name="RequestedBy">The admin who asked for it.</param>
/// <param name="RequestedUtc">When it was asked for.</param>
public sealed record LoginRenameRequest(string OldName, string NewName, LoginRenameState State, string RequestedBy, DateTime RequestedUtc)
{
    /// <summary>Gets when it ended.</summary>
    public DateTime? EndedUtc { get; init; }

    /// <summary>Gets the name of the backup which was made before.</summary>
    public string? Backup { get; init; }

    /// <summary>Gets the key of the reason why it wasn't carried out.</summary>
    public string? Reason { get; init; }

    /// <summary>Gets the technical detail of <see cref="Reason"/>.</summary>
    public string? Detail { get; init; }

    /// <summary>Gets a value indicating whether it still has to be carried out.</summary>
    public bool IsOpen => this.State is LoginRenameState.Waiting or LoginRenameState.Running or LoginRenameState.Undoing;

    /// <summary>Tells whether a login name is one of the two; large and small letters count as the same.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool Has(string loginName)
        => string.Equals(this.OldName, loginName, StringComparison.OrdinalIgnoreCase) || string.Equals(this.NewName, loginName, StringComparison.OrdinalIgnoreCase);
}
