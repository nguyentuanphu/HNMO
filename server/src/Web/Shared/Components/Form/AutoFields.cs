// <copyright file="AutoFields.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.Web.Shared.ComponentBuilders;
using HNMO.Web.Shared.Components.EasyForm;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.Logging;

/// <summary>
/// A razor component which automatically generates input fields for all properties for the type of the enclosing form model.
/// Must be used inside a <see cref="EditForm"/>.
/// </summary>
public class AutoFields : ComponentBase, IDisposable
{
    private static readonly IList<IComponentBuilder> Builders = new List<IComponentBuilder>();
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyMetadata>> CachedProperties = new();

    private static readonly HashSet<string> TechnicalAccountPropertyNames = new(StringComparer.Ordinal)
    {
        nameof(HNMO.DataModel.Entities.Account.PasswordHash),
        nameof(HNMO.DataModel.Entities.Account.SecurityCode),
        nameof(HNMO.DataModel.Entities.Account.LanguageIsoCode),
        nameof(HNMO.DataModel.Entities.Account.TimeZone),
        nameof(HNMO.DataModel.Entities.Account.IsTemplate),
        nameof(HNMO.DataModel.Entities.Account.IsBot),
        nameof(HNMO.DataModel.Entities.Account.IsNetworkObservationActive),
        nameof(HNMO.DataModel.Entities.Account.AttributeGrants),
        nameof(HNMO.DataModel.Entities.Account.Attributes),
    };

    private EditContext? _observedContext;

    /// <summary>
    /// Initializes static members of the <see cref="AutoFields"/> class.
    /// </summary>
    static AutoFields()
    {
        Builders.Add(new PasswordHashFieldBuilder());
        Builders.Add(new TimeZoneIdFieldBuilder());
        Builders.Add(new TextFieldBuilder());
        Builders.Add(new LocalizedStringFieldBuilder());
        Builders.Add(new NumberFieldBuilder<long>());
        Builders.Add(new NumberFieldBuilder<int>());
        Builders.Add(new NumberFieldBuilder<decimal>());
        Builders.Add(new NumberFieldBuilder<double>());
        Builders.Add(new NumberFieldBuilder<float>());
        Builders.Add(new ByteFieldBuilder());
        Builders.Add(new ShortFieldBuilder());
        Builders.Add(new BooleanFieldBuilder());
        Builders.Add(new DateTimeFieldBuilder());
        Builders.Add(new DateOnlyFieldBuilder());
        Builders.Add(new TimeOnlyFieldBuilder());
        Builders.Add(new TimeSpanFieldBuilder());
        Builders.Add(new EnumFieldBuilder());
        Builders.Add(new FlagsEnumFieldBuilder());
        Builders.Add(new ExitGateFieldBuilder());
        Builders.Add(new ItemStorageFieldBuilder());
        Builders.Add(new LookupFieldBuilder());
        Builders.Add(new EmbeddedFormFieldBuilder());
        Builders.Add(new SkillListFieldBuilder());
        Builders.Add(new ObjectCollectionFieldBuilder());
        Builders.Add(new IntCollectionFieldBuilder());
        Builders.Add(new GameServerSelectionFieldBuilder());
        Builders.Add(new ByteArrayFieldBuilder());
        Builders.Add(new ValueListFieldBuilder());
        Builders.Add(new InvasionSpawnTableFieldBuilder());
    }

    /// <summary>
    /// Gets or sets the context of the <see cref="EditForm"/>.
    /// </summary>
    /// <value>
    /// The context.
    /// </value>
    [CascadingParameter]
    public EditContext Context { get; set; } = null!;

    /// <summary>
    /// Gets or sets the names of properties which should not be shown, e.g. because they are changed elsewhere.
    /// </summary>
    [Parameter]
    public IReadOnlyCollection<string>? HiddenProperties { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to hide collections or not.
    /// </summary>
    [Parameter]
    public bool HideCollections { get; set; }

    /// <summary>
    /// Gets or sets the search term to filter properties by their name or display name.
    /// </summary>
    [Parameter]
    public string? SearchTerm { get; set; }

    /// <summary>
    /// Gets the properties which should be shown in this component.
    /// </summary>
    /// <returns>The properties which should be shown in this component.</returns>
    protected virtual IEnumerable<PropertyInfo> Properties
    {
        get
        {
            if (this.Context?.Model is null)
            {
                this.Logger.LogError(this.Context is null ? "Context is null" : "Model is null");
                return Enumerable.Empty<PropertyInfo>();
            }

            try
            {
                var modelType = this.Context.Model.GetType();
                var properties = CachedProperties.GetOrAdd(modelType, CreatePropertyMetadata);

                return properties
                    .Where(p => !this.HideCollections || !p.IsGenericType)
                    .Where(p => this.HiddenProperties?.Contains(p.Property.Name) is not true)
                    .Where(this.IsMatch)
                    .OrderBy(p => p.DisplayAttribute?.GetOrder())
                    .ThenByDescending(p => p.IsString)
                    .ThenByDescending(p => p.IsValueType)
                    .ThenByDescending(p => !p.IsGenericType)
                    .Select(p => p.Property)
                    .ToList();
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Error during determining properties of type {ModelType}: {Message}", this.Context.Model.GetType(), ex.Message);
            }

            return Enumerable.Empty<PropertyInfo>();
        }
    }

    /// <summary>
    /// Gets or sets the notification service.
    /// </summary>
    /// <value>
    /// The notification service.
    /// </value>
    [Inject]
    private IChangeNotificationService NotificationService { get; set; } = null!;

    [Inject]
    private ILogger<AutoFields> Logger { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what this component holds.</summary>
    /// <param name="disposing">Whether it is disposed, and not finalized.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing && this._observedContext is { } context)
        {
            context.OnFieldChanged -= this.OnFieldChanged;
            this._observedContext = null;
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (this._observedContext == this.Context)
        {
            return;
        }

        if (this._observedContext is { } previous)
        {
            previous.OnFieldChanged -= this.OnFieldChanged;
        }

        this._observedContext = this.Context;
        if (this._observedContext is { } current)
        {
            current.OnFieldChanged += this.OnFieldChanged;
        }
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        int i = 0;
        var properties = this.Properties.ToList();
        if (this.Context?.Model is HNMO.DataModel.Entities.Account)
        {
            var primary = properties.Where(p => !TechnicalAccountPropertyNames.Contains(p.Name)).ToList();
            var technical = properties.Where(p => TechnicalAccountPropertyNames.Contains(p.Name)).ToList();
            i = this.RenderPropertyList(primary, builder, i);
            if (technical.Count > 0)
            {
                var summaryText = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                    ? "Chi tiết kỹ thuật"
                    : "Technical details";
                builder.OpenElement(i++, "details");
                builder.AddAttribute(i++, "class", "mb-3 account-technical-details");
                if (!string.IsNullOrWhiteSpace(this.SearchTerm))
                {
                    builder.AddAttribute(i++, "open", true);
                }

                builder.OpenElement(i++, "summary");
                builder.AddAttribute(i++, "class", "fw-semibold mb-2");
                builder.AddContent(i++, summaryText);
                builder.CloseElement();
                i = this.RenderPropertyList(technical, builder, i);
                builder.CloseElement();
            }

            return;
        }

        this.RenderPropertyList(properties, builder, i);
    }

    private int RenderPropertyList(IReadOnlyList<PropertyInfo> properties, RenderTreeBuilder builder, int i)
    {
        var shownPlaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var propertyInfo in properties)
        {
            if (shownPlaces.Contains(propertyInfo.Name))
            {
                continue;
            }

            IComponentBuilder? componentBuilder = null;
            try
            {
                if (MapPlaceProperties.Find(propertyInfo, properties) is { } place)
                {
                    shownPlaces.UnionWith(place.Names);
                    i = this.BuildMapPlace(place, builder, i);
                    continue;
                }

                componentBuilder = Builders.FirstOrDefault(b => b.CanBuildComponent(propertyInfo));
                if (componentBuilder != null)
                {
                    // TODO: Build something around groups (same DisplayAttribute.GroupName)
                    i = componentBuilder.BuildComponent(this.Context.Model, propertyInfo, builder, i, this.NotificationService);
                }
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, $"Error building component for property {this.Context.Model.GetType().Name}.{propertyInfo.Name} with component builder {componentBuilder}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");
            }
        }

        return i;
    }

    private static IReadOnlyList<PropertyMetadata> CreatePropertyMetadata(Type type)
    {
        return type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.FlattenHierarchy)
            .Where(p => p.GetCustomAttribute<TransientAttribute>() is null)
            .Where(p => p.GetCustomAttribute<BrowsableAttribute>()?.Browsable ?? true)
            .Where(p => !p.Name.StartsWith("Raw", StringComparison.Ordinal))
            .Where(p => !p.Name.StartsWith("Joined", StringComparison.Ordinal))
            .Where(p => !p.GetIndexParameters().Any())
            .Select(p => new PropertyMetadata(
                p,
                p.GetCustomAttribute<DisplayAttribute>(),
                p.PropertyType.IsGenericType,
                p.PropertyType == typeof(string),
                p.PropertyType.IsValueType))
            .ToList();
    }

    /// <summary>Shows the numbers of a place as one field, where it is chosen on the map.</summary>
    /// <param name="place">The place.</param>
    /// <param name="builder">The builder.</param>
    /// <param name="currentIndex">The current index in the render tree.</param>
    /// <returns>The updated index.</returns>
#pragma warning disable ASP0006 // The index only grows within a render pass, as in the component builders.
    private int BuildMapPlace(MapPlaceProperties place, RenderTreeBuilder builder, int currentIndex)
    {
        var model = this.Context.Model;
        var stored = place.GetPlace(model);
        var mapNumber = place.GetMapNumber(model);
        var label = place.GetLabel(model);
        builder.OpenElement(currentIndex++, "div");
        builder.AddAttribute(currentIndex++, "class", "mb-3");
        builder.OpenComponent<MapPlaceField>(currentIndex++);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.Id), "place-" + place.Names.First());
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.Label), label);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.MapNumber), mapNumber);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.X), stored.X);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.Y), stored.Y);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.X2), stored.X2);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.Y2), stored.Y2);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.IsArea), place.IsArea);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.AllowSafeZone), place.AllowSafeZone);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.AllowBlocked), place.AllowBlocked);
        builder.AddAttribute(currentIndex++, nameof(MapPlaceField.Chosen), EventCallback.Factory.Create<MapPlace>(this, chosen => this.StorePlace(place, model, chosen)));
        builder.CloseComponent();
        builder.CloseElement();
        return currentIndex;
    }
#pragma warning restore ASP0006

    private void StorePlace(MapPlaceProperties place, object model, MapPlace chosen)
    {
        place.SetPlace(model, chosen);
        foreach (var name in place.Names)
        {
            this.NotificationService.NotifyChange(model, name);
            this.Context.NotifyFieldChanged(new FieldIdentifier(model, name));
        }
    }

    private void OnFieldChanged(object? sender, FieldChangedEventArgs args)
    {
        // The field of a place shows the name of the map.
        if (args.FieldIdentifier.FieldName.EndsWith("MapNumber", StringComparison.Ordinal))
        {
            this.StateHasChanged();
        }
    }

    private bool IsMatch(PropertyMetadata metadata)
    {
        if (string.IsNullOrWhiteSpace(this.SearchTerm))
        {
            return true;
        }

        return metadata.Property.Name.Contains(this.SearchTerm, StringComparison.OrdinalIgnoreCase)
               || (metadata.DisplayAttribute?.GetName()?.Contains(this.SearchTerm, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private sealed record PropertyMetadata(
        PropertyInfo Property,
        DisplayAttribute? DisplayAttribute,
        bool IsGenericType,
        bool IsString,
        bool IsValueType);
}
