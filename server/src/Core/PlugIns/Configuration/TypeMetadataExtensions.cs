// <copyright file="TypeMetadataExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Linq;

    /// <summary>
    /// Reflection helpers for inspecting plug-in custom configuration interfaces and nullable types.
    /// </summary>
    public static class TypeExtensions
    {
        /// <summary>
        /// Returns the closed <see cref="ISupportCustomConfiguration{TCustomConfig}"/> interface implemented by <paramref name="type"/>, or <see langword="null"/>.
        /// </summary>
        /// <param name="type">The plug-in type to inspect.</param>
        /// <returns>The matching interface type, or <see langword="null"/>.</returns>
        public static Type? GetCustomConfigurationSupportInterfaceType(this Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            return type.GetInterfaces()
                .FirstOrDefault(iface => iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(ISupportCustomConfiguration<>));
        }

        /// <summary>
        /// Returns the configuration model type argument from <see cref="ISupportCustomConfiguration{TCustomConfig}"/> implemented by <paramref name="type"/>, or <see langword="null"/>.
        /// </summary>
        /// <param name="type">The plug-in type to inspect.</param>
        /// <returns>The configuration model type, or <see langword="null"/>.</returns>
        public static Type? GetCustomConfigurationType(this Type type)
        {
            return type.GetCustomConfigurationSupportInterfaceType()?.GetGenericArguments()[0];
        }

        /// <summary>
        /// Determines whether <paramref name="type"/> is a <see cref="Nullable{T}"/> value type.
        /// </summary>
        /// <param name="type">The type to inspect.</param>
        /// <returns><see langword="true"/> if <paramref name="type"/> is nullable value type; otherwise <see langword="false"/>.</returns>
        public static bool IsNullable(this Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            return Nullable.GetUnderlyingType(type) is not null;
        }

        /// <summary>
        /// Returns the underlying value type of a <see cref="Nullable{T}"/>, or <see langword="null"/> if not nullable.
        /// </summary>
        /// <param name="type">The type to inspect.</param>
        /// <returns>The underlying type, or <see langword="null"/>.</returns>
        public static Type? GetTypeOfNullable(this Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            return Nullable.GetUnderlyingType(type);
        }
    }
}
