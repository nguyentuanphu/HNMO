// <copyright file="ModalService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using Microsoft.AspNetCore.Components;

/// <summary>Default stacked <see cref="IModalService"/> implementation.</summary>
public sealed class ModalService : IModalService
{
    private readonly List<ModalState> _states = [];

    /// <inheritdoc />
    public event Action? StateChanged;

    /// <inheritdoc />
    public IReadOnlyList<ModalState> States => this._states;

    /// <summary>Gets the topmost modal state, if any.</summary>
    public ModalState? Current => this._states.Count > 0 ? this._states[^1] : null;

    /// <inheritdoc />
    public IModalReference Show<TComponent>(string title, IReadOnlyDictionary<string, object?>? parameters = null, ModalOptions? options = null)
        where TComponent : IComponent
    {
        ModalReference? reference = null;
        reference = new ModalReference(r => this.Remove(r));
        var state = new ModalState(
            title,
            typeof(TComponent),
            parameters ?? new Dictionary<string, object?>(),
            options ?? new ModalOptions(),
            reference);

        this._states.Add(state);
        this.StateChanged?.Invoke();
        return reference;
    }

    private void Remove(ModalReference reference)
    {
        if (this._states.RemoveAll(s => ReferenceEquals(s.Reference, reference)) > 0)
        {
            this.StateChanged?.Invoke();
        }
    }
}
