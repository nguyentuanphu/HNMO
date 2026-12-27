// <copyright file="BaseComponentBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Base implementation for <see cref="IComponentBuilder"/> (§2.1.2).</summary>
public abstract class BaseComponentBuilder : IComponentBuilder
{
    /// <inheritdoc />
    public abstract bool CanBuildComponent(PropertyInfo propertyInfo);

    /// <inheritdoc />
    public abstract int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService);

    /// <summary>Builds a strongly-typed input component bound to <paramref name="propertyInfo"/>.</summary>
    /// <typeparam name="TValue">The property value type.</typeparam>
    /// <typeparam name="TComponent">The Blazor component type.</typeparam>
    /// <param name="model">The model instance.</param>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <param name="treeBuilder">The render tree builder.</param>
    /// <param name="currentIndex">The starting sequence index.</param>
    /// <param name="notificationService">The change notification service.</param>
    /// <returns>The next sequence index.</returns>
    protected static int BuildField<TValue, TComponent>(
        object model,
        PropertyInfo propertyInfo,
        RenderTreeBuilder treeBuilder,
        int currentIndex,
        IChangeNotificationService notificationService)
        where TComponent : IComponent
        => BuildGenericField(typeof(TComponent), typeof(TValue), model, propertyInfo, treeBuilder, currentIndex, notificationService);

    /// <summary>Builds a component of <paramref name="componentType"/> bound to <paramref name="propertyInfo"/>.</summary>
    /// <param name="componentType">The Blazor component type.</param>
    /// <param name="valueType">The property value type.</param>
    /// <param name="model">The model instance.</param>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <param name="treeBuilder">The render tree builder.</param>
    /// <param name="currentIndex">The starting sequence index.</param>
    /// <param name="notificationService">The change notification service.</param>
    /// <returns>The next sequence index.</returns>
    protected static int BuildGenericField(
        Type componentType,
        Type valueType,
        object model,
        PropertyInfo propertyInfo,
        RenderTreeBuilder treeBuilder,
        int currentIndex,
        IChangeNotificationService notificationService)
    {
        var exprMethod = typeof(ExpressionExtensions)
            .GetMethod(nameof(ExpressionExtensions.CreatePropertyExpression))!
            .MakeGenericMethod(valueType);
        var valueExpression = exprMethod.Invoke(null, [model, propertyInfo]);

        var callbackType = typeof(EventCallback<>).MakeGenericType(valueType);
        var createMethod = typeof(EventCallbackFactory)
            .GetMethods()
            .First(m => m.Name == nameof(EventCallbackFactory.Create) && m.IsGenericMethodDefinition && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.IsGenericType)
            .MakeGenericMethod(valueType);

        var actionType = typeof(Action<>).MakeGenericType(valueType);
        var handler = new ChangeBridge(model, propertyInfo, notificationService);
        var bridgeMethod = typeof(ChangeBridge).GetMethod(nameof(ChangeBridge.OnChanged))!.MakeGenericMethod(valueType);
        var actionDelegate = Delegate.CreateDelegate(actionType, handler, bridgeMethod);
        var valueChanged = createMethod.Invoke(EventCallback.Factory, [model, actionDelegate]);

#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex++, componentType);
        treeBuilder.AddAttribute(currentIndex++, "ValueExpression", valueExpression);
        treeBuilder.AddAttribute(currentIndex++, "Value", propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex++, "ValueChanged", valueChanged);
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex;
    }

    private sealed class ChangeBridge(object model, PropertyInfo propertyInfo, IChangeNotificationService notificationService)
    {
        public void OnChanged<TValue>(TValue value)
        {
            propertyInfo.SetValue(model, value);
            notificationService.NotifyChange(model, propertyInfo.Name);
        }
    }
}
