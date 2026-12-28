// <copyright file="ComponentBuilderRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;

/// <summary>Ordered chain of <see cref="IComponentBuilder"/> instances used by <c>AutoFields</c> (§5.1.1).</summary>
public static class ComponentBuilderRegistry
{
    /// <summary>Gets the ordered default component builders.</summary>
    public static IReadOnlyList<IComponentBuilder> DefaultBuilders { get; } =
    [
        new PasswordHashFieldBuilder(),
        new TimeZoneIdFieldBuilder(),
        new TextFieldBuilder(),
        new LocalizedStringFieldBuilder(),
        new NumberFieldBuilder<long>(),
        new NumberFieldBuilder<int>(),
        new NumberFieldBuilder<decimal>(),
        new NumberFieldBuilder<double>(),
        new NumberFieldBuilder<float>(),
        new ByteFieldBuilder(),
        new ShortFieldBuilder(),
        new BooleanFieldBuilder(),
        new DateTimeFieldBuilder(),
        new DateOnlyFieldBuilder(),
        new TimeOnlyFieldBuilder(),
        new TimeSpanFieldBuilder(),
        new EnumFieldBuilder(),
        new FlagsEnumFieldBuilder(),
        new ExitGateFieldBuilder(),
        new ItemStorageFieldBuilder(),
        new LookupFieldBuilder(),
        new EmbeddedFormFieldBuilder(),
        new SkillListFieldBuilder(),
        new InvasionSpawnTableFieldBuilder(),
        new ObjectCollectionFieldBuilder(),
        new IntCollectionFieldBuilder(),
        new GameServerSelectionFieldBuilder(),
        new ByteArrayFieldBuilder(),
        new ValueListFieldBuilder(),
    ];

    /// <summary>Finds the first builder matching <paramref name="propertyInfo"/>.</summary>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <returns>The matching builder, or <c>null</c>.</returns>
    public static IComponentBuilder? FindBuilder(PropertyInfo propertyInfo)
        => DefaultBuilders.FirstOrDefault(b => b.CanBuildComponent(propertyInfo));
}
