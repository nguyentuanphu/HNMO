// <copyright file="ModalReference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Default <see cref="IModalReference"/> implementation.</summary>
public sealed class ModalReference : IModalReference
{
    private readonly TaskCompletionSource<object?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Action<ModalReference> _onClosed;

    /// <summary>Initializes a new instance of the <see cref="ModalReference"/> class.</summary>
    /// <param name="onClosed">Callback invoked when the modal closes or cancels.</param>
    internal ModalReference(Action<ModalReference> onClosed)
    {
        this._onClosed = onClosed;
    }

    /// <inheritdoc />
    public Task<object?> Result => this._tcs.Task;

    /// <inheritdoc />
    public void Close(object? result = null)
    {
        this._tcs.TrySetResult(result);
        this._onClosed(this);
    }

    /// <inheritdoc />
    public void Cancel()
    {
        this._tcs.TrySetResult(null);
        this._onClosed(this);
    }
}
