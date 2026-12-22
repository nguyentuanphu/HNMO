// <copyright file="LocalizedStringResourceExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

// The analyzer takes the parameters of extension blocks for members.
#pragma warning disable SA1101

namespace HNMO.Interfaces;

using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Resources;

/// <summary>
/// Extensions to create texts from resources.
/// </summary>
public static class LocalizedStringResourceExtensions
{
    extension(ResourceManager resourceManager)
    {
        /// <summary>Gets the cultures for which there are translated resources, ordered by name.</summary>
        public IReadOnlyList<CultureInfo> AvailableCultures => LocalizedStringResources.GetCultures(resourceManager);

        /// <summary>Gets a text with all its translations. If the resources are registered, the text also has its source key and stamp.</summary>
        /// <param name="key">The key of the resource.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentException">There is no such key.</exception>
        public LocalizedString GetLocalizedString(string key)
        {
            var text = resourceManager.GetString(key, CultureInfo.InvariantCulture) ?? throw new ArgumentException($"There is no resource with the key '{key}'.", nameof(key));
            var result = new LocalizedString(text);
            foreach (var culture in resourceManager.AvailableCultures)
            {
                if (resourceManager.GetResourceSet(culture, true, false)?.GetString(key) is { Length: > 0 } translation)
                {
                    result = result.WithTranslation(culture, translation);
                }
            }

            return LocalizedStringResources.TryGetName(resourceManager, out var name)
                ? result.WithSourceKey(LocalizedStringResources.CreateSourceKey(name, key)).WithSourceStamp()
                : result;
        }
    }

    extension(LocalizedString localizedString)
    {
        /// <summary>
        /// Gets the text of a property of a resource class, with all its translations. If the resources are not
        /// registered yet, they are registered under the name of the class.
        /// </summary>
        /// <param name="resourceProperty">The access to the property.</param>
        /// <returns>The text.</returns>
        /// <exception cref="ArgumentException">The expression is no property of a resource class.</exception>
        public static LocalizedString FromResource(Expression<Func<string>> resourceProperty)
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            if (resourceProperty.Body is not MemberExpression { Member: PropertyInfo { DeclaringType: { } resourceType } property }
                || resourceType.GetProperty(nameof(ResourceManager), anyStatic)?.GetValue(null) is not ResourceManager resourceManager)
            {
                throw new ArgumentException("The expression must be a property of a resource class.", nameof(resourceProperty));
            }

            if (!LocalizedStringResources.TryGetName(resourceManager, out _))
            {
                LocalizedStringResources.Register(resourceType.Name, resourceManager);
            }

            return resourceManager.GetLocalizedString(property.Name);
        }

        /// <summary>Gets the current text of the resource from which this text comes.</summary>
        /// <returns>The text, or <c>null</c> if there is no source key or its source is not registered.</returns>
        public LocalizedString? GetFromSource()
        {
            return LocalizedStringResources.TryResolve(localizedString.SourceKey, out var resourceManager, out var resourceKey)
                ? resourceManager.GetLocalizedString(resourceKey)
                : default(LocalizedString?);
        }
    }
}
