// <copyright file="IModalService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.AspNetCore.Components;

/// <summary>Displays stacked modal dialogs.</summary>
public interface IModalService
{
    /// <summary>Occurs when the modal stack changes.</summary>
    event Action? StateChanged;

    /// <summary>Gets the active modal stack.</summary>
    IReadOnlyList<ModalState> States { get; }

    /// <summary>Shows a modal hosting <typeparamref name="TComponent"/>.</summary>
    /// <typeparam name="TComponent">The component type.</typeparam>
    /// <param name="title">The dialog title.</param>
    /// <param name="parameters">Optional component parameters.</param>
    /// <param name="options">Optional modal options.</param>
    /// <returns>The modal reference.</returns>
    IModalReference Show<TComponent>(string title, IReadOnlyDictionary<string, object?>? parameters = null, ModalOptions? options = null)
        where TComponent : IComponent;
}
