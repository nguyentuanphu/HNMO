// <copyright file="PendingEntityChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Represents a pending change to one tracked entity captured before <see cref="IContext.SaveChangesAsync"/> runs.
/// </summary>
/// <param name="EntityType">The CLR type name of the changed entity.</param>
/// <param name="EntityId">The entity identifier, when available.</param>
/// <param name="State">The change state (<c>Added</c>, <c>Modified</c>, or <c>Deleted</c>).</param>
/// <param name="Properties">The changed properties (after values for added, before values for deleted, modified pairs for updated).</param>
public sealed record PendingEntityChange(
    string EntityType,
    string? EntityId,
    string State,
    IReadOnlyList<PendingPropertyChange> Properties);

/// <summary>
/// Represents a single property value transition on a <see cref="PendingEntityChange"/>.
/// </summary>
/// <param name="Name">The property name.</param>
/// <param name="Before">The original value before saving, or <see langword="null"/> for added entities.</param>
/// <param name="After">The current value after saving, or <see langword="null"/> for deleted entities.</param>
/// <param name="IsSecret">Whether the property carries <c>SecretAttribute</c>.</param>
public sealed record PendingPropertyChange(
    string Name,
    object? Before,
    object? After,
    bool IsSecret);
