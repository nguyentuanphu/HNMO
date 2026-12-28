// <copyright file="ModalOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Options controlling modal dialog presentation.</summary>
public sealed class ModalOptions
{
    /// <summary>Gets or sets a value indicating whether clicking the backdrop is ignored.</summary>
    public bool DisableBackgroundCancel { get; set; }

    /// <summary>Gets or sets an optional CSS class for the modal.</summary>
    public string? CssClass { get; set; }
}
