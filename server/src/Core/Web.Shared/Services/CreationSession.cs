// <copyright file="CreationSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Persistence;

/// <summary>Represents an active item-creation panel session (§2.1.4).</summary>
/// <param name="Title">The panel title.</param>
/// <param name="Item">The item being created.</param>
/// <param name="ItemType">The item CLR type.</param>
/// <param name="PersistenceContext">The persistence context.</param>
/// <param name="Owner">The optional owning object.</param>
/// <param name="OwnsContext">Whether closing the panel disposes <paramref name="PersistenceContext"/>.</param>
/// <param name="OnSaveAsync">Optional save callback.</param>
/// <param name="OnCancelAsync">Optional cancel callback.</param>
public sealed record CreationSession(
    string Title,
    object Item,
    Type ItemType,
    IContext PersistenceContext,
    object? Owner = null,
    bool OwnsContext = false,
    Func<object, Task>? OnSaveAsync = null,
    Func<Task>? OnCancelAsync = null);
