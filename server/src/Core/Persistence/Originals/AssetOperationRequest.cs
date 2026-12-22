// <copyright file="AssetOperationRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>An operation with jewels or items, which is done once.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record AssetOperationRequest
{
    /// <summary>Gets the identifier of the operation.</summary>
    public Guid OperationId { get; init; }

    /// <summary>Gets the identifier of the account.</summary>
    public Guid AccountId { get; init; }

    /// <summary>Gets the kind.</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Gets the hash of the content, with which a repetition is recognized.</summary>
    public string PayloadHash { get; init; } = string.Empty;

    /// <summary>Gets the origin.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Gets more information.</summary>
    public string? Detail { get; init; }

    /// <summary>Gets the key of what waits for its delivery.</summary>
    public string? PendingKey { get; init; }

    /// <summary>Gets the number which waits for its delivery.</summary>
    public int PendingCount { get; init; }

    /// <summary>Gets the changes of the jewels.</summary>
    public IReadOnlyList<JewelBankDelta> JewelDeltas { get; init; } = [];

    /// <summary>Gets the identifier of the earlier operation which is delivered.</summary>
    public Guid? DeliveredOperationId { get; init; }

    /// <summary>Gets the number which is delivered.</summary>
    public int DeliveredCount { get; init; }

    /// <summary>Gets the state of a feature, which is saved, too.</summary>
    public FeatureStateWrite? FeatureState { get; init; }
}
