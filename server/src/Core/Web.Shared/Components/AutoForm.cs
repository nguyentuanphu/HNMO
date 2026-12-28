// <copyright file="AutoForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Wraps <see cref="EditForm"/> and <see cref="AutoFields"/> with search and action buttons (§2.1.3).</summary>
/// <typeparam name="T">The model type.</typeparam>
public sealed class AutoForm<T> : ComponentBase
    where T : class
{
    /// <summary>Property count threshold above which the live search box is shown automatically.</summary>
    public const int SearchBoxPropertyThreshold = 15;

    /// <summary>Gets or sets the bound model.</summary>
    [Parameter]
    public T? Model { get; set; }

    /// <summary>Gets or sets a value indicating whether generic properties are hidden.</summary>
    [Parameter]
    public bool HideCollections { get; set; }

    /// <summary>Gets or sets the valid-submit callback.</summary>
    [Parameter]
    public EventCallback OnValidSubmit { get; set; }

    /// <summary>Gets or sets a value indicating whether submission is in progress.</summary>
    [Parameter]
    public bool IsProcessing { get; set; }

    /// <summary>Gets or sets the optional cancel callback.</summary>
    [Parameter]
    public EventCallback? OnCancel { get; set; }

    /// <summary>Gets or sets the optional refresh callback.</summary>
    [Parameter]
    public EventCallback? OnRefresh { get; set; }

    /// <summary>Gets or sets the search term.</summary>
    [Parameter]
    public string? SearchTerm { get; set; }

    /// <summary>Determines whether the search box should be shown for <paramref name="modelType"/> and <paramref name="searchTerm"/> (§2.1.3).</summary>
    /// <param name="modelType">The model type.</param>
    /// <param name="searchTerm">The active search term.</param>
    /// <returns><c>true</c> if the search box should be visible.</returns>
    public static bool ShouldShowSearchBox(Type modelType, string? searchTerm)
    {
        ArgumentNullException.ThrowIfNull(modelType);
        return !string.IsNullOrWhiteSpace(searchTerm) || modelType.GetProperties().Length > SearchBoxPropertyThreshold;
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (this.Model is null)
        {
            return;
        }

        if (ShouldShowSearchBox(this.Model.GetType(), this.SearchTerm))
        {
            builder.OpenElement(0, "input");
            builder.AddAttribute(1, "type", "search");
            builder.AddAttribute(2, "class", "form-control mb-3");
            builder.AddAttribute(3, "value", this.SearchTerm);
            builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.SearchTerm = v, this.SearchTerm));
            builder.CloseElement();
        }

        builder.OpenComponent<EditForm>(5);
        builder.AddAttribute(6, nameof(EditForm.Model), this.Model);
        builder.AddAttribute(7, nameof(EditForm.OnValidSubmit), this.OnValidSubmit);
        builder.AddAttribute(8, nameof(EditForm.ChildContent), this.RenderFields());
        builder.CloseComponent();
    }

    private RenderFragment<EditContext> RenderFields() => _ => childBuilder =>
    {
        childBuilder.OpenComponent<AutoFields>(9);
        childBuilder.AddAttribute(10, nameof(AutoFields.HideCollections), this.HideCollections);
        childBuilder.AddAttribute(11, nameof(AutoFields.SearchTerm), this.SearchTerm);
        childBuilder.CloseComponent();
    };
}
