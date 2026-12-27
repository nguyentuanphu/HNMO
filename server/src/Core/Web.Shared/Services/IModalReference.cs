// <copyright file="IModalReference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Handle to a displayed modal dialog.</summary>
public interface IModalReference
{
    /// <summary>Gets the task completing when the modal closes.</summary>
    Task<object?> Result { get; }

    /// <summary>Closes the modal with <paramref name="result"/>.</summary>
    /// <param name="result">The optional result.</param>
    void Close(object? result = null);

    /// <summary>Cancels the modal.</summary>
    void Cancel();
}
