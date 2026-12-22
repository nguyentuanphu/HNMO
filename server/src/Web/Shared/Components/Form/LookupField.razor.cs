// <copyright file="LookupField.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using HNMO.Persistence;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// Lookup-Field which allows to select an object of the specified <typeparamref name="TObject"/>.
/// </summary>
/// <typeparam name="TObject">The type of the object.</typeparam>
public partial class LookupField<TObject>
    where TObject : class
{
    /// <summary>
    /// Gets or sets the label which should be displayed. If it's not explicitly provided, the component shows the
    /// Name defined in the <see cref="DisplayAttribute"/>. If there is no Name in a <see cref="DisplayAttribute"/>, it shows the property name instead.
    /// </summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the persistence context.
    /// </summary>
    [CascadingParameter]
    public IContext PersistenceContext { get; set; } = null!;

    /// <summary>
    /// Gets or sets the lookup controller.
    /// </summary>
    [Inject]
    public ILookupController LookupController { get; set; } = null!;

    /// <summary>
    /// Gets or sets the explicit lookup controller which should be used instead
    /// of the injected <see cref="LookupController"/>.
    /// </summary>
    [Parameter]
    public ILookupController? ExplicitLookupController { get; set; }

    /// <summary>
    /// Gets or sets the caption factory.
    /// </summary>
    [Parameter]
    public Func<TObject, string> CaptionFactory { get; set; } = obj => obj.GetName();

    /// <summary>
    /// Gets or sets a value indicating whether selected configuration objects render direct raw-editor links.
    /// Defaults to <see langword="false"/> so raw editor links stay hidden outside the gated advanced tools.
    /// </summary>
    [CascadingParameter(Name = "ShowRawEditorLinks")]
    public bool ShowRawEditorLinks { get; set; }

    private ILookupController EffectiveLookupController => this.ExplicitLookupController ?? this.LookupController;

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TObject result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        throw new NotImplementedException();
    }
}