// <copyright file="ModalState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Represents a stacked modal entry.</summary>
/// <param name="Title">The modal title.</param>
/// <param name="ComponentType">The Blazor component type.</param>
/// <param name="Parameters">The component parameters.</param>
/// <param name="Options">The modal options.</param>
/// <param name="Reference">The modal reference.</param>
public sealed record ModalState(
    string Title,
    Type ComponentType,
    IReadOnlyDictionary<string, object?> Parameters,
    ModalOptions Options,
    ModalReference Reference);
